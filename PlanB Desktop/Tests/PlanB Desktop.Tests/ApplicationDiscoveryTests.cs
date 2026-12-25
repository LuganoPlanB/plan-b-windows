// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using PlanBDesktop.Common;
using PlanBDesktop.Tests.Fixtures;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ApplicationDiscoveryTests
    {
        private static ApplicationDiscoveryObservation Item(int id, AppNameInput input, ApplicationInventorySources source = ApplicationInventorySources.Catalog, bool available = true) => new(id.ToString("X64"), input, source, available);
        private static AppNameInput Exe(string exe, string product = null, string description = null) => new(ExecutableLeaf: exe, ProductName: product, FileDescription: description);
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EditorCanIncludeKnownNamesWithoutUsingManualValuesOrReplacingChildLeafWithSharedHost(bool reverse)
        {
            var source=new[]{Item(1,new("Example_abc!Draw","Code.exe","Draw")),Item(1,new("Example_abc!Draw","ApplicationFrameHost.exe",ProductName:"Host Product"),ApplicationInventorySources.ActiveWindow)};
            var report=ApplicationDiscovery.Compile(reverse ? source.Reverse() : source,new(executables:new Dictionary<string,string>{{"Code.exe","Manual"}}),includeKnown:true);
            var row=Assert.Single(report.Suggestions);
            Assert.Equal("Code",row.Label);Assert.Equal("Code.exe",row.NamingInput.ExecutableLeaf);
            Assert.Equal(AppNameSource.ShippedExecutableAlias,row.NameSource);Assert.DoesNotContain("Manual",JsonSerializer.Serialize(report));
            Assert.True(row.ConflictingMetadata);
        }
        [Fact]
        public void IdentityDeduplicatesAcrossSourcesAndOrderDoesNotChooseAName()
        {
            var source = new[]
            {
                Item(1, new("Example_abc!Draw", PackagedName: "Studio")),
                Item(1, new("Example_abc!Draw", PackagedName: "Studio"), ApplicationInventorySources.RegisteredPackage),
                Item(1, new("Example_abc!Draw", "host.exe", "Studio"), ApplicationInventorySources.ActiveWindow)
            };
            var first = ApplicationDiscovery.Compile(source);
            var second = ApplicationDiscovery.Compile(source.Reverse());
            var result = Assert.Single(first.Suggestions);
            Assert.Equal("Studio", result.Label);
            Assert.Equal(ApplicationAliasKind.Aumid, result.Kind);
            Assert.Equal((ApplicationInventorySources)7, result.InventorySources);
            Assert.Equal(AppNameSource.PackagedName, result.NameSource);
            Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second));
            Assert.Equal(0, first.UnresolvedCount + first.KnownAliasCount + first.CollisionCount);
        }

        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void KnownExecutableEvidenceSuppressesPackageDuplicateRegardlessOfInputOrder(bool user, bool reverse)
        {
            string executable = user ? "PrivateEditor.exe" : "Code.exe";
            var source = new[]
            {
                Item(1, new("Example_abc!Draw", PackagedName: "Studio"), ApplicationInventorySources.RegisteredPackage),
                Item(1, new("Example_abc!Draw", executable, "Studio"), ApplicationInventorySources.ActiveWindow, false)
            };
            var aliases = new AppNameAliases(executables: new Dictionary<string, string> { ["PrivateEditor.exe"] = "Manual" });
            var report = ApplicationDiscovery.Compile(reverse ? source.Reverse() : source, aliases);
            Assert.Empty(report.Suggestions);
            Assert.Equal(1, report.KnownAliasCount);
            Assert.Equal(0, report.UnresolvedCount);
        }

        [Fact]
        public void ExactUserAumidAndAllShippedDefaultsAreSkippedWithoutDuplicatedTables()
        {
            var source = AppNameResolver.ShippedAliases.Executables.Select((p, index) => Item(index + 1, Exe(p.Key.ToUpperInvariant()))).ToList();
            source.Add(Item(100, new("Example_abc!Draw", "ApplicationFrameHost.exe", "Studio")));
            var report = ApplicationDiscovery.Compile(source, new(aumids: new Dictionary<string, string> { ["Example_abc!Draw"] = "Manual" }));
            Assert.Empty(report.Suggestions);
            Assert.Equal(AppNameResolver.ShippedAliases.Executables.Count + 1, report.KnownAliasCount);
        }

        [Fact]
        public void LiveUserAliasesNeverSupplySuggestedNamesAndHostHintsDoNotSuppressChildren()
        {
            var previous = ApplicationAliases.Current;
            try
            {
                ApplicationAliases.Publish(new(executables: new Dictionary<string, string> { ["PrivateEditor.exe"] = "Manual" }));
                var suggestion = Assert.Single(ApplicationDiscovery.Compile(new[] { Item(1, Exe("PrivateEditor.exe", "Studio")) }).Suggestions);
                Assert.Equal("Studio", suggestion.Label);
                Assert.Equal(AppNameSource.ProductName, suggestion.NameSource);
                var hostAlias = new AppNameAliases(executables: new Dictionary<string, string> { ["ApplicationFrameHost.exe"] = "Host hint" });
                Assert.Equal("Draw", Assert.Single(ApplicationDiscovery.Compile(new[] { Item(2, new("Example_abc!Draw", "ApplicationFrameHost.exe", "Draw")) }, hostAlias).Suggestions).Label);
            }
            finally
            {
                ApplicationAliases.Publish(previous);
            }
        }

        [Fact]
        public void SharedBasenameAndSharedLabelRemainDifferentTargetsWithExplicitCollisionCounts()
        {
            var report = ApplicationDiscovery.Compile(new[] { Item(1, Exe("Editor.exe", "First Studio")), Item(2, Exe("EDITOR.EXE", "Second Studio")), Item(3, Exe("Other.exe", "First Studio")) });
            Assert.Equal(3, report.Suggestions.Count);
            Assert.Equal(3, report.CollisionCount);
            Assert.Equal(3, report.Suggestions.Select(v => v.Identity).Distinct().Count());
            Assert.All(report.Suggestions.Take(2), row => Assert.Equal(2, row.AliasTargetCount));
            Assert.All(report.Suggestions.Where(row => row.Label == "First Studio"), row => Assert.Equal(2, row.LabelTargetCount));
        }

        [Fact]
        public void SeveralExactAumidsSharingOneExecutableStayDistinct()
        {
            var report = ApplicationDiscovery.Compile(new[] { Item(1, new("Example_abc!Draw", "host.exe", "Draw")), Item(2, new("Example_abc!Write", "host.exe", "Write")) });
            Assert.Equal(2, report.Suggestions.Count);
            Assert.All(report.Suggestions, row => Assert.Equal(ApplicationAliasKind.Aumid, row.Kind));
            Assert.Equal(0, report.CollisionCount);
        }

        [Theory]
        [InlineData("7-Zip", "7-Zip")]
        [InlineData("1Password", "1Password")]
        [InlineData("制作", "制作")]
        [InlineData("مرحبا", "مرحبا")]
        [InlineData("Editor 17.4.2", "Editor")]
        [InlineData("Editor x64", "Editor")]
        public void SuggestionsReuseTheSingleConciseTextPolicy(string product, string expected)
        {
            var report = ApplicationDiscovery.Compile(new[] { Item(1, Exe("Unlisted.exe", product)) });
            Assert.Equal(expected, Assert.Single(report.Suggestions).Label);
        }

        [Fact]
        public void UnsafeMetadataCannotEscapeThroughSuggestionsOrDiagnosticRepresentations()
        {
            Assert.NotEmpty(AppNamePrivacyFixtures.FindLeaks(AppNamePrivacyFixtures.Canaries.Select(c => c.UnsafeProjection)));
            var source = AppNamePrivacyFixtures.Canaries.Where(c => c.Kind is AppNameCanaryKind.Path or AppNameCanaryKind.Document).Select((c, i) => Item(i + 1, Exe("Unlisted.exe", c.UnsafeProjection, "Safe Editor"))).ToArray();
            var report = ApplicationDiscovery.Compile(source);
            Assert.All(report.Suggestions, row => Assert.Equal("Safe Editor", row.Label));
            Assert.Empty(AppNamePrivacyFixtures.FindLeaks(report.Suggestions.Select(row => row.Label)));
            Assert.All(source, row => Assert.Equal(nameof(ApplicationDiscoveryObservation), row.ToString()));
            Assert.All(report.Suggestions, row => Assert.Equal(nameof(ApplicationAliasSuggestion), row.ToString()));
            Assert.Equal(nameof(ApplicationDiscoveryReport), report.ToString());
            Assert.DoesNotContain("Private", JsonSerializer.Serialize(report));
        }

        [Fact]
        public void MissingMetadataUsesSafeStemButUnavailableAndGenericIdentitiesAreCounted()
        {
            var report = ApplicationDiscovery.Compile(new[] { Item(1, Exe("UniqueEditor.exe")), Item(2, Exe("Inaccessible.exe"), available: false), Item(3, new("Example_abc!Unknown", "ApplicationFrameHost.exe")), Item(4, new()) });
            Assert.Equal("UniqueEditor", Assert.Single(report.Suggestions).Label);
            Assert.Equal(3, report.UnresolvedCount);
        }

        [Fact]
        public void BestMetadataWinsAndEqualPriorityConflictIsDeterministicAndExplicit()
        {
            var source = new[]
            {
                Item(1, Exe("Unlisted.exe", description: "Description")),
                Item(1, Exe("unlisted.exe", "Zebra")),
                Item(1, Exe("Unlisted.exe", "Alpha"))
            };
            var first = Assert.Single(ApplicationDiscovery.Compile(source).Suggestions);
            var reverse = Assert.Single(ApplicationDiscovery.Compile(source.Reverse()).Suggestions);
            Assert.Equal("Alpha", first.Label);
            Assert.True(first.ConflictingMetadata);
            Assert.True(first.RequiresSelection);
            Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(reverse));
        }

        [Fact]
        public void OneUnavailableDuplicateDoesNotHideGoodMetadataOrItsSource()
        {
            var report = ApplicationDiscovery.Compile(new[] { Item(1, Exe("Unlisted.exe"), available: false), Item(1, Exe("Unlisted.exe", "Studio"), ApplicationInventorySources.ActiveWindow) });
            var row = Assert.Single(report.Suggestions);
            Assert.Equal("Studio", row.Label);
            Assert.Equal(ApplicationInventorySources.Catalog | ApplicationInventorySources.ActiveWindow, row.InventorySources);
        }

        [Fact]
        public void InvalidTokensKeysSourcesAndTokenIdentityDisagreementFailClosed()
        {
            var invalid = new ApplicationDiscoveryObservation[]
            {
                null,
                new("C:\\Private\\Docs\\", Exe("Unlisted.exe"), ApplicationInventorySources.Catalog),
                new(new string ('G', 64), Exe("Unlisted.exe"), ApplicationInventorySources.Catalog),
                Item(1, null),
                Item(2, Exe("C:\\Private\\Docs\\Editor.exe")),
                Item(3, new("Example*Unsafe")),
                Item(4, Exe("Unlisted.exe"), (ApplicationInventorySources)0),
                Item(5, Exe("Unlisted.exe"), (ApplicationInventorySources)8),
                Item(6, Exe("First.exe")),
                Item(6, Exe("Second.exe"))
            };
            var report = ApplicationDiscovery.Compile(invalid, failedSources: 2, truncatedSources: 1);
            Assert.Empty(report.Suggestions);
            Assert.Equal(9, report.UnresolvedCount);
            Assert.Equal(2, report.FailedSources);
            Assert.Equal(1, report.TruncatedSources);
            Assert.Throws<ArgumentNullException>(() => ApplicationDiscovery.Compile(null));
        }

        [Fact]
        public void ReportOwnsAnImmutableList()
        {
            var report = ApplicationDiscovery.Compile(new[] { Item(1, Exe("Unlisted.exe")) });
            Assert.Throws<NotSupportedException>(() => ((IList<ApplicationAliasSuggestion>)report.Suggestions).Clear());
        }
    }
}
