// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Infrastructure.Services;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class LauncherPackageNameTests
    {
        [Theory]
        [InlineData(null)] [InlineData("")] [InlineData("C:\\Private\\Docs\\bad.exe")] [InlineData("opaque")]
        public async Task InvalidRegistrationNeverReachesAdapter(string id)
        {
            var source = new Packages();
            var result = await new WindowIdentityLookup(source).ReadPackageAsync(id);
            Assert.Null(result.PackagedName); Assert.Equal(0, source.Reads);
            Assert.Equal(id, result.ExactAumid);
        }
        [Fact]
        public async Task OpaqueExactAliasSurvivesOptionalMetadataRefresh()
        {
            var source = new Packages();
            var resolver = new PlanBDesktop.Common.AppNameResolver(new PlanBDesktop.Common.AppNameAliases(aumids:
                new System.Collections.Generic.Dictionary<string, string> { ["Classic.Explicit.Id"] = "Editor" }));
            var result = await new WindowIdentityLookup(source).ReadPackageAsync("Classic.Explicit.Id");
            Assert.Equal("Editor", resolver.Resolve(result).Label);
            Assert.Equal(0, source.Reads);
        }
        [Fact]
        public async Task ExactVerifiedLocalizedPackageAndRevisionAreRequired()
        {
            var source = new Packages(); var lookup = new WindowIdentityLookup(source);
            Assert.Equal("制作", (await lookup.ReadPackageAsync("Example_abc!Draw")).PackagedName);
            source.Package = new PackagedIdentity("Other_abc!Draw", "Wrong", true);
            Assert.Null((await lookup.ReadPackageAsync("Example_abc!Draw")).PackagedName);
            source.Package = new PackagedIdentity("Example_abc!Draw", "Unverified", false);
            Assert.Null((await lookup.ReadPackageAsync("Example_abc!Draw")).PackagedName);
            source.Package = new PackagedIdentity("Example_abc!Draw", "制作", true); source.Replace = true;
            Assert.Null((await lookup.ReadPackageAsync("Example_abc!Draw")).PackagedName);
        }
        [Fact]
        public async Task MissingDeniedAndCancelledPackageReadsAreSafe()
        {
            var source = new Packages { Package = null }; var lookup = new WindowIdentityLookup(source);
            Assert.Null((await lookup.ReadPackageAsync("Example_abc!Draw")).PackagedName);
            source.Denied = true; Assert.Null((await lookup.ReadPackageAsync("Example_abc!Draw")).PackagedName);
            using var cancel = new CancellationTokenSource(); cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.ReadPackageAsync("Example_abc!Draw", cancel.Token));
        }
        private sealed class Packages : IWindowIdentitySource
        {
            internal int Reads; internal bool Replace, Denied;
            internal PackagedIdentity Package = new("Example_abc!Draw", "制作", true);
            public uint GetProcessId(IntPtr window) => throw new InvalidOperationException();
            public string GetWindowAumid(IntPtr window) => throw new InvalidOperationException();
            public ProcessIdentity ReadProcess(uint processId) => throw new InvalidOperationException();
            public bool IsProcessCurrent(uint processId, long started) => throw new InvalidOperationException();
            public string GetPackageRevision(string id) { Reads++; return Replace && Reads % 2 == 0 ? "changed" : "one"; }
            public PackagedIdentity FindPackage(string id) { if (Denied) throw new UnauthorizedAccessException(); return Package; }
        }
    }
}
