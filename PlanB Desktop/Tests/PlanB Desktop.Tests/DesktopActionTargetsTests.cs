// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Infrastructure.DependencyInjection;
using PlanBDesktop.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class DesktopActionTargetsTests
    {
        private static ApplicationInfo App(string path = @"C:\Synthetic\App.exe", string name = "Application") =>
            new ApplicationInfo(name, path, path, null, null, false);

        [Fact]
        public void MouseCatalogIdentityMapsOnlyToTheCurrentUnambiguousSafeEntry()
        {
            var application = App(); var items = new List<ApplicationInfo> { application };
            using var targets = new DesktopActionTargets(() => items, () => Array.Empty<WindowActionCandidate>(), new Launcher());
            var reference = Assert.Single(targets.CatalogReferences);
            Assert.Equal(reference, targets.ReferenceFor(application)); Assert.Null(targets.ReferenceFor(new object())); Assert.Null(targets.ReferenceFor(App()));
            items.Add(App()); Assert.Null(targets.ReferenceFor(application)); items.RemoveAt(1);
            application.AlwaysAdmin = true; Assert.Null(targets.ReferenceFor(application)); application.AlwaysAdmin = false;
            items.Clear(); Assert.Null(targets.ReferenceFor(application)); items.Add(application);
            targets.Dispose(); Assert.Null(targets.ReferenceFor(application));
        }

        [Fact]
        public void AllowedCatalogReferenceDispatchesOnceThroughProductionActionService()
        {
            var application = App();
            var launcher = new Launcher();
            using var targets = new DesktopActionTargets(() => new[] { application }, () => Array.Empty<WindowActionCandidate>(), launcher);
            using var host = new HostBuilder().ConfigureServices((_, services) =>
            {
                services.AddInfrastructureServices(new ConfigurationBuilder().Build());
                services.AddDesktopActions();
                services.AddSingleton<IConfigurableActionTargets>(targets);
            }).Build();
            host.Services.GetRequiredService<ICommandService>().Start();
            var service = host.Services.GetRequiredService<IConfigurableActionService>();
            var id = Assert.Single(targets.CatalogReferences);
            var request = new ActionRequest("catalog.launch", new ActionContext(ActionScope.Application, id), Array.Empty<ActionArgument>());
            Assert.True(service.Validate(request));
            Assert.Equal(0, launcher.Calls);
            Assert.True(service.Invoke(request));
            Assert.Equal(1, launcher.Calls);
            Assert.Equal(application.Path, launcher.Target.Executable);
            Assert.False(application.AskAlwaysAdmin);
            Assert.False(application.AlwaysAdmin);
            Assert.DoesNotContain(application.Path, ActionValidation.Serialize(request));
            Assert.DoesNotContain(application.Path, launcher.Target.ToString());
        }

        [Fact]
        public void StableReferenceSurvivesRestartRenameAndOrderChanges()
        {
            var first = App(name: "Original");
            var second = App(@"C:\Synthetic\Other.exe", "Same label");
            var list = new List<ApplicationInfo> { first, second };
            using var targets = new DesktopActionTargets(() => list, () => Array.Empty<WindowActionCandidate>(), new Launcher());
            var ids = targets.CatalogReferences.ToArray();
            var original = ids.Single(id =>
            {
                using var one = new DesktopActionTargets(() => new[] { first }, () => Array.Empty<WindowActionCandidate>(), new Launcher());
                return one.CanLaunch(id);
            });
            first.Name = "Changed label";
            list.Reverse();
            Assert.Equal(ids, targets.CatalogReferences);
            using var restarted = new DesktopActionTargets(() => new[] { App(name: "Renamed again") }, () => Array.Empty<WindowActionCandidate>(), new Launcher());
            Assert.Equal(original, Assert.Single(restarted.CatalogReferences));
            Assert.True(restarted.CanLaunch(original));
        }

        [Fact]
        public void ChangedRemovedDuplicateAndElevatedTargetsRevokeOriginalReference()
        {
            var app = App();
            var list = new List<ApplicationInfo> { app };
            var launcher = new Launcher();
            using var targets = new DesktopActionTargets(() => list, () => Array.Empty<WindowActionCandidate>(), launcher);
            var id = Assert.Single(targets.CatalogReferences);
            list.Add(App());
            Assert.Empty(targets.CatalogReferences);
            Assert.False(targets.Launch(id, () => true));
            list.RemoveAt(1);
            Assert.True(targets.CanLaunch(id));
            app.Target = @"C:\Synthetic\Changed.exe";
            Assert.False(targets.CanLaunch(id));
            app.Path = app.Target;
            Assert.False(targets.CanLaunch(id));
            Assert.NotEqual(id, Assert.Single(targets.CatalogReferences));
            app.Path = app.Target = @"C:\Synthetic\App.exe";
            app.AlwaysAdmin = true;
            Assert.False(targets.CanLaunch(id));
            app.AlwaysAdmin = false;
            list.Clear();
            Assert.False(targets.CanLaunch(id));
            Assert.Equal(0, launcher.Calls);
        }

        [Fact]
        public void ExactOrdinalTargetsRejectCaseReplacementAndInvalidUnicode()
        {
            var app = App();
            var list = new List<ApplicationInfo> { app };
            var launcher = new Launcher();
            using var targets = new DesktopActionTargets(() => list, () => Array.Empty<WindowActionCandidate>(), launcher);
            var id = Assert.Single(targets.CatalogReferences);
            app.Path = app.Target = @"C:\Synthetic\app.exe";
            Assert.False(targets.CanLaunch(id));
            Assert.NotEqual(id, Assert.Single(targets.CatalogReferences));
            app.Target = @"C:\Synthetic\App.exe";
            Assert.Empty(targets.CatalogReferences);
            app.Path = app.Target = "C:\\Synthetic\\bad\ud800.exe";
            Assert.Empty(targets.CatalogReferences);
            Assert.False(targets.Launch(id, () => true));
            Assert.Equal(0, launcher.Calls);
        }

        [Fact]
        public void SameCatalogObjectInMultipleGroupsIsOneReference()
        {
            var app = App();
            using var targets = new DesktopActionTargets(() => new[] { app, app, null }, () => Array.Empty<WindowActionCandidate>(), new Launcher());
            Assert.Single(targets.CatalogReferences);
        }

        [Theory]
        [InlineData(@"C:\Synthetic\Shortcut.lnk")]
        [InlineData(@"C:\Synthetic\Script.cmd")]
        [InlineData(@"C:\Synthetic\App.exe --elevate")]
        [InlineData(@"C:\Synthetic\App.exe --other.exe")]
        [InlineData("C:\\Synthetic\\App.exe\u00a0--other.exe")]
        [InlineData(@"C:\Synthetic\App.exe;evil.exe --bad")]
        [InlineData(@"\\network\share\App.exe")]
        [InlineData(@"appx:opaque!App")]
        [InlineData(@"https://example.invalid/app.exe")]
        [InlineData(@"App.exe")]
        [InlineData(@"C:\Private\..\App.exe")]
        public void UnsupportedOrAmbiguousCatalogTargetsNeverProduceReferences(string path)
        {
            using var targets = new DesktopActionTargets(() => new[] { App(path) }, () => Array.Empty<WindowActionCandidate>(), new Launcher());
            Assert.Empty(targets.CatalogReferences);
            Assert.False(targets.CanLaunch(path));
            Assert.False(targets.Launch(path, () => true));
        }

        [Fact]
        public void CatalogLaunchNeverMutatesAdminPreferencesOrFallsBackAfterRefusal()
        {
            var app = App();
            app.AskAlwaysAdmin = true;
            var launcher = new Launcher { Result = false };
            using var targets = new DesktopActionTargets(() => new[] { app }, () => Array.Empty<WindowActionCandidate>(), launcher);
            var id = Assert.Single(targets.CatalogReferences);
            Assert.False(targets.Launch(id, () => true));
            Assert.Equal(1, launcher.Calls);
            Assert.True(app.AskAlwaysAdmin);
            Assert.False(app.AlwaysAdmin);
            Assert.False(targets.Launch(id, () => false));
            Assert.Equal(1, launcher.Calls);
        }

        [Fact]
        public void RevalidationAfterSuccessfulValidationRejectsChangedCatalog()
        {
            var app = App();
            var launcher = new Launcher();
            using var targets = new DesktopActionTargets(() => new[] { app }, () => Array.Empty<WindowActionCandidate>(), launcher);
            var id = Assert.Single(targets.CatalogReferences);
            Assert.True(targets.CanLaunch(id));
            app.Path = app.Target = @"C:\Synthetic\New.exe";
            Assert.False(targets.Launch(id, () => true));
            Assert.Equal(0, launcher.Calls);
        }

        [Fact]
        public void CatalogAndWindowWorkIsBoundedBeforeMaterialization()
        {
            var catalogVisits = 0;
            var windowVisits = 0;
            IEnumerable<ApplicationInfo> Apps()
            {
                while (true) { catalogVisits++; yield return null; }
            }
            IEnumerable<WindowActionCandidate> Windows()
            {
                while (true) { windowVisits++; yield return null; }
            }
            using var targets = new DesktopActionTargets(Apps, Windows, new Launcher());
            Assert.Empty(targets.CatalogReferences);
            Assert.Equal(1025, catalogVisits);
            Assert.Empty(targets.WindowReferences);
            Assert.Equal(257, windowVisits);
        }

        [Fact]
        public void WindowReferencesTrackExactLifetimeAndIdentityRevision()
        {
            var objectOne = new object();
            var activations = 0;
            var current = new List<WindowActionCandidate> { new WindowActionCandidate(objectOne, "hwnd-pid-start-1", () => { activations++; return true; }) };
            using var targets = new DesktopActionTargets(() => Array.Empty<ApplicationInfo>(), () => current, new Launcher());
            var token = Assert.Single(targets.WindowReferences);
            Assert.Equal(token, Assert.Single(targets.WindowReferences));
            Assert.True(targets.CanActivate(token));
            Assert.Equal(0, activations);
            Assert.False(targets.Activate(token, () => false));
            Assert.True(targets.Activate(token, () => true));
            Assert.Equal(1, activations);
            current[0] = current[0] with { Revision = "hwnd-pid-start-2" };
            Assert.False(targets.CanActivate(token));
            Assert.False(targets.Activate(token, () => true));
            var next = Assert.Single(targets.WindowReferences);
            Assert.NotEqual(token, next);
            current.Clear();
            Assert.False(targets.CanActivate(next));
            current.Add(new WindowActionCandidate(new object(), "hwnd-pid-start-2", () => true));
            Assert.False(targets.CanActivate(next));
            Assert.NotEqual(next, Assert.Single(targets.WindowReferences));
        }

        [Fact]
        public void SourceTransitionsRevokeWindowLifetimesAndDetachOnDisposal()
        {
            var source = new ObservableCollection<object>();
            var window = new object();
            source.Add(window);
            using var lifetime = new WindowActionLifetime(source);
            var before = lifetime.Generation;
            Assert.True(lifetime.IsCurrent(before));
            source.Remove(window);
            source.Add(window);
            Assert.False(lifetime.IsCurrent(before));
            var current = lifetime.Generation;
            Assert.True(lifetime.IsCurrent(current));
            lifetime.Dispose();
            lifetime.Dispose();
            Assert.False(lifetime.IsCurrent(current));
            var disposedGeneration = lifetime.Generation;
            source.Clear();
            Assert.Equal(disposedGeneration, lifetime.Generation);
        }

        [Fact]
        public void DuplicateWindowObjectsAndDispatchFailuresFailClosed()
        {
            var identity = new object();
            var current = new List<WindowActionCandidate>
            {
                new WindowActionCandidate(identity, "revision", () => false),
                new WindowActionCandidate(identity, "revision", () => false)
            };
            using var targets = new DesktopActionTargets(() => Array.Empty<ApplicationInfo>(), () => current, new Launcher());
            Assert.Empty(targets.WindowReferences);
            current.RemoveAt(1);
            var token = Assert.Single(targets.WindowReferences);
            Assert.False(targets.Activate(token, () => true));
            current[0] = current[0] with { Activate = () => throw new InvalidOperationException("synthetic") };
            Assert.False(targets.Activate(token, () => true));
            current.Add(current[0] with { Revision = "different-revision" });
            Assert.False(targets.CanActivate(token));
        }

        [Fact]
        public void SourceExceptionsInvalidCandidatesAndDisposalReleaseAllTargets()
        {
            var app = App();
            var failCatalog = false;
            var failWindow = false;
            var identity = new object();
            var launcher = new Launcher();
            using var targets = new DesktopActionTargets(
                () => failCatalog ? throw new InvalidOperationException("private catalog") : new[] { app },
                () => failWindow ? throw new InvalidOperationException("private window") : new[]
                {
                    null, new WindowActionCandidate(null, "x", () => true),
                    new WindowActionCandidate(identity, null, () => true),
                    new WindowActionCandidate(identity, "x", null),
                    new WindowActionCandidate(identity, "x", () => true)
                }, launcher);
            var catalog = Assert.Single(targets.CatalogReferences);
            var window = Assert.Single(targets.WindowReferences);
            failCatalog = failWindow = true;
            Assert.Empty(targets.CatalogReferences);
            Assert.Empty(targets.WindowReferences);
            Assert.False(targets.CanLaunch(catalog));
            Assert.False(targets.CanActivate(window));
            Assert.False(targets.Launch(catalog, () => true));
            Assert.False(targets.Activate(window, () => true));
            failCatalog = failWindow = false;
            targets.Dispose();
            targets.Dispose();
            Assert.Empty(targets.CatalogReferences);
            Assert.Empty(targets.WindowReferences);
            Assert.False(targets.Launch(catalog, () => true));
            Assert.False(targets.Activate(window, () => true));
            Assert.Equal(0, launcher.Calls);
        }

        [Fact]
        public void AdmissionRecheckPreventsReentrantDisposalAtTheFinalBoundary()
        {
            var app = App();
            var launcher = new Launcher();
            using var targets = new DesktopActionTargets(() => new[] { app }, () => Array.Empty<WindowActionCandidate>(), launcher);
            var id = Assert.Single(targets.CatalogReferences);
            Assert.False(targets.Launch(id, () => { targets.Dispose(); return true; }));
            Assert.Equal(0, launcher.Calls);
        }

        [Fact]
        public void LauncherExceptionsDoNotCauseAFallbackOrSecondAttempt()
        {
            var app = App();
            var launcher = new Launcher { Throw = true };
            using var targets = new DesktopActionTargets(() => new[] { app }, () => Array.Empty<WindowActionCandidate>(), launcher);
            Assert.False(targets.Launch(Assert.Single(targets.CatalogReferences), () => true));
            Assert.Equal(1, launcher.Calls);
            Assert.False(targets.Launch(null, () => true));
            Assert.False(targets.Activate(null, () => true));
        }

        [Fact]
        public void MenuInventoryPreservesTheExistingCurrentWindowTokenAndObject()
        {
            object identity = new(); string revision = "first"; int calls = 0;
            using var targets = new DesktopActionTargets(() => [], () => new[] { new WindowActionCandidate(identity, revision, () => { calls++; return true; }) }, new Launcher());
            var captured = Assert.Single(targets.CaptureWindowReferences());
            Assert.Same(identity, captured.Identity); Assert.Equal(0, calls);
            Assert.Contains(captured.Reference, targets.WindowReferences);
            Assert.Equal(nameof(WindowActionReference), captured.ToString());
            Assert.True(targets.Activate(captured.Reference, () => true)); Assert.Equal(1, calls);
            revision = "replaced";
            Assert.NotEqual(captured.Reference, Assert.Single(targets.CaptureWindowReferences()).Reference);
            Assert.False(targets.Activate(captured.Reference, () => true));
            targets.Dispose(); Assert.Empty(targets.CaptureWindowReferences());
        }

        private sealed class Launcher : IConfiguredApplicationLauncher
        {
            internal int Calls;
            internal bool Result = true, Throw;
            internal ConfiguredApplicationTarget Target;
            public bool Launch(ConfiguredApplicationTarget target)
            {
                Calls++;
                Target = target;
                if (Throw) throw new InvalidOperationException("synthetic refusal");
                return Result;
            }
        }
    }
}
