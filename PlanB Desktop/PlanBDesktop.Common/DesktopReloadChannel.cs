// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;
#pragma warning disable CA2022 // Read one bounded pipe message; stream-exact reads would join separate frames.

namespace PlanBDesktop.Common
{
    internal static class DesktopReloadWire
    {
        internal static readonly byte[] Request = { 80, 66, 82, 1, 1 };
        internal static byte[] Encode(DesktopReloadResult result)
        {
            string revision = result.Revision ?? "", code = result.Code ?? "";
            if (!Enum.IsDefined(result.Status) || (result.Status == DesktopReloadStatus.Applied ? revision.Length != 64 : revision.Length != 0) ||
                revision.Any(c => !char.IsAsciiHexDigit(c)) || code.Length > 64 || code.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '-' and not '.')) throw new InvalidDataException();
            return new byte[] { 80, 66, 83, 1, (byte)result.Status, (byte)revision.Length, (byte)code.Length }
                .Concat(Encoding.ASCII.GetBytes(revision + code)).ToArray();
        }
        internal static DesktopReloadResult Decode(byte[] frame)
        {
            if (frame.Length < 7 || frame.Length > 135 || frame[0] != 80 || frame[1] != 66 || frame[2] != 83 || frame[3] != 1 || frame.Length != 7 + frame[5] + frame[6]) throw new InvalidDataException();
            var result = new DesktopReloadResult((DesktopReloadStatus)frame[4], frame[5] == 0 ? null : Encoding.ASCII.GetString(frame, 7, frame[5]),
                frame[6] == 0 ? null : Encoding.ASCII.GetString(frame, 7 + frame[5], frame[6]));
            if (!Encode(result).AsSpan().SequenceEqual(frame)) throw new InvalidDataException();
            return result;
        }
    }

    public static class DesktopReloadClient
    {
        internal static int Session { get { using var process = Process.GetCurrentProcess(); return process.SessionId; } }
        internal static string PipeName => ApplicationIdentity.Id + ".reload." + Session;
        public static Task<DesktopReloadResult> RequestAsync(CancellationToken token = default) => RequestAsync(PipeName, Session, token);
        internal static async Task<DesktopReloadResult> RequestAsync(string name, int session, CancellationToken token, int connectMs = 3000)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            try
            {
                using var pipe = await ConnectAsync(name, session, connectMs, timeout.Token).ConfigureAwait(false);
                await pipe.WriteAsync(DesktopReloadWire.Request, timeout.Token).ConfigureAwait(false);
                var frame = new byte[136];
                int count = await pipe.ReadAsync(frame, timeout.Token).ConfigureAwait(false);
                if (count == 0) throw new EndOfStreamException();
                if (!pipe.IsMessageComplete || count > 135) return new(DesktopReloadStatus.ProtocolError);
                var result = DesktopReloadWire.Decode(frame.AsSpan(0, count).ToArray());
                await pipe.WriteAsync(new byte[] { 172 }, timeout.Token).ConfigureAwait(false);
                return result;
            }
            catch (UnauthorizedAccessException) { return new(DesktopReloadStatus.Denied); }
            catch (TimeoutException) { return new(DesktopReloadStatus.NoInstance); }
            catch (OperationCanceledException) { return new(DesktopReloadStatus.TimedOut); }
            catch (InvalidDataException) { return new(DesktopReloadStatus.ProtocolError); }
            catch (IOException) { return new(DesktopReloadStatus.Failed, Code: "reload-channel-closed"); }
        }

        internal static async Task<NamedPipeClientStream> ConnectAsync(string name, int session, int connectMs, CancellationToken token)
        {
            using var identity = WindowsIdentity.GetCurrent();
            var user = identity.User ?? throw new UnauthorizedAccessException();
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
            try
            {
                await pipe.ConnectAsync(connectMs, token).ConfigureAwait(false);
                // CurrentUserOnly compares the token's default owner, which can be
                // Administrators. This endpoint explicitly belongs to the user SID.
                VerifyOwner(pipe, user);
                if (!DesktopReloadServer.ServerSession(pipe.SafePipeHandle, session)) throw new UnauthorizedAccessException();
                pipe.ReadMode = PipeTransmissionMode.Message;
                return pipe;
            }
            catch
            {
                pipe.Dispose();
                throw;
            }
        }

        internal static void VerifyOwner(NamedPipeClientStream pipe, SecurityIdentifier user)
        {
            if (user == null || !user.Equals(pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier))))
                throw new UnauthorizedAccessException();
        }
    }

    internal sealed class DesktopReloadServer : IAsyncDisposable
    {
        private readonly NamedPipeServerStream pipe;
        private readonly CancellationTokenSource stop = new();
        private readonly Func<CancellationToken, Task<DesktopReloadResult>> reload;
        private readonly int session;
        private readonly TimeSpan requestTimeout;
        private int disposed;
        internal Task Completion { get; }
        internal DesktopReloadServer(Func<CancellationToken, Task<DesktopReloadResult>> reload,
            string name = null, int? session = null, TimeSpan? requestTimeout = null)
        {
            this.reload = reload ?? throw new ArgumentNullException(nameof(reload));
            this.session = session ?? DesktopReloadClient.Session;
            this.requestTimeout = requestTimeout ?? TimeSpan.FromSeconds(4);
            pipe = Open(name ?? DesktopReloadClient.PipeName);
            Completion = Task.Run(RunAsync);
        }
        private async Task RunAsync()
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(stop.Token).ConfigureAwait(false);
                    pipe.ReadMode = PipeTransmissionMode.Message;
                    using var request = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    request.CancelAfter(requestTimeout);
                    DesktopReloadResult result;
                    bool admitted = ClientSession(pipe.SafePipeHandle, session);
                    {
                        var bytes = new byte[134];
                        int count = await pipe.ReadAsync(bytes, request.Token).ConfigureAwait(false);
                        if (count == 0) throw new EndOfStreamException();
                        if (!pipe.IsMessageComplete) throw new InvalidDataException();
                        if (!admitted) result = new(DesktopReloadStatus.Denied);
                        else if (!bytes.AsSpan(0, count).SequenceEqual(DesktopReloadWire.Request))
                        {
                            result = new(DesktopReloadStatus.ProtocolError);
                        }
                        else
                        {
                            // A closed client or any second message revokes the
                            // admission token before queued UI work can publish.
                            var disconnect = ObserveDisconnect(request);
                            try
                            {
                                result = await reload(request.Token).WaitAsync(request.Token).ConfigureAwait(false);
                                if (request.IsCancellationRequested) result = new(stop.IsCancellationRequested ? DesktopReloadStatus.Stopped : DesktopReloadStatus.TimedOut);
                            }
                            catch (OperationCanceledException) { result = new(stop.IsCancellationRequested ? DesktopReloadStatus.Stopped : DesktopReloadStatus.TimedOut); }
                            catch (Exception) { result = new(DesktopReloadStatus.Failed, Code: "reload-request-failed"); }
                            finally { request.Cancel(); await disconnect.ConfigureAwait(false); }
                        }
                    }
                    // Delivery acknowledgement prevents DisconnectNamedPipe from
                    // discarding a buffered reply. Never wait indefinitely for it.
                    using var acknowledge = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                    acknowledge.CancelAfter(TimeSpan.FromMilliseconds(500));
                    await pipe.WriteAsync(DesktopReloadWire.Encode(result), acknowledge.Token).ConfigureAwait(false);
                    var ack = new byte[2];
                    int received = await pipe.ReadAsync(ack, acknowledge.Token).ConfigureAwait(false);
                    if (received != 1 || ack[0] != 172 || !pipe.IsMessageComplete) throw new InvalidDataException();
                }
                catch (Exception error) when (error is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException or TimeoutException) { }
                finally
                {
                    if (!stop.IsCancellationRequested)
                        try { pipe.Disconnect(); }
                        catch (Exception error) when (error is IOException or InvalidOperationException) { }
                }
            }
        }
        private async Task ObserveDisconnect(CancellationTokenSource request)
        {
            try { await pipe.ReadAsync(new byte[1], request.Token).ConfigureAwait(false); request.Cancel(); }
            catch (OperationCanceledException) { }
            catch (IOException) { request.Cancel(); }
        }
        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref disposed, 1) != 0) { await Completion.ConfigureAwait(false); return; }
            stop.Cancel(); pipe.Dispose();
            await Completion.ConfigureAwait(false);
            stop.Dispose();
        }
        // The owner and the sole DACL entry must both identify the user.
        // Native mode also rejects SMB/remote callers and preserves first-instance
        // ownership for this server's entire accept/disconnect lifetime.
        internal static NamedPipeServerStream Open(string name)
        {
            using var identity = WindowsIdentity.GetCurrent();
            string sid = identity.User?.Value ?? throw new UnauthorizedAccessException();
            if (!ConvertStringSecurityDescriptorToSecurityDescriptor("O:" + sid + "D:P(A;;GA;;;" + sid + ")", 1, out var descriptor, out _)) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor };
                var handle = CreateNamedPipe(@"\\.\pipe\" + name, 0x40080003, 0x0000000e, 1, 256, 256, 0, ref attributes);
                if (handle.IsInvalid) { int error = Marshal.GetLastWin32Error(); handle.Dispose(); throw new Win32Exception(error); }
                try { return new NamedPipeServerStream(PipeDirection.InOut, true, false, handle); }
                catch { handle.Dispose(); throw; }
            }
            finally { LocalFree(descriptor); }
        }
        internal static bool ServerSession(SafePipeHandle handle, int session) => GetNamedPipeServerSessionId(handle, out uint actual) && actual == session;
        private static bool ClientSession(SafePipeHandle handle, int session) => GetNamedPipeClientSessionId(handle, out uint actual) && actual == session;
        [StructLayout(LayoutKind.Sequential)] private struct SecurityAttributes { public int Length; public IntPtr Descriptor; [MarshalAs(UnmanagedType.Bool)] public bool Inherit; }
        [DllImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string text, uint revision, out IntPtr descriptor, out uint size);
        [DllImport("kernel32.dll", EntryPoint = "CreateNamedPipeW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern SafePipeHandle CreateNamedPipe(string name, uint open, uint mode, uint instances, uint output, uint input, uint timeout, ref SecurityAttributes attributes);
        [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetNamedPipeClientSessionId(SafePipeHandle pipe, out uint session);
        [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetNamedPipeServerSessionId(SafePipeHandle pipe, out uint session);
    }
}
