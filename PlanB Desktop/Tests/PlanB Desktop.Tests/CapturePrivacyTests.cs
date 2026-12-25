// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing;
using System.Drawing;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class CapturePrivacyTests
    {
        private static CaptureBackdropState ProtectedState() => new(Surface: 11, Backdrop: 12, SurfaceProcess: 123, BackdropProcess: 123,
            Crop: new Rectangle(0, 0, 64, 700), SurfaceBounds: new Rectangle(0, 0, 64, 700), Bounds: new Rectangle(0, 0, 64, 700), Visible: true, OpaqueOwnedBrush: true,
            NoActivate: true, ToolWindow: true, DirectlyBehind: true, SquareCorners: true, TransitionsDisabled: true,
            ForegroundUnchanged: true, SolidFill: true, CompositionSettled: true);
        [Fact]
        public void InstalledCaptureKeepsDistinctVerifiedAppAndControllerActors()
        {
            int controller=System.Environment.ProcessId,app=controller+1;var state=ProtectedState() with{SurfaceProcess=app,BackdropProcess=controller};
            Assert.True(CapturePrivacyPolicy.ProtectedExternal(state,app,controller));Assert.False(CapturePrivacyPolicy.Protected(state,controller));
            Assert.False(CapturePrivacyPolicy.ProtectedExternal(state,controller,controller));Assert.False(CapturePrivacyPolicy.ProtectedExternal(state,app,controller+2));
            Assert.False(CapturePrivacyPolicy.ProtectedExternal(state with{SurfaceProcess=app+1},app,controller));Assert.False(CapturePrivacyPolicy.ProtectedExternal(state with{BackdropProcess=app},app,controller));
        }
        [Fact]
        public void InstalledCaptureRetainsEveryPixelPrivacyGate()
        {
            int controller=System.Environment.ProcessId,app=controller+1;var state=ProtectedState() with{SurfaceProcess=app,BackdropProcess=controller};
            foreach(string property in new[]{"Visible","OpaqueOwnedBrush","NoActivate","ToolWindow","DirectlyBehind","SquareCorners","TransitionsDisabled","ForegroundUnchanged","SolidFill","CompositionSettled"})
            {var broken=state with{};typeof(CaptureBackdropState).GetProperty(property).SetValue(broken,false);Assert.False(CapturePrivacyPolicy.ProtectedExternal(broken,app,controller));}
            Assert.False(CapturePrivacyPolicy.ProtectedExternal(state with{Bounds=new Rectangle(0,0,63,700)},app,controller));
            Assert.False(CapturePrivacyPolicy.ProtectedExternal(state with{SurfaceBounds=new Rectangle(0,0,63,700)},app,controller));
        }
        [Fact]
        public void AHitTestedWindowAloneCannotAuthorizeAPixelCapture()
        {
            Assert.False(CapturePrivacyPolicy.Protected(null, 123));
            Assert.False(CapturePrivacyPolicy.Protected(ProtectedState(), 0));
            Assert.True(CapturePrivacyPolicy.Protected(ProtectedState(), 123));
        }
        [Theory]
        [InlineData("Visible")] [InlineData("OpaqueOwnedBrush")] [InlineData("NoActivate")] [InlineData("ToolWindow")]
        [InlineData("DirectlyBehind")] [InlineData("SquareCorners")] [InlineData("TransitionsDisabled")]
        [InlineData("ForegroundUnchanged")] [InlineData("SolidFill")] [InlineData("CompositionSettled")]
        public void EveryPixelPrivacyAndNonactivationGateIsRequired(string property)
        {
            var state = ProtectedState();
            typeof(CaptureBackdropState).GetProperty(property).SetValue(state, false);
            Assert.False(CapturePrivacyPolicy.Protected(state, 123));
        }
        [Theory]
        [InlineData("missing-surface")] [InlineData("missing-backdrop")] [InlineData("same-window")]
        [InlineData("foreign-surface")] [InlineData("foreign-backdrop")]
        [InlineData("outside-source")] [InlineData("empty-crop")] [InlineData("incomplete-width")] [InlineData("shifted-coverage")]
        public void ForeignMissingOrIncompleteBackgroundsFailClosed(string fault)
        {
            var state = ProtectedState();
            state = fault switch
            {
                "missing-surface" => state with { Surface = 0 }, "missing-backdrop" => state with { Backdrop = 0 },
                "same-window" => state with { Backdrop = state.Surface }, "foreign-surface" => state with { SurfaceProcess = 124 },
                "foreign-backdrop" => state with { BackdropProcess = 124 }, "empty-crop" => state with { Crop = new Rectangle(0, 0, 0, 700) },
                "outside-source" => state with { SurfaceBounds = new Rectangle(0, 0, 63, 700) },
                "incomplete-width" => state with { Bounds = new Rectangle(0, 0, 63, 700) },
                _ => state with { Bounds = new Rectangle(1, 0, 64, 700) }
            };
            Assert.False(CapturePrivacyPolicy.Protected(state, 123));
        }
        [Fact]
        public void BackgroundDiagnosticsExposeBooleansAndGeometryWithoutNativeIdentifiers()
        {
            var json = System.Text.Json.JsonSerializer.Serialize(SyntheticCaptureBackdrop.PublicObservation(ProtectedState()));
            Assert.Contains("SurfaceOwned", json); Assert.Contains("SolidFill", json);
            Assert.DoesNotContain("SurfaceProcess", json); Assert.DoesNotContain("BackdropProcess", json);
            Assert.DoesNotContain("\"Surface\"", json); Assert.DoesNotContain("\"Backdrop\"", json);
        }
        [Fact]
        public void CaptureFailureMetricsKeepGuardFieldsAndDiscardIdentifiersAndUnknownPayloads()
        {
            var input = new System.Collections.Generic.Dictionary<string, object>
            {
                ["ownerHandle"] = 999, ["surfaceHandle"] = 777, ["nativeOwner"] = 555,
                ["firstMissedPoints"] = new[] { new { hitRoot = 42, hitProcess = 123 } }, ["privateTitle"] = "private-canary",
                ["dpi"] = 96, ["cropBounds"] = new[] { 0, 0, 64, 700 }, ["backgroundStep"] = "capture-background-unverified",
                ["backgroundState"] = ProtectedState()
            };
            var safe = CapturePrivacyPolicy.SanitizeMetrics(input);
            Assert.Equal(96, safe["dpi"]); Assert.IsType<PublicCaptureBackdropState>(safe["backgroundState"]);
            var json = System.Text.Json.JsonSerializer.Serialize(safe);
            Assert.DoesNotContain("ownerHandle", json); Assert.DoesNotContain("surfaceHandle", json); Assert.DoesNotContain("nativeOwner", json);
            Assert.DoesNotContain("hitRoot", json); Assert.DoesNotContain("hitProcess", json); Assert.DoesNotContain("private-canary", json);
            input["backgroundState"] = new { privateTitle = "private-canary" };
            Assert.False(CapturePrivacyPolicy.SanitizeMetrics(input).ContainsKey("backgroundState"));
        }
        [Fact]
        public void RegisteredClassOwnsBrushDeletionAndCleanupIsIdempotent()
        {
            bool registered = true, brushAlive = true; var brush = new System.IntPtr(99); int unregisters = 0;
            bool Unregister() { unregisters++; brushAlive = false; return true; }
            bool Delete(System.IntPtr _) => throw new System.Exception("Double delete of class-owned brush");
            SyntheticCaptureBackdrop.ReleaseClassBrush(ref registered, ref brush, Unregister, Delete);
            Assert.False(registered); Assert.False(brushAlive); Assert.Equal(System.IntPtr.Zero, brush); Assert.Equal(1, unregisters);
            SyntheticCaptureBackdrop.ReleaseClassBrush(ref registered, ref brush, Unregister, Delete);
            Assert.Equal(1, unregisters);
        }
        [Fact]
        public void FailedRegistrationDeletesTheCallerBrushExactlyOnce()
        {
            bool registered = false; var brush = new System.IntPtr(99); int deletes = 0;
            bool Unregister() => throw new System.Exception("No class owns this brush");
            bool Delete(System.IntPtr handle) { Assert.Equal(new System.IntPtr(99), handle); deletes++; return true; }
            SyntheticCaptureBackdrop.ReleaseClassBrush(ref registered, ref brush, Unregister, Delete);
            SyntheticCaptureBackdrop.ReleaseClassBrush(ref registered, ref brush, Unregister, Delete);
            Assert.Equal(1, deletes); Assert.Equal(System.IntPtr.Zero, brush);
        }
        [Fact]
        public void FailedUnregisterRetainsOwnershipWithoutDeletingAndCanBeRetried()
        {
            bool registered = true; var brush = new System.IntPtr(99);
            bool Delete(System.IntPtr _) => throw new System.Exception("Class still owns the brush");
            Assert.Throws<System.InvalidOperationException>(() => SyntheticCaptureBackdrop.ReleaseClassBrush(ref registered, ref brush, () => false, Delete));
            Assert.True(registered); Assert.Equal(new System.IntPtr(99), brush);
            SyntheticCaptureBackdrop.ReleaseClassBrush(ref registered, ref brush, () => true, Delete);
            Assert.False(registered); Assert.Equal(System.IntPtr.Zero, brush);
        }
        [Fact]
        public void FailedManualDeletePreservesTheCallerHandleForRetry()
        {
            bool registered = false; var brush = new System.IntPtr(99);
            bool Unregister() => throw new System.Exception("No registered class");
            Assert.Throws<System.InvalidOperationException>(() => SyntheticCaptureBackdrop.ReleaseClassBrush(ref registered, ref brush, Unregister, _ => false));
            Assert.Equal(new System.IntPtr(99), brush);
            SyntheticCaptureBackdrop.ReleaseClassBrush(ref registered, ref brush, Unregister, _ => true);
            Assert.Equal(System.IntPtr.Zero, brush);
        }
        [Fact]
        public void ExactCoverageDoesNotAssumeAZeroMonitorOrigin()
        {
            var rectangle = new Rectangle(-1920, -1080, 96, 1000);
            Assert.True(CapturePrivacyPolicy.Protected(ProtectedState() with { Crop = rectangle, SurfaceBounds = rectangle, Bounds = rectangle }, 123));
        }
    }
}
