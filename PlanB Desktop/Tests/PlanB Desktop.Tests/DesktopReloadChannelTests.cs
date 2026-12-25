// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using Xunit;
#pragma warning disable CA2022 // These tests deliberately receive one pipe message or disconnect notification.

namespace PlanBDesktop.Tests
{
    [Collection("Lifecycle")]
    public sealed class DesktopReloadChannelTests
    {
        private static string Name() => "PlanB.reload.test." + Guid.NewGuid().ToString("N");
        private static readonly DesktopReloadResult Applied = new(DesktopReloadStatus.Applied, new string('A', 64));
        [Theory]
        [InlineData(0)] [InlineData(3)] [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)]
        public void BoundedReplyRoundTripsEveryStatus(int status)
        {
            var value = new DesktopReloadResult((DesktopReloadStatus)status, status == 0 ? new string('A', 64) : null, "configuration-test");
            Assert.Equal(value, DesktopReloadWire.Decode(DesktopReloadWire.Encode(value)));
        }
        [Theory]
        [InlineData(1, null, null)] [InlineData(0, null, null)] [InlineData(3, "A", null)] [InlineData(3, null, "C:\\Private\\CANARY")]
        public void InvalidResultsCannotProduceWireOutput(int status, string revision, string code) =>
            Assert.Throws<InvalidDataException>(() => DesktopReloadWire.Encode(new((DesktopReloadStatus)status, revision, code)));
        [Fact]
        public void MalformedRepliesAreRejectedBeforeDisplay()
        {
            var valid = DesktopReloadWire.Encode(Applied);
            for (int i = 0; i < valid.Length; i++)
            {
                var malformed = valid.ToArray(); malformed[i] = 255;
                Assert.Throws<InvalidDataException>(() => DesktopReloadWire.Decode(malformed));
            }
            Assert.Throws<InvalidDataException>(() => DesktopReloadWire.Decode(new byte[0]));
            Assert.Throws<InvalidDataException>(() => DesktopReloadWire.Decode(valid.Concat(new byte[] { 1 }).ToArray()));
        }
        [Fact]
        public async Task PipeOwnerMustMatchTheAccountEvenWhenTheDefaultOwnerIsAGroup()
        {
            string name = Name();
            using var server = DesktopReloadServer.Open(name);
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var accepted = server.WaitForConnectionAsync(stop.Token);
            using var client = await DesktopReloadClient.ConnectAsync(name, DesktopReloadClient.Session, 1000, stop.Token);
            await accepted;
            using var identity = WindowsIdentity.GetCurrent();
            Assert.Equal(identity.User, client.GetAccessControl().GetOwner(typeof(SecurityIdentifier)));
            var administrators = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
            Assert.Throws<UnauthorizedAccessException>(() => DesktopReloadClient.VerifyOwner(client, administrators));
        }

        [Fact]
        public async Task NativeChannelAuthenticatesAndSerializesConcurrentRequests()
        {
            string name = Name(); int calls = 0;
            await using var server = new DesktopReloadServer(_ => { Interlocked.Increment(ref calls); return Task.FromResult(Applied); }, name);
            var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default, 3000)));
            Assert.All(results, result => Assert.Equal(Applied, result)); Assert.Equal(4, calls);
        }
        [Fact]
        public async Task KernelSessionChecksDenyBothDirectionsWithoutInvocation()
        {
            string name = Name(); int calls = 0;
            await using (var server = new DesktopReloadServer(_ => { calls++; return Task.FromResult(Applied); }, name))
                Assert.Equal(DesktopReloadStatus.Denied, (await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session + 1, default)).Status);
            await using (var server = new DesktopReloadServer(_ => { calls++; return Task.FromResult(Applied); }, name, DesktopReloadClient.Session + 1))
                Assert.Equal(DesktopReloadStatus.Denied, (await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default)).Status);
            Assert.Equal(0, calls);
        }
        [Fact]
        public async Task MissingInstanceAndCanceledClientHaveDistinctResults()
        {
            Assert.Equal(DesktopReloadStatus.NoInstance, (await DesktopReloadClient.RequestAsync(Name(), DesktopReloadClient.Session, default, 20)).Status);
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            Assert.Equal(DesktopReloadStatus.TimedOut, (await DesktopReloadClient.RequestAsync(Name(), DesktopReloadClient.Session, cancel.Token)).Status);
        }
        [Fact]
        public async Task EndpointKeepsFirstInstanceOwnershipAndReleasesItOnStop()
        {
            string name = Name(); var server = new DesktopReloadServer(_ => Task.FromResult(Applied), name);
            Assert.Throws<System.ComponentModel.Win32Exception>(() => new DesktopReloadServer(_ => Task.FromResult(Applied), name));
            await server.DisposeAsync(); await server.DisposeAsync();
            await using var replacement = new DesktopReloadServer(_ => Task.FromResult(Applied), name);
            Assert.Equal(Applied, await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default));
        }
        [Fact]
        public async Task TimeoutCancelsOwnedWorkAndEndpointCanRecover()
        {
            string name = Name(); var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var server = new DesktopReloadServer(async token =>
            {
                try { await Task.Delay(Timeout.Infinite, token); return Applied; }
                finally { canceled.TrySetResult(); }
            }, name, requestTimeout: TimeSpan.FromMilliseconds(100));
            Assert.Equal(DesktopReloadStatus.TimedOut, (await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default)).Status);
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public async Task UnknownOrTrailingRequestNeverInvokesCoordinator(bool trailing)
        {
            string name = Name(); int calls = 0;
            await using var server = new DesktopReloadServer(_ => { calls++; return Task.FromResult(Applied); }, name);
            using var client = await DesktopReloadClient.ConnectAsync(name, DesktopReloadClient.Session, 1000, default);
            byte[] request = trailing ? DesktopReloadWire.Request.Concat(new byte[] { 1 }).ToArray() : new byte[] { 80, 66, 82, 1, 2 };
            await client.WriteAsync(request);
            var reply = new byte[7]; await client.ReadExactlyAsync(reply).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(DesktopReloadStatus.ProtocolError, DesktopReloadWire.Decode(reply).Status); Assert.Equal(0, calls);
        }
        [Fact]
        public async Task ClientDisconnectRevokesRequestBeforeDelayedAction()
        {
            string name = Name(); var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); bool acted = false;
            await using var server = new DesktopReloadServer(async token =>
            {
                entered.SetResult();
                try { await Task.Delay(Timeout.Infinite, token); acted = true; return Applied; }
                finally { settled.SetResult(); }
            }, name);
            using (var client = await DesktopReloadClient.ConnectAsync(name, DesktopReloadClient.Session, 1000, default))
            { await client.WriteAsync(DesktopReloadWire.Request); await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); }
            await settled.Task.WaitAsync(TimeSpan.FromSeconds(5)); Assert.False(acted);
        }
        [Fact]
        public async Task ExplicitHostRegistrationOwnsAndStopsEndpointIdempotently()
        {
            string name = Name(); var endpoint = new DesktopReloadEndpoint(_ => Task.FromResult(Applied), name);
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            await endpoint.StartAsync(cancel.Token);
            await endpoint.StartAsync(default); await endpoint.StartAsync(default);
            Assert.Equal(Applied, await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default));
            var stopping = endpoint.StopAsync(default);
            Assert.Same(stopping, endpoint.StopAsync(default));
            await stopping; endpoint.Dispose();
            await endpoint.StartAsync(default);
            Assert.Equal(DesktopReloadStatus.NoInstance, (await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default, 20)).Status);
        }
        [Fact]
        public async Task EndpointCollisionDoesNotTakeDownDesktopServiceLifetime()
        {
            string name = Name(); await using var owner = new DesktopReloadServer(_ => Task.FromResult(Applied), name);
            var endpoint = new DesktopReloadEndpoint(_ => Task.FromResult(Applied), name);
            await endpoint.StartAsync(default); await endpoint.StopAsync(default);
            Assert.Equal(Applied, await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default));
        }
        [Fact]
        public async Task HandlerFailureReturnsFixedFailureAndServerRecovers()
        {
            string name = Name(); int calls = 0;
            await using var server = new DesktopReloadServer(_ => ++calls == 1 ? throw new InvalidOperationException("private-CANARY") : Task.FromResult(Applied), name);
            var failure = await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default);
            Assert.Equal(DesktopReloadStatus.Failed, failure.Status); Assert.Equal("reload-request-failed", failure.Code);
            Assert.Equal(Applied, await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default));
        }
        [Theory]
        [InlineData("malformed")] [InlineData("oversized")] [InlineData("trailing")] [InlineData("closed")] [InlineData("split")]
        public async Task ClientRejectsMalformedOrClosedServerWithoutDisplayingPayload(string mode)
        {
            string name = Name(); using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var server = DesktopReloadServer.Open(name);
            var serve = Task.Run(async () =>
            {
                await server.WaitForConnectionAsync(stop.Token);
                await server.ReadExactlyAsync(new byte[5], stop.Token);
                if (mode == "closed") { server.Disconnect(); return; }
                var frame = mode == "oversized" ? new byte[] { 80, 66, 83, 1, 0, 255, 255 } : mode == "trailing" ? DesktopReloadWire.Encode(Applied).Concat(new byte[] { 1 }).ToArray() : mode == "split" ? DesktopReloadWire.Encode(Applied) : new byte[7];
                if (mode == "split") { await server.WriteAsync(frame.AsMemory(0, 3), stop.Token); await server.WriteAsync(frame.AsMemory(3), stop.Token); }
                else await server.WriteAsync(frame, stop.Token);
                await server.ReadAsync(new byte[1], stop.Token);
            });
            try
            {
                var result = await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, stop.Token);
                Assert.Equal(mode == "closed" ? DesktopReloadStatus.Failed : DesktopReloadStatus.ProtocolError, result.Status);
            }
            finally { stop.Cancel(); try { await serve; } catch (Exception error) when (error is OperationCanceledException or IOException) { } }
        }
        [Theory]
        [InlineData("oversized")] [InlineData("split")] [InlineData("short")] [InlineData("disconnected")]
        public async Task MalformedClientCannotKillEndpointOrAssembleAnOperationAcrossMessages(string mode)
        {
            string name = Name(); int calls = 0;
            await using var server = new DesktopReloadServer(_ => { calls++; return Task.FromResult(Applied); }, name);
            using (var client = await DesktopReloadClient.ConnectAsync(name, DesktopReloadClient.Session, 1000, default))
            {
                if (mode != "disconnected")
                {
                    try
                    {
                        if (mode == "oversized") await client.WriteAsync(new byte[1024]);
                        else if (mode == "split") { await client.WriteAsync(DesktopReloadWire.Request.AsMemory(0, 2)); await client.WriteAsync(DesktopReloadWire.Request.AsMemory(2)); }
                        else await client.WriteAsync(DesktopReloadWire.Request.AsMemory(0, 2));
                        var frame = new byte[136]; int count = await client.ReadAsync(frame).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
                        if (count != 0) Assert.NotEqual(DesktopReloadStatus.Applied, DesktopReloadWire.Decode(frame.AsSpan(0, count).ToArray()).Status);
                    }
                    catch (IOException) { }
                }
            }
            Assert.Equal(0, calls);
            Assert.Equal(Applied, await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default, 3000));
            Assert.Equal(1, calls);
        }
        [Fact]
        public async Task ClientTimeoutSettlesHandlerAndReplyIoBeforeAnotherRequest()
        {
            string name = Name(); int calls = 0;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var server = new DesktopReloadServer(async token =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                {
                    entered.SetResult();
                    try { await Task.Delay(Timeout.Infinite, token); }
                    finally { settled.SetResult(); }
                }
                return Applied;
            }, name);
            using var cancel = new CancellationTokenSource();
            var first = DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, cancel.Token);
            try
            {
                await entered.Task.WaitAsync(TimeSpan.FromSeconds(5)); cancel.Cancel();
                Assert.Equal(DesktopReloadStatus.TimedOut, (await first.WaitAsync(TimeSpan.FromSeconds(5))).Status);
                await settled.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(Applied, await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default));
                Assert.Equal(2, calls);
            }
            finally { cancel.Cancel(); await first.WaitAsync(TimeSpan.FromSeconds(5)); }
            await server.DisposeAsync(); Assert.True(server.Completion.IsCompletedSuccessfully);
            await using var replacement = new DesktopReloadServer(_ => Task.FromResult(Applied), name);
        }
        [Fact]
        public async Task UnacknowledgedReplyDeadlineReleasesIoAndAllowsNextConnection()
        {
            string name = Name(); int calls = 0;
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var server = new DesktopReloadServer(_ =>
            { Interlocked.Increment(ref calls); entered.TrySetResult(); return Task.FromResult(Applied); }, name);
            using var unread = await DesktopReloadClient.ConnectAsync(name, DesktopReloadClient.Session, 1000, default);
            await unread.WriteAsync(DesktopReloadWire.Request);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(Applied, await DesktopReloadClient.RequestAsync(name, DesktopReloadClient.Session, default));
            Assert.Equal(2, calls);
            await server.DisposeAsync(); Assert.True(server.Completion.IsCompletedSuccessfully);
        }
    }
}
