// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using PlanBDesktop.Infrastructure.Services;
using Microsoft.Extensions.Hosting;

namespace PlanBDesktop.Tests.Fixtures
{
    internal sealed class MetadataCacheRig : IDisposable
    {
        internal readonly Model State = new Model();
        internal readonly Clock Time = new Clock();
        internal readonly Lifetime Host = new Lifetime();
        internal readonly WindowIdentityLookup Lookup;
        internal readonly WindowMetadataService Service;
        internal MetadataCacheRig(int capacity = 128, int admission = 256)
        {
            Lookup = new WindowIdentityLookup(new Frame(State), new FileMetadataLookup(new Images(State)));
            Service = new WindowMetadataService(Lookup, Host, capacity, admission, Time);
        }
        public void Dispose() => Service.Dispose();
        internal sealed class Model
        {
            internal uint Pid = 7;
            internal long Started = 42;
            internal string Aumid = "Example_abc!Draw", PackageRevision = "package-one";
            internal string ProcessAumid;
            internal ImageRevision Image = new ImageRevision(1, 2, 3, 4);
            internal int PackageCalls, VersionCalls, RevisionReads;
            internal bool MissingPackage, Denied;
            internal bool ProcessDenied, WindowIdDenied, ProcessAumidUnavailable;
            internal Action BeforeCapture;
            internal Action<ImageRevision> BeforeVersion;
            internal string Product = "Product";
            internal string PackageNameOverride;
            internal Exception VersionFailure;
            internal int PackageRevisionReads, MissingPackageRevisionAt;
        }
        private sealed class Frame : IWindowIdentitySource
        {
            private readonly Model state;
            internal Frame(Model state) => this.state = state;
            public uint GetProcessId(IntPtr window) { state.BeforeCapture?.Invoke(); return state.Pid; }
            public string GetWindowAumid(IntPtr window) => state.WindowIdDenied ? throw new UnauthorizedAccessException() : state.Aumid;
            public ProcessIdentity ReadProcess(uint processId) => state.ProcessDenied ? null :
                new ProcessIdentity(state.ProcessAumid, @"C:\Apps\Editor.exe", state.Started, state.ProcessAumidUnavailable);
            public bool IsProcessCurrent(uint processId, long started) => state.Pid == processId && state.Started == started;
            public string GetPackageRevision(string exactAumid) =>
                Interlocked.Increment(ref state.PackageRevisionReads) == state.MissingPackageRevisionAt ? null : state.PackageRevision;
            public PackagedIdentity FindPackage(string exactAumid)
            {
                Interlocked.Increment(ref state.PackageCalls);
                return state.MissingPackage ? null : new PackagedIdentity(exactAumid, state.PackageNameOverride ??
                    (CultureInfo.CurrentUICulture.Name == "de-DE" ? "Zeichnen" : exactAumid.EndsWith("Write", StringComparison.Ordinal) ? "Write" : "Draw"), true);
            }
        }
        private sealed class Images : IImageMetadataSource
        {
            private readonly Model state;
            internal Images(Model state) => this.state = state;
            public IImageMetadataLease OpenLocalImage(string path) => state.Denied ? null : new Lease(state);
            private sealed class Lease : IImageMetadataLease
            {
                private readonly Model state;
                private readonly ImageRevision initial;
                private readonly string product;
                internal Lease(Model state) { this.state = state; initial = state.Image; product = state.Product; }
                public ImageRevision ReadRevision() { Interlocked.Increment(ref state.RevisionReads); return state.Image; }
                public ImageVersionFields ReadVersion()
                {
                    Interlocked.Increment(ref state.VersionCalls); state.BeforeVersion?.Invoke(initial);
                    if (state.VersionFailure != null) throw state.VersionFailure;
                    return new ImageVersionFields(product, "Description");
                }
                public void Dispose() { }
            }
        }
        internal sealed class Clock : TimeProvider
        {
            private long ticks = new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero).Ticks;
            public override DateTimeOffset GetUtcNow() => new DateTimeOffset(Interlocked.Read(ref ticks), TimeSpan.Zero);
            internal void Advance(TimeSpan span) => Interlocked.Add(ref ticks, span.Ticks);
        }
        internal sealed class Lifetime : IHostApplicationLifetime
        {
            private readonly CancellationTokenSource stop = new CancellationTokenSource();
            public CancellationToken ApplicationStarted => CancellationToken.None;
            public CancellationToken ApplicationStopping => stop.Token;
            public CancellationToken ApplicationStopped => CancellationToken.None;
            public void StopApplication() => stop.Cancel();
        }
    }
    internal sealed class QueuedNameContext : SynchronizationContext
    {
        private readonly object gate = new object();
        private readonly List<(SendOrPostCallback Callback, object State)> posts = new List<(SendOrPostCallback, object)>();
        internal bool Reject;
        internal int Count { get { lock (gate) return posts.Count; } }
        public override void Post(SendOrPostCallback callback, object state)
        { if (Reject) throw new InvalidOperationException("Synthetic dispatcher shutdown"); lock (gate) posts.Add((callback, state)); }
        internal void Drain(bool reverse = false)
        {
            (SendOrPostCallback Callback, object State)[] batch;
            lock (gate) { batch = posts.ToArray(); posts.Clear(); }
            if (reverse) Array.Reverse(batch);
            foreach (var post in batch) post.Callback(post.State);
        }
    }
}
