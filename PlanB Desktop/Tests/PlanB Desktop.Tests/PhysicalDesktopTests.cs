// SPDX-License-Identifier: GPL-3.0-or-later
using PlanBDesktop.Testing.Physical;
using System;
using System.IO;
using PlanBDesktop.Testing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;
using Microsoft.Win32;

namespace PlanBDesktop.Tests
{
    public class PhysicalDesktopTests
    {
        private static PhysicalReview Review()
        {
            string root = Path.Combine(Path.GetTempPath(), "physical-policy-" + Guid.NewGuid().ToString("N"));
            string id = Guid.NewGuid().ToString("N");
            return new PhysicalReview { Schema=1, RunId=id, ExpiresUtc=DateTimeOffset.UtcNow.AddHours(1), MachineName="synthetic-machine", UserSid="synthetic-principal",
                SessionId=7, Workspace=root, Head=new string('a',40), Tree=new string('b',40), BaseCommit=new string('c',40),
                Host="host/PlanBDesktop.ComponentHost.dll", Binaries="bin", DotnetPath=Path.Combine(root,"dotnet.exe"), DotnetSha256=new string('d',64), SdkVersion="10.0.405",
                OutputDirectory=Path.Combine(root,"artifacts","physical-desktop",id), ProfileLocalDirectory=Path.Combine(root,"local","PlanB.Windows"), ProfileRoamingDirectory=Path.Combine(root,"roaming","PlanB.Windows"),
                Scenario="HorizontalBars", Scale="Low", TimeoutSeconds=300, Baseline=new DisplayState {Width=1366,Height=768,Dpi=96,TextPercent=100,Frequency=60,BitsPerPixel=32},
                Files=new[]{new ReviewedFile {Path="host/PlanBDesktop.ComponentHost.dll",Sha256=new string('e',64)}} };
        }
        private static ConsoleState Context(PhysicalReview review) => new ConsoleState
        {
            MachineName=review.MachineName, UserSid=review.UserSid, ProfileLocalDirectory=review.ProfileLocalDirectory, ProfileRoamingDirectory=review.ProfileRoamingDirectory,
            Windows11=true,X64=true,StandardToken=true,Interactive=true,SessionId=7,ConsoleSessionId=7,Active=true,DefaultInputDesktop=true,Monitors=1,
            Explorer=true,TaskbarVisible=true,TaskbarUnoccluded=true,DesktopUnoccluded=true,ProfileAbsent=true,Display=PhysicalDesktopPolicy.Target("Low")
        };
        private static PhysicalReview InstalledReview()
        {
            var r=Review();r.Scenario="InstalledRecovery";r.SyntheticProfileManifest="seed.json";r.AllowPerUserInstallation=true;
            r.Installer="packages/setup.exe";r.PackageManifest="packages/package.json";r.ReleaseManifest="packages/release-manifest.json";r.Sbom="packages/sbom.cdx.json";r.PackageChecksums="packages/SHA256SUMS";
            r.InstallerSha256=r.PackageManifestSha256=r.ReleaseManifestSha256=r.SbomSha256=r.PackageChecksumsSha256=new string('a',64);return r;
        }
        private static InstalledInitialState InstalledFresh()=>new(){InstallAbsent=true,RegistryAbsent=true,UninstallRegistryAbsent=true,ShortcutAbsent=true,ProfilesAbsent=true,NoAppOrMutex=true,PackageVerified=true};
        private static InstalledCleanupState InstalledOwned()=>new(){OwnedReceipt=true,PayloadMatches=true,RegistryOwned=true,ShortcutOwned=true,WritersStopped=true,RegistrationsUnchanged=true,KnownContents=true,UninstallComplete=true,RetentionVerified=true};
        private static ConsoleState InstalledTooltipState(PhysicalReview review)
        {
            var state=Context(review);state.ProfileAbsent=false;state.OwnedSyntheticProfile=true;state.PointerObservationAvailable=true;
            state.UnrelatedWindows=true;state.UnrelatedWindowCount=1;state.BlockerCategories["visible-user-window"]=1;state.BlockerDetails.Add(new{synthetic=true});return state;
        }
        private static bool InstalledTooltipAllowed(PhysicalReview review,ConsoleState state,bool stopped=true,bool owned=true,bool explorer=true,bool foreground=true,
            string name="Xaml_WindowedPopupClass",bool visible=true,bool minimized=false,bool task=false,bool tool=false,int cloak=0)=>
            PhysicalDesktopPolicy.CanRecoverInstalledTaskbarTooltip(review,state,stopped,owned,explorer,foreground,name,visible,minimized,task,tool,cloak,
                new[]{502,675,556,716},new[]{0,720,1366,768});
        [Fact]
        public void InstalledTooltipRequiresBothFlagsAndCompleteOwnedStoppedProof()
        {
            var review=InstalledReview();review.AllowTaskbarTooltipHoverRecovery=true;var state=InstalledTooltipState(review);
            Assert.True(InstalledTooltipAllowed(review,state));
            Assert.False(InstalledTooltipAllowed(review,state,stopped:false));Assert.False(InstalledTooltipAllowed(review,state,owned:false));
            review.AllowPerUserInstallation=false;Assert.False(InstalledTooltipAllowed(review,state));review.AllowPerUserInstallation=true;
            review.AllowTaskbarTooltipHoverRecovery=false;Assert.False(InstalledTooltipAllowed(review,state));review.AllowTaskbarTooltipHoverRecovery=true;
            Assert.False(PhysicalDesktopPolicy.CanRecoverTaskbarTooltip(review,state,true,true,"Xaml_WindowedPopupClass",true,false,false,false,0,new[]{502,675,556,716},new[]{0,720,1366,768}));
            state.ProfileAbsent=true;state.OwnedSyntheticProfile=false;Assert.False(InstalledTooltipAllowed(review,state));
            Assert.True(PhysicalDesktopPolicy.CanRecoverTaskbarTooltip(review,state,true,true,"Xaml_WindowedPopupClass",true,false,false,false,0,new[]{502,675,556,716},new[]{0,720,1366,768}));
            Assert.False(InstalledTooltipProtocol.StoppedPhase(InstalledTooltipPhase.None));Assert.False(InstalledTooltipProtocol.StoppedPhase((InstalledTooltipPhase)99));
            Assert.True(InstalledTooltipProtocol.StoppedPhase(InstalledTooltipPhase.Exit));Assert.True(InstalledTooltipProtocol.StoppedPhase(InstalledTooltipPhase.Prelaunch));
        }
        [Fact]
        public void InstalledTooltipRejectsForeignOrAdditionalWindowsAndIdentityChanges()
        {
            var review=InstalledReview();review.AllowTaskbarTooltipHoverRecovery=true;var state=InstalledTooltipState(review);
            foreach(string field in new[]{"Explorer","TaskbarVisible","TaskbarUnoccluded","DesktopUnoccluded","OwnedSyntheticProfile","PointerObservationAvailable","UnrelatedWindows"})
            {typeof(ConsoleState).GetProperty(field).SetValue(state,false);Assert.False(InstalledTooltipAllowed(review,state));typeof(ConsoleState).GetProperty(field).SetValue(state,true);}
            Assert.False(InstalledTooltipAllowed(review,state,explorer:false));Assert.False(InstalledTooltipAllowed(review,state,foreground:false));
            Assert.False(InstalledTooltipAllowed(review,state,name:"other"));Assert.False(InstalledTooltipAllowed(review,state,visible:false));
            Assert.False(InstalledTooltipAllowed(review,state,minimized:true));Assert.False(InstalledTooltipAllowed(review,state,task:true));
            Assert.False(InstalledTooltipAllowed(review,state,tool:true));Assert.False(InstalledTooltipAllowed(review,state,cloak:1));
            foreach(string field in new[]{"Windows11","X64","StandardToken","Interactive","Active","DefaultInputDesktop"})
            {typeof(ConsoleState).GetProperty(field).SetValue(state,false);Assert.False(InstalledTooltipAllowed(review,state));typeof(ConsoleState).GetProperty(field).SetValue(state,true);}
            state.SessionId++;Assert.False(InstalledTooltipAllowed(review,state));state.SessionId--;
            state.Display.Dpi=144;Assert.False(InstalledTooltipAllowed(review,state));state.Display.Dpi=96;
            review.Scenario="DesktopTransitions";Assert.False(InstalledTooltipAllowed(review,state));review.Scenario="InstalledRecovery";
            Assert.False(PhysicalDesktopPolicy.CanRecoverInstalledTaskbarTooltip(review,state,true,true,true,true,"Xaml_WindowedPopupClass",true,false,false,false,0,
                new[]{502,675,900,716},new[]{0,720,1366,768}));
            state.OtherApplication=true;Assert.False(InstalledTooltipAllowed(review,state));state.OtherApplication=false;
            state.UnrelatedWindowCount=2;Assert.False(InstalledTooltipAllowed(review,state));state.VerifiedClosedSettingsPair=true;state.BlockerCategories["cloaked-unverified-frame"]=1;
            Assert.True(InstalledTooltipAllowed(review,state));state.OmittedBlockerDetails=1;Assert.False(InstalledTooltipAllowed(review,state));state.OmittedBlockerDetails=0;
            state.BlockerCategories["visible-task-window"]=1;Assert.False(InstalledTooltipAllowed(review,state));
        }
        [Fact]
        public void InstalledTooltipNeedsEveryEmptyBackgroundProof()
        {
            var good=new InstalledTooltipBackground(true,true,true,true,true,true,true);Assert.True(good.Verified);
            foreach(var bad in new[]{good with{SameProcess=false},good with{SameNativeWindow=false},good with{ExactClass=false},good with{Pane=false},
                good with{NotFocusable=false},good with{NoPatterns=false},good with{ContainsPoint=false}})Assert.False(bad.Verified);
        }
        [Fact]
        public void InstalledTooltipAlwaysRestoresCursorAndRetainsGestureFailure()
        {
            bool restored=false;var primary=new PhysicalGuardException("synthetic-hover");
            var actual=Assert.Throws<PhysicalGuardException>(()=>InstalledTooltipProtocol.RestoreAfter<int>(()=>Task.FromException<int>(primary),()=>restored=true).GetAwaiter().GetResult());
            Assert.True(restored);Assert.True(ReferenceEquals(primary,actual));restored=false;
            Assert.Equal(7,InstalledTooltipProtocol.RestoreAfter(()=>Task.FromResult(7),()=>restored=true).GetAwaiter().GetResult());Assert.True(restored);
            var aggregate=Assert.Throws<AggregateException>(()=>InstalledTooltipProtocol.RestoreAfter<int>(()=>Task.FromException<int>(primary),()=>throw new PhysicalGuardException("synthetic-restore")).GetAwaiter().GetResult());
            Assert.Equal(2,aggregate.InnerExceptions.Count);Assert.True(ReferenceEquals(primary,aggregate.InnerExceptions[0]));
        }

        [Fact]
        public void InstalledTooltipDepartureReturnsBeforeFreshDesktopAdmission()
        {
            var order=new System.Collections.Generic.List<string>();bool popupVisible=true,returned=false;
            var good=new InstalledTooltipBackground(true,true,true,true,true,true,true);
            var proof=InstalledTooltipProtocol.HoldAndReturn(()=>{order.Add("hold");popupVisible=false;return Task.CompletedTask;},()=>
            {
                order.Add("observe-target");Assert.False(popupVisible);return good;
            },value=>{order.Add("validate-target");Assert.True(value.Verified);},()=>{order.Add("return");returned=true;}).GetAwaiter().GetResult();
            order.Add("fresh-desktop");Assert.True(returned);Assert.True(proof.Verified);
            Assert.Equal("hold,observe-target,validate-target,return,fresh-desktop",string.Join(",",order));
            var state=InstalledTooltipState(InstalledReview());
            // A surviving transient after return stays blocked. Only a fresh
            // fully clean desktop may start a new four-second admission streak.
            var quiet=new InstalledDesktopQuiet(30000);
            Assert.False(InstalledDesktopQuiet.IsClean(state,false));Assert.False(quiet.Sample(0,false,false));
            state.UnrelatedWindows=false;state.UnrelatedWindowCount=0;state.BlockerCategories.Clear();state.BlockerDetails.Clear();
            Assert.True(InstalledDesktopQuiet.IsClean(state,false));Assert.False(quiet.Sample(1,true,true));
            Assert.False(quiet.Sample(4000,true,true));Assert.True(quiet.Sample(4001,true,true));
        }
        [Fact]
        public void InstalledTooltipHeldFailuresAlwaysReturnBeforeAnyFreshRead()
        {
            foreach(string failure in new[]{"hold","observe","validate"})
            {
                var order=new System.Collections.Generic.List<string>();var primary=new PhysicalGuardException("synthetic-"+failure);
                void Step(string name){order.Add(name);if(name==failure)throw primary;}
                var error=Assert.Throws<PhysicalGuardException>(()=>InstalledTooltipProtocol.HoldAndReturn(()=>{Step("hold");return Task.CompletedTask;},
                    ()=>{Step("observe");return false;},_=>Step("validate"),()=>order.Add("return")).GetAwaiter().GetResult());
                Assert.True(ReferenceEquals(primary,error));Assert.Equal("return",order.Last());
                Assert.Equal(failure=="hold"?"hold,return":failure=="observe"?"hold,observe,return":"hold,observe,validate,return",string.Join(",",order));
            }
        }

        [Fact]
        public void InstalledQuietRequiresFourSecondsAndVisibleOwnedStartupWindow()
        {
            var quiet=new InstalledDesktopQuiet(30000);
            Assert.False(quiet.Sample(0,true,true));Assert.False(quiet.Sample(3999,true,true));Assert.True(quiet.Sample(4000,true,true));
            quiet=new InstalledDesktopQuiet(45000);
            Assert.False(quiet.Sample(0,true,false));Assert.False(quiet.Sample(5000,true,false));Assert.False(quiet.Sample(6000,true,true));
            Assert.False(quiet.Sample(9999,true,true));Assert.True(quiet.Sample(10000,true,true));
        }
        [Fact]
        public void InstalledQuietResetsOnEveryTransientAndRemainsBounded()
        {
            var quiet=new InstalledDesktopQuiet(30000);
            Assert.False(quiet.Sample(0,true,true));Assert.False(quiet.Sample(3900,false,true));Assert.False(quiet.Sample(4000,true,true));
            Assert.False(quiet.Sample(7999,true,true));Assert.True(quiet.Sample(8000,true,true));
            Assert.Equal("installed-quiet-timeout",Assert.Throws<PhysicalGuardException>(()=>new InstalledDesktopQuiet(30000).Sample(30000,false,false)).Message);
            quiet=new InstalledDesktopQuiet(30000);quiet.Sample(100,true,true);
            Assert.Equal("installed-quiet-clock",Assert.Throws<PhysicalGuardException>(()=>quiet.Sample(99,true,true)).Message);
        }
        [Fact]
        public void InstalledQuietRequiresCompleteCleanDesktopWithOwnedProfilePresent()
        {
            var state=Context(InstalledReview());state.ProfileAbsent=false;state.OwnedSyntheticProfile=false;
            Assert.True(InstalledDesktopQuiet.IsClean(state,false));Assert.True(InstalledDesktopQuiet.IsClean(state,true));
            foreach(string field in new[]{"Explorer","TaskbarVisible","TaskbarUnoccluded"})
            {typeof(ConsoleState).GetProperty(field).SetValue(state,false);Assert.False(InstalledDesktopQuiet.IsClean(state,false));typeof(ConsoleState).GetProperty(field).SetValue(state,true);}
            state.DesktopUnoccluded=false;state.DesktopClearExceptOwnedEdgeBars=true;
            Assert.False(InstalledDesktopQuiet.IsClean(state,false));Assert.True(InstalledDesktopQuiet.IsClean(state,true));
            state.UnrelatedWindowCount=1;Assert.False(InstalledDesktopQuiet.IsClean(state,true));state.UnrelatedWindowCount=0;
            state.BlockerCategories["visible-user-window"]=1;Assert.False(InstalledDesktopQuiet.IsClean(state,true));state.BlockerCategories.Clear();
            state.OmittedBlockerDetails=1;Assert.False(InstalledDesktopQuiet.IsClean(state,true));
        }
        [Fact]
        public void InstalledQuietOnlyObservesExactExplorerBlockerWithoutAdmittingIt()
        {
            var state=Context(InstalledReview());state.ProfileAbsent=false;state.UnrelatedWindows=true;state.UnrelatedWindowCount=1;
            state.PointerObservationAvailable=true;state.BlockerCategories["visible-user-window"]=1;state.BlockerDetails.Add(new{synthetic=true});
            Assert.True(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,true));Assert.False(InstalledDesktopQuiet.IsClean(state,false));
            foreach(string field in new[]{"Explorer","TaskbarVisible","TaskbarUnoccluded","PointerObservationAvailable","UnrelatedWindows"})
            {typeof(ConsoleState).GetProperty(field).SetValue(state,false);Assert.False(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,true));typeof(ConsoleState).GetProperty(field).SetValue(state,true);}
            Assert.False(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,false));state.PointerOverTaskbar=true;
            Assert.False(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,true));state.PointerOverTaskbar=false;
            state.VerifiedClosedSettingsPair=true;state.UnrelatedWindowCount=2;state.BlockerCategories["cloaked-unverified-frame"]=1;
            Assert.True(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,true));state.VerifiedClosedSettingsPair=false;
            Assert.False(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,true));state.VerifiedClosedSettingsPair=true;
            state.OtherApplication=true;Assert.False(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,true));state.OtherApplication=false;
            state.OmittedBlockerDetails=1;Assert.False(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,true));state.OmittedBlockerDetails=0;
            state.BlockerCategories["visible-task-window"]=1;Assert.False(InstalledDesktopQuiet.CanObserveExplorerTransient(state,false,true));
        }

        private sealed class CaptureScopeFixture:IDisposable
        {
            private readonly Action dispose;
            internal CaptureScopeFixture(Action dispose)=>this.dispose=dispose;
            public void Dispose()=>dispose();
        }
        [Fact]
        public void InstalledCaptureChecksLiveOutsideOwnedBackdropLifetime()
        {
            bool backdrop=false;int liveChecks=0,identityChecks=0;var stages=new System.Collections.Generic.List<string>();
            int result=InstalledCaptureScope.Run(()=>
            {
                if(backdrop)throw new PhysicalGuardException("synthetic-live-during-owned-backdrop");
                liveChecks++;
            },()=>{backdrop=true;return new CaptureScopeFixture(()=>backdrop=false);},_=>{Assert.True(backdrop);identityChecks+=2;return 7;},stages.Add,(_,_)=>{});
            Assert.Equal(7,result);Assert.Equal(2,liveChecks);Assert.Equal(2,identityChecks);Assert.False(backdrop);
            Assert.True(stages.SequenceEqual(new[]{"before-backdrop","create-backdrop","protected-capture","dispose-backdrop","after-backdrop"}));
        }
        [Fact]
        public void InstalledCaptureFailureStillDisposesAndChecksLiveAfterwards()
        {
            bool backdrop=false;int live=0;var expected=new PhysicalGuardException("synthetic-pixel-guard");
            var actual=Assert.Throws<PhysicalGuardException>(()=>InstalledCaptureScope.Run<CaptureScopeFixture,int>(()=>{Assert.False(backdrop);live++;},
                ()=>{backdrop=true;return new CaptureScopeFixture(()=>backdrop=false);},_=>throw expected,_=>{},(_,_)=>{}));
            Assert.True(ReferenceEquals(expected,actual));Assert.False(backdrop);Assert.Equal(2,live);
            int creates=0;
            Assert.Throws<PhysicalGuardException>(()=>InstalledCaptureScope.Run<CaptureScopeFixture,int>(()=>throw new PhysicalGuardException("synthetic-admission"),
                ()=>{creates++;return new CaptureScopeFixture(()=>{});},_=>0,_=>{},(_,_)=>{}));
            Assert.Equal(0,creates);
            live=0;var creation=new PhysicalGuardException("synthetic-create");var failures=new System.Collections.Generic.List<string>();
            actual=Assert.Throws<PhysicalGuardException>(()=>InstalledCaptureScope.Run<CaptureScopeFixture,int>(()=>live++,()=>throw creation,_=>0,_=>{},(id,_)=>failures.Add(id)));
            Assert.True(ReferenceEquals(creation,actual));Assert.Equal(2,live);Assert.True(failures.SequenceEqual(new[]{"create-backdrop"}));
        }
        [Fact]
        public void InstalledCaptureReportsEveryCleanupFailureWithoutLosingPrimary()
        {
            int live=0;var errors=new System.Collections.Generic.List<string>();var primary=new PhysicalGuardException("synthetic-primary");
            var aggregate=Assert.Throws<AggregateException>(()=>InstalledCaptureScope.Run<CaptureScopeFixture,int>(()=>{if(++live==2)throw new PhysicalGuardException("synthetic-post-live");},
                ()=>new CaptureScopeFixture(()=>throw new PhysicalGuardException("synthetic-dispose")),_=>throw primary,_=>{},(id,_)=>errors.Add(id)));
            Assert.Equal(3,aggregate.InnerExceptions.Count);Assert.True(ReferenceEquals(primary,aggregate.InnerExceptions[0]));Assert.Equal(2,live);
            Assert.True(errors.SequenceEqual(new[]{"protected-capture","dispose-backdrop","after-backdrop"}));
            bool backdrop=false;live=0;
            aggregate=Assert.Throws<AggregateException>(()=>InstalledCaptureScope.Run<CaptureScopeFixture,int>(()=>{Assert.False(backdrop);live++;},
                ()=>{backdrop=true;return new CaptureScopeFixture(()=>backdrop=false);},_=>throw primary,_=>{},(_,_)=>throw new InvalidOperationException("synthetic-observer")));
            Assert.False(backdrop);Assert.Equal(2,live);Assert.Equal(2,aggregate.InnerExceptions.Count);
            live=0;
            Assert.Throws<PhysicalGuardException>(()=>InstalledCaptureScope.Run(()=>{Assert.False(backdrop);live++;},()=>{backdrop=true;return new CaptureScopeFixture(()=>backdrop=false);},_=>7,
                id=>{if(id=="dispose-backdrop")throw new PhysicalGuardException("synthetic-stage");},(_,_)=>{}));
            Assert.False(backdrop);Assert.Equal(2,live);
        }
        [Fact]
        public void InstalledUiaSerializesMissingHiddenBoundsWithoutNonfiniteNumbers()
        {
            Assert.True(InstalledCaptureScope.SafeBounds(true,double.PositiveInfinity,double.PositiveInfinity,double.NegativeInfinity,double.NegativeInfinity)==null);
            foreach(double bad in new[]{double.NaN,double.NegativeInfinity,double.PositiveInfinity})
                Assert.True(InstalledCaptureScope.SafeBounds(false,0,0,bad,10)==null);
            Assert.True(InstalledCaptureScope.SafeBounds(false,0,0,0,0)==null);
            Assert.Equal("{\"bounds\":null}",JsonSerializer.Serialize(new{bounds=InstalledCaptureScope.SafeBounds(true,0,0,0,0)}));
            Assert.Equal("[0,1,2,3]",JsonSerializer.Serialize(InstalledCaptureScope.SafeBounds(false,0,1,2,3)));
        }

        [Fact]
        public void InstalledSyntheticAliasSearchFindsAppendedAndEditedVirtualizedRows()
        {
            foreach(string label in new[]{PhysicalInstalledPolicy.InitialAlias,PhysicalInstalledPolicy.EditedAlias})
            {
                object synthetic=new();bool realized=false;int queries=0;var moves=new System.Collections.Generic.List<InstalledAliasScroll>();
                object found=InstalledUiaSelection.FindSyntheticAlias(label,()=>{queries++;return realized?synthetic:null;},step=>{moves.Add(step);realized=step==InstalledAliasScroll.Bottom;return Task.FromResult(true);}).GetAwaiter().GetResult();
                Assert.True(ReferenceEquals(synthetic,found));Assert.Equal(2,queries);Assert.True(moves.SequenceEqual(new[]{InstalledAliasScroll.Bottom}));
            }
        }
        [Fact]
        public void InstalledSyntheticAliasSearchRejectsUnknownNamesAndBoundsMissingRows()
        {
            int queries=0,moves=0;
            foreach(string label in new[]{null,"unrelated application","Seed Studio (1)"})
                Assert.Equal("installed-synthetic-alias-search-identity",Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.FindSyntheticAlias<object>(label,()=>{queries++;return null;},_=>{moves++;return Task.FromResult(true);}).GetAwaiter().GetResult()).Message);
            Assert.Equal(0,queries);Assert.Equal(0,moves);
            Assert.Equal("installed-synthetic-alias-row-not-found",Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.FindSyntheticAlias<object>(PhysicalInstalledPolicy.InitialAlias,()=>{queries++;return null;},_=>{moves++;return Task.FromResult(true);}).GetAwaiter().GetResult()).Message);
            Assert.Equal(67,queries);Assert.Equal(66,moves);
        }
        [Fact]
        public void InstalledSyntheticAliasSearchPreservesFailuresAndStopsAtScrollEnd()
        {
            int queries=0,moves=0;
            Assert.Equal("synthetic-live-guard",Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.FindSyntheticAlias<object>(PhysicalInstalledPolicy.InitialAlias,()=>throw new PhysicalGuardException("synthetic-live-guard"),_=>{moves++;return Task.FromResult(true);}).GetAwaiter().GetResult()).Message);
            Assert.Equal(0,moves);
            Assert.Equal("installed-synthetic-alias-row-not-found",Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.FindSyntheticAlias<object>(PhysicalInstalledPolicy.EditedAlias,()=>{queries++;return null;},_=>{moves++;return Task.FromResult(false);}).GetAwaiter().GetResult()).Message);
            Assert.Equal(1,queries);Assert.Equal(3,moves);
        }

        [Fact]
        public void InstalledFocusUsesOwnedLogicalWindowWithoutCaptureContainment()
        {
            var merged=new InstalledUiaOwnerProof(true,true,true,true,true,true,false);
            Assert.True(InstalledUiaSelection.CanFocusOwner(merged));Assert.False(InstalledUiaSelection.CanCaptureSurface(merged));
            Assert.True(InstalledUiaSelection.CanFocusOwner(merged with{BoundsValid=false}));
            Assert.False(InstalledUiaSelection.CanCaptureSurface(merged with{BoundsValid=false,InsideWindow=true}));
            Assert.True(InstalledUiaSelection.CanCaptureSurface(merged with{InsideWindow=true}));
        }
        [Fact]
        public void InstalledLogicalFocusAndPhysicalCaptureRetainEveryOwnerGuard()
        {
            var proof=new InstalledUiaOwnerProof(true,true,true,true,true,true,true);
            foreach(var missing in new[]{proof with{PinnedProcessLive=false},proof with{SameSession=false},proof with{LogicalChainOwned=false},proof with{NativeOwned=false},proof with{NativeVisible=false}})
            {Assert.False(InstalledUiaSelection.CanFocusOwner(missing));Assert.False(InstalledUiaSelection.CanCaptureSurface(missing));}
            Assert.False(InstalledUiaSelection.CanFocusOwner(null));Assert.False(InstalledUiaSelection.CanCaptureSurface(null));
        }

        [Fact]
        public void InstalledUiaDeduplicatesRuntimeIdentityAndPrefersVisible()
        {
            var hidden=new InstalledUiaCandidate(new[]{1,2},false);var visible=new InstalledUiaCandidate(new[]{1,2},true);
            Assert.Equal(0,InstalledUiaSelection.Pick(new[]{visible,visible}));
            Assert.Equal(1,InstalledUiaSelection.Pick(new[]{hidden,visible}));
            Assert.Equal(1,InstalledUiaSelection.Pick(new[]{new InstalledUiaCandidate(new[]{7,8},false),visible}));
            Assert.Equal(-1,InstalledUiaSelection.Pick(new[]{hidden}));Assert.Equal(0,InstalledUiaSelection.Pick(new[]{hidden},true));
            Assert.Equal(-1,InstalledUiaSelection.Pick(Array.Empty<InstalledUiaCandidate>()));
        }
        [Fact]
        public void InstalledUiaRejectsDistinctVisibleOrMissingRuntimeIdentities()
        {
            Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.Pick(new[]{new InstalledUiaCandidate(new[]{1},true),new InstalledUiaCandidate(new[]{2},true)}));
            Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.Pick(new[]{new InstalledUiaCandidate(Array.Empty<int>(),true)}));
            Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.Pick(new[]{new InstalledUiaCandidate(null,true)}));
            Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.Pick(Enumerable.Repeat(new InstalledUiaCandidate(new[]{1},true),65).ToArray()));
        }
        [Fact]
        public void InstalledUiaOffscreenLookupCannotHideGenuineAmbiguity()
        {
            Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.Pick(new[]{new InstalledUiaCandidate(new[]{1},false),new InstalledUiaCandidate(new[]{2},false)},true));
            Assert.Throws<PhysicalGuardException>(()=>InstalledUiaSelection.Pick(new[]{new InstalledUiaCandidate(new[]{1},true),new InstalledUiaCandidate(new[]{2},true)},true));
            Assert.Equal(0,InstalledUiaSelection.Pick(new[]{new InstalledUiaCandidate(new[]{1},true),new InstalledUiaCandidate(new[]{2},false)},true));
        }
        private sealed class InstalledDpiNativeFixture:IInstalledControllerDpiNative
        {
            internal IntPtr ThreadContext=new(-1),ProcessDefault=new(-1),LastSet;
            internal bool IgnoreUnawareRestore;
            private IntPtr Resolve(IntPtr value)=>value==new IntPtr(42)?ProcessDefault:value;
            public IntPtr Current()=>ThreadContext;
            public IntPtr ProcessContext()=>ProcessDefault;
            public bool Equal(IntPtr left,IntPtr right)=>Resolve(left)==Resolve(right);
            public IntPtr Set(IntPtr context){LastSet=context;if(!IgnoreUnawareRestore || context!=new IntPtr(-1))ThreadContext=context;return new IntPtr(42);}
        }
        [Fact]
        public void InstalledDpiRestoresEffectivePrecallModeWhenInheritedTokenChanges()
        {
            var native=new InstalledDpiNativeFixture();var scope=new InstalledControllerDpiScope(native);
            native.ProcessDefault=new IntPtr(-4);scope.Restore();
            Assert.Equal(new IntPtr(-1),native.LastSet);Assert.Equal(new IntPtr(-1),native.Current());
            Assert.Contains("unaware",JsonSerializer.Serialize(scope.Entry));
            Assert.Contains("\"effectiveOriginalRestored\":true",JsonSerializer.Serialize(scope.Restoration));
        }
        [Fact]
        public void InstalledDpiRejectsUnsuccessfulEffectiveRestoration()
        {
            var native=new InstalledDpiNativeFixture();var scope=new InstalledControllerDpiScope(native);native.IgnoreUnawareRestore=true;
            Assert.Equal("installed-controller-dpi-restore",Assert.Throws<PhysicalGuardException>(scope.Restore).Message);
            Assert.Contains("\"effectiveOriginalRestored\":false",JsonSerializer.Serialize(scope.Restoration));
        }
        [Fact]
        public void InstalledIdentityRequiresMeasuredTargetAndRetainsConsoleGuards()
        {
            var review=InstalledReview();var state=Context(review);state.ProfileAbsent=false;
            PhysicalInstalledPolicy.ValidateLiveIdentity(review,state);
            state.Display=null;Assert.Equal("physical-target-display",Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidateLiveIdentity(review,state)).Message);
            state.Display=PhysicalDesktopPolicy.Target("High");Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidateLiveIdentity(review,state));
            state.Display=PhysicalDesktopPolicy.Target("Low");state.SessionId++;Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidateLiveIdentity(review,state));
            state.SessionId=review.SessionId;review.AllowPerUserInstallation=false;Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidateLiveIdentity(review,state));
        }
        [Fact]
        public void InstalledPrelaunchRemovalRequiresAllAbsenceAndOwnershipProofs()
        {
            var review=InstalledReview();var absence=InstalledFresh();absence.ProfilesAbsent=false;
            Assert.True(PhysicalInstalledPolicy.CanRemoveBeforeInstallerLaunch(review,false,absence,InstalledOwned()));
            Assert.False(PhysicalInstalledPolicy.CanRemoveBeforeInstallerLaunch(review,true,absence,InstalledOwned()));
            foreach(var field in typeof(InstalledInitialState).GetProperties())
            {var proof=InstalledFresh();proof.ProfilesAbsent=false;field.SetValue(proof,field.Name=="ProfilesAbsent");Assert.False(PhysicalInstalledPolicy.CanRemoveBeforeInstallerLaunch(review,false,proof,InstalledOwned()));}
            foreach(string field in new[]{"OwnedReceipt","WritersStopped","KnownContents","RegistrationsUnchanged"})
            {var proof=InstalledOwned();typeof(InstalledCleanupState).GetProperty(field).SetValue(proof,false);Assert.False(PhysicalInstalledPolicy.CanRemoveBeforeInstallerLaunch(review,false,absence,proof));}
            review.AllowPerUserInstallation=false;Assert.False(PhysicalInstalledPolicy.CanRemoveBeforeInstallerLaunch(review,false,absence,InstalledOwned()));
        }
        [Fact]
        public void InstalledLaunchAttemptStartsOnlyAfterPreflightAndBeforeNativeStart()
        {
            bool attempted=false,started=false;
            Assert.Throws<PhysicalGuardException>(()=>InstalledControllerDispatcher.StartProcess(()=>throw new PhysicalGuardException("synthetic-preflight"),()=>attempted=true,()=>{started=true;return 1;}));
            Assert.False(attempted);Assert.False(started);
            Assert.Throws<InvalidOperationException>(()=>InstalledControllerDispatcher.StartProcess<int>(()=>{},()=>attempted=true,()=>{Assert.True(attempted);started=true;throw new InvalidOperationException("synthetic-start");}));
            Assert.True(attempted);Assert.True(started);
        }
        [Fact]
        public void InstalledDispatcherFailureCleansOnOwnerAndActuallyStops()
        {
            Dispatcher dispatcher=null;Exception error=null;bool cleaned=false,shutdown=false,stopped=false,continued=false;
            var thread=new Thread(()=>
            {
                dispatcher=Dispatcher.CurrentDispatcher;int owner=Environment.CurrentManagedThreadId;
                try
                {
                    InstalledControllerDispatcher.Run(dispatcher,async()=>
                    {
                        try{await Task.Delay(20);continued=Environment.CurrentManagedThreadId==owner && SynchronizationContext.Current is DispatcherSynchronizationContext;throw new PhysicalGuardException("synthetic-prelaunch");}
                        finally{cleaned=dispatcher.CheckAccess();}
                    },()=>shutdown=dispatcher.CheckAccess());
                    error=new InvalidOperationException("Expected prelaunch failure");
                }
                catch(PhysicalGuardException e){if(e.Message!="synthetic-prelaunch")error=e;}
                catch(Exception e){error=e;}
                finally{stopped=dispatcher.HasShutdownFinished;}
            }){IsBackground=true};
            thread.SetApartmentState(ApartmentState.STA);thread.Start();
            try{Assert.True(thread.Join(10000),"Owned dispatcher did not stop");}
            finally{if(thread.IsAlive && dispatcher!=null){dispatcher.BeginInvokeShutdown(DispatcherPriority.Send);thread.Join(5000);}}
            Assert.Null(error);Assert.True(continued);Assert.True(cleaned);Assert.True(shutdown);Assert.True(stopped);
        }
        [Fact]
        public void InstalledInstallationRequiresExplicitConsentAndFreshOwnedConsole()
        {
            Assert.False(new PhysicalReview().AllowPerUserInstallation);var review=InstalledReview();var state=Context(review);
            Assert.True(PhysicalInstalledPolicy.CanInstall(review,state,InstalledFresh()));
            review.AllowPerUserInstallation=false;Assert.False(PhysicalInstalledPolicy.CanInstall(review,state,InstalledFresh()));
            PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow); // read-only review is permitted, mutation is not
            review.AllowPerUserInstallation=true;state.UserSid="other";Assert.False(PhysicalInstalledPolicy.CanInstall(review,state,InstalledFresh()));
            Assert.False(PhysicalInstalledPolicy.CanInstall(null,state,InstalledFresh()));
        }
        [Fact]
        public void InstalledInstallationRejectsEveryPreexistingStateOrUncleanConsole()
        {
            var review=InstalledReview();
            foreach(var field in typeof(InstalledInitialState).GetProperties())
            {var proof=InstalledFresh();field.SetValue(proof,false);Assert.False(PhysicalInstalledPolicy.CanInstall(review,Context(review),proof));}
            foreach(string field in new[]{"OtherApplication","UnrelatedWindows","Remote"})
            {var state=Context(review);typeof(ConsoleState).GetProperty(field).SetValue(state,true);Assert.False(PhysicalInstalledPolicy.CanInstall(review,state,InstalledFresh()));}
            foreach(string field in new[]{"Active","StandardToken","DefaultInputDesktop","ProfileAbsent","TaskbarUnoccluded","DesktopUnoccluded"})
            {var state=Context(review);typeof(ConsoleState).GetProperty(field).SetValue(state,false);Assert.False(PhysicalInstalledPolicy.CanInstall(review,state,InstalledFresh()));}
            review.ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(-1);Assert.False(PhysicalInstalledPolicy.CanInstall(review,Context(review),InstalledFresh()));
        }
        [Fact]
        public void InstalledFieldsCannotAuthorizeOtherScenarios()
        {
            foreach(string scenario in new[]{"DesktopIntegrated","LiveTheme","DesktopTransitions","DesktopWatch"})
            {var r=InstalledReview();r.Scenario=scenario;Assert.False(PhysicalInstalledPolicy.CanInstall(r,Context(r),InstalledFresh()));Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(r,DateTimeOffset.UtcNow));}
            var review=InstalledReview();review.InstallerSha256="bad";Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow));
            Assert.True(PhysicalDesktopPolicy.IsReceiptName("InstalledRecovery","installed-recovery-abort.json"));Assert.False(PhysicalDesktopPolicy.IsReceiptName("DesktopIntegrated","installed-recovery-abort.json"));
        }
        [Fact]
        public void InstalledUninstallAndProfileRemovalFailClosed()
        {
            var review=InstalledReview();Assert.True(PhysicalInstalledPolicy.CanUninstall(review,InstalledOwned()));Assert.True(PhysicalInstalledPolicy.CanRemoveSyntheticProfile(InstalledOwned()));
            foreach(string field in new[]{"OwnedReceipt","PayloadMatches","RegistryOwned","ShortcutOwned","WritersStopped","RegistrationsUnchanged","KnownContents"})
            {var proof=InstalledOwned();typeof(InstalledCleanupState).GetProperty(field).SetValue(proof,false);Assert.False(PhysicalInstalledPolicy.CanUninstall(review,proof));}
            foreach(string field in new[]{"OwnedReceipt","WritersStopped","KnownContents","UninstallComplete","RetentionVerified"})
            {var proof=InstalledOwned();typeof(InstalledCleanupState).GetProperty(field).SetValue(proof,false);Assert.False(PhysicalInstalledPolicy.CanRemoveSyntheticProfile(proof));}
            review.AllowPerUserInstallation=false;Assert.False(PhysicalInstalledPolicy.CanUninstall(review,InstalledOwned()));
        }
        private static System.Collections.Generic.List<object> InstalledPayload()=>new[]{"PlanBDesktop.exe","PlanBDesktop.dll","PlanBDesktop.deps.json","PlanBDesktop.runtimeconfig.json","PlanB.Cli.exe","PlanB.Cli.dll","PlanB.Cli.deps.json","PlanB.Cli.runtimeconfig.json","LICENSE","LICENSES/Apache-2.0.txt","LICENSES/GPL-3.0.txt","LICENSES/Tomlyn-BSD-2-Clause.txt"}.Select(path=>(object)new{path,sha256=new string('a',64),architecture=path.EndsWith(".exe")?"AMD64":"data"}).ToList();
        private static JsonElement InstalledFiles(object files)=>JsonSerializer.SerializeToElement(files);
        [Fact]
        public void InstalledPayloadRejectsUnsafeAliasedOrHookedInputs()
        {
            Assert.Equal(12,PhysicalInstalledPolicy.ValidatePayload(InstalledFiles(InstalledPayload())).Count);
            foreach(string path in new[]{"../escape","C:/escape","/absolute","a//b","a/./b","a/CON.dll","a/name.","a/name ","a/$temp","a;line","Tests/hook.dll","PlanB.SampleWidget.dll","Microsoft.CodeAnalysis.CSharp.Scripting.dll",".planb-owned.ini"})
            {var files=InstalledPayload();files.Add(new{path,sha256=new string('a',64),architecture="data"});Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidatePayload(InstalledFiles(files)));}
            var duplicate=InstalledPayload();duplicate.Add(new{path="planbdesktop.EXE",sha256=new string('a',64),architecture="AMD64"});Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidatePayload(InstalledFiles(duplicate)));
        }
        [Fact]
        public void InstalledPayloadRequiresRuntimeCliNoticesAndAmd64()
        {
            var complete=InstalledPayload();foreach(var missing in complete)
            {var files=InstalledPayload();files.RemoveAt(complete.IndexOf(missing));Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidatePayload(InstalledFiles(files)));}
            var wrong=InstalledPayload();wrong[0]=new{path="PlanBDesktop.exe",sha256=new string('a',64),architecture="I386"};Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidatePayload(InstalledFiles(wrong)));
            wrong=InstalledPayload();wrong[0]=new{path="PlanBDesktop.exe",sha256="bad",architecture="AMD64"};Assert.Throws<PhysicalGuardException>(()=>PhysicalInstalledPolicy.ValidatePayload(InstalledFiles(wrong)));
        }
        [Fact]
        public void InstalledOwnershipIniRequiresExactGeneratedFilesAndNoExtras()
        {
            var payload=new[]{"PlanBDesktop.exe","LICENSES/Apache-2.0.txt"};
            var files=new[]{"[Files]","PlanBDesktop.exe=1","LICENSES\\Apache-2.0.txt=1"};
            var metadata=new[]{"[Package]","Schema=1","AppHost=PlanBDesktop.exe"};
            var lines=files.Concat(metadata).ToArray();
            Assert.True(PhysicalInstalledPolicy.OwnershipIniMatches(lines,payload));
            Assert.False(PhysicalInstalledPolicy.OwnershipIniMatches(files,payload));
            foreach(string line in lines)
            {
                Assert.False(PhysicalInstalledPolicy.OwnershipIniMatches(lines.Where(x=>x!=line),payload));
                Assert.False(PhysicalInstalledPolicy.OwnershipIniMatches(lines.SelectMany(x=>x==line?new[]{x,x}:new[]{x}),payload));
            }
            foreach(string extra in new[]{"[Other]","Unknown=1","../outside=1","PlanBDesktop.exe=1","Schema=2"})
            {
                Assert.False(PhysicalInstalledPolicy.OwnershipIniMatches(files.Append(extra).Concat(metadata),payload));
                Assert.False(PhysicalInstalledPolicy.OwnershipIniMatches(lines.Append(extra),payload));
            }
            foreach(string wrong in new[]{"Schema=2","AppHost=Other.exe","PlanBDesktop.exe=0"})
                Assert.False(PhysicalInstalledPolicy.OwnershipIniMatches(lines.Select(x=>x.StartsWith(wrong.Split('=')[0]+"=",StringComparison.Ordinal)?wrong:x),payload));
        }
        [Fact]
        public void InstalledOwnershipRegistryRequiresExactlyTheTwoShippingDwords()
        {
            string path=@"Software\PlanB-ownership-test-"+Guid.NewGuid().ToString("N");
            try
            {
                using var owner=Registry.CurrentUser.CreateSubKey(path);
                owner.SetValue("ShortcutDecided",1);
                owner.SetValue("DesktopStartupReceiptSchema",1);
                Assert.True(PhysicalInstalledPolicy.OwnershipRegistrationMatches(owner));
                foreach(string field in owner.GetValueNames())
                {
                    owner.DeleteValue(field);
                    Assert.False(PhysicalInstalledPolicy.OwnershipRegistrationMatches(owner));
                    foreach(object wrong in new object[]{"1",1L,0,2})
                    {
                        owner.SetValue(field,wrong,wrong is long ? RegistryValueKind.QWord : RegistryValueKind.Unknown);
                        Assert.False(PhysicalInstalledPolicy.OwnershipRegistrationMatches(owner));
                    }
                    owner.SetValue(field,1);
                }
                owner.SetValue("StartupOwned","unknown");
                Assert.False(PhysicalInstalledPolicy.OwnershipRegistrationMatches(owner));
                owner.DeleteValue("StartupOwned");
                using var child=owner.CreateSubKey("unknown");
                Assert.False(PhysicalInstalledPolicy.OwnershipRegistrationMatches(owner));
            }
            finally { Registry.CurrentUser.DeleteSubKeyTree(path,false); }
        }
        [Theory]
        [InlineData("DesktopIntegrated")]
        [InlineData("DesktopComparison")]
        public void IntegratedAndComparisonScenariosRetainAllPhysicalGates(string scenario)
        {
            var review = Review(); review.Scenario = scenario;
            PhysicalDesktopPolicy.ValidateReview(review, DateTimeOffset.UtcNow);
            var state = Context(review); PhysicalDesktopPolicy.ValidateConsole(review, state, true, true);
            state.OtherApplication = true;
            Assert.Throws<PhysicalGuardException>(() => PhysicalDesktopPolicy.ValidateConsole(review, state, true, true));
            review.Scenario += "-unreviewed";
            Assert.Throws<PhysicalGuardException>(() => PhysicalDesktopPolicy.ValidateReview(review, DateTimeOffset.UtcNow));
        }
        [Fact]
        public void TransitionLiveAdmissionRequiresOwnedProfileAndRetainsFreshGates()
        {
            var review=Review();review.Scenario="DesktopTransitions";var state=Context(review);
            state.ProfileAbsent=false;state.OwnedSyntheticProfile=true;state.DesktopUnoccluded=false;state.DesktopClearExceptOwnedEdgeBars=true;
            PhysicalDesktopPolicy.ValidateLiveConsole(review,state);
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,true));
            state.OwnedSyntheticProfile=false;Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateLiveConsole(review,state));state.OwnedSyntheticProfile=true;
            state.OtherApplication=true;Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateLiveConsole(review,state));state.OtherApplication=false;
            state.UnrelatedWindows=true;Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateLiveConsole(review,state));state.UnrelatedWindows=false;
            state.DesktopClearExceptOwnedEdgeBars=false;Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateLiveConsole(review,state));
        }
        private static (PhysicalReview Review,ConsoleState Console,SearchHostRecoveryState Proof) SearchRecovery()
        {
            var review=Review();review.Scenario="DesktopTransitions";review.SyntheticProfileManifest="seed.json";review.AllowSearchHostRecovery=true;
            var state=Context(review);state.ProfileAbsent=false;state.OwnedSyntheticProfile=true;state.OwnedChildWindows=2;state.DesktopUnoccluded=false;
            var proof=new SearchHostRecoveryState{AfterExplorerRestart=true,OutsideCaptureAndInput=true,OwnedChild=true,
                ExactSignedSearchHost=true,SearchSameSession=true,ExpectedForeground=true,NoUserInput=true,PointerUnchanged=true,
                SearchBackground=true,SearchProbeMask=0x38,DesktopProbeMask=0x1c7};
            return(review,state,proof);
        }
        [Fact]
        public void SearchRecoveryIsExplicitAndOnlyAfterReviewedExplorerRestart()
        {
            Assert.False(new PhysicalReview().AllowSearchHostRecovery);
            var (review,state,proof)=SearchRecovery();
            Assert.True(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));
            review.AllowSearchHostRecovery=false;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));review.AllowSearchHostRecovery=true;
            foreach(string scenario in new[]{"DesktopIntegrated","LiveTheme","HorizontalBars"})
            {
                review.Scenario=scenario;review.SyntheticProfileManifest=null;
                Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));
                Assert.Equal("physical-search-recovery-scenario",Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow)).Message);
            }
            review.Scenario="DesktopTransitions";review.SyntheticProfileManifest="seed.json";
            proof.AfterExplorerRestart=false;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));proof.AfterExplorerRestart=true;
            proof.OutsideCaptureAndInput=false;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));
        }
        [Fact]
        public void SearchRecoveryRejectsEveryMissingIdentityOrIdleProof()
        {
            foreach(string field in new[]{"OwnedChild","ExactSignedSearchHost","SearchSameSession","ExpectedForeground","NoUserInput","PointerUnchanged"})
            {
                var (review,state,proof)=SearchRecovery();typeof(SearchHostRecoveryState).GetProperty(field).SetValue(proof,false);
                Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));
            }
            foreach(string field in new[]{"Explorer","TaskbarVisible","TaskbarUnoccluded","OwnedSyntheticProfile","Active","DefaultInputDesktop","StandardToken","Interactive","X64","Windows11"})
            {
                var (review,state,proof)=SearchRecovery();typeof(ConsoleState).GetProperty(field).SetValue(state,false);
                Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));
            }
            foreach(string field in new[]{"ProfileAbsent","OtherApplication","UnrelatedWindows","Remote"})
            {
                var (review,state,proof)=SearchRecovery();typeof(ConsoleState).GetProperty(field).SetValue(state,true);
                Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));
            }
            var (r,s,p)=SearchRecovery();s.OwnedChildWindows=0;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,p));
            (r,s,p)=SearchRecovery();s.UserSid="other";Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,p));
            (r,s,p)=SearchRecovery();s.SessionId++;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,p));
            (r,s,p)=SearchRecovery();r.ExpiresUtc=DateTimeOffset.UtcNow.AddSeconds(-1);Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,p));
            (r,s,p)=SearchRecovery();s.UnrelatedWindowCount=1;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,p));
            (r,s,p)=SearchRecovery();s.BlockerCategories["unexpected"]=1;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,p));
            Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(null,s,p));Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,null,p));Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,null));
        }
        [Fact]
        public void SearchRecoveryRequiresExactBackgroundProbeAndSingleAttempt()
        {
            foreach(int mask in new[]{0,1,0x10,0x39,0x138,0x1ff})
            {var (r,s,p)=SearchRecovery();p.SearchProbeMask=mask;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,p));}
            foreach(int mask in new[]{0,1,0x1c6,0x1ff})
            {var (r,s,p)=SearchRecovery();p.DesktopProbeMask=mask;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(r,s,p));}
            var (review,state,proof)=SearchRecovery();
            proof.SearchBackground=false;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));proof.SearchBackground=true;
            proof.OpenedByThisAttempt=true;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));proof.OpenedByThisAttempt=false;
            proof.Attempt=1;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));proof.Attempt=0;
            state.DesktopUnoccluded=true;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));state.DesktopUnoccluded=false;
            state.DesktopClearExceptOwnedEdgeBars=true;Assert.False(PhysicalDesktopPolicy.CanRecoverSearchHost(review,state,proof));
        }
        [Fact]
        public void SearchEscapeRequiresThisAttemptAndRechecksAllSafetyProofs()
        {
            var (review,state,proof)=SearchRecovery();
            Assert.False(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof));
            proof.SearchBackground=false;proof.OpenedByThisAttempt=true;proof.Attempt=1;
            Assert.True(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof));
            foreach(string field in new[]{"AfterExplorerRestart","OutsideCaptureAndInput","OwnedChild","ExactSignedSearchHost","SearchSameSession","ExpectedForeground","NoUserInput","PointerUnchanged","OpenedByThisAttempt"})
            {
                typeof(SearchHostRecoveryState).GetProperty(field).SetValue(proof,false);
                Assert.False(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof));
                typeof(SearchHostRecoveryState).GetProperty(field).SetValue(proof,true);
            }
            proof.SearchBackground=true;Assert.False(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof));proof.SearchBackground=false;
            proof.Attempt=0;Assert.False(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof));proof.Attempt=1;
            review.AllowSearchHostRecovery=false;Assert.False(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof));review.AllowSearchHostRecovery=true;
            state.UnrelatedWindows=true;Assert.False(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof));state.UnrelatedWindows=false;
            state.OwnedSyntheticProfile=false;Assert.False(PhysicalDesktopPolicy.CanCloseRecoveredSearchHost(review,state,proof));
        }

        [Fact]
        public void RetiredSourceWatcherCannotBeAdmittedAsAPhysicalScenario()
        {
            var review = Review(); review.Scenario = "DesktopWatch";
            Assert.Equal("physical-scenario", Assert.Throws<PhysicalGuardException>(() =>
                PhysicalDesktopPolicy.ValidateReview(review, DateTimeOffset.UtcNow)).Message);
        }

        private static PhysicalReview OwnedProfileReview()
        {
            var review=Review();review.Scenario="DesktopTransitions";review.Digest=new string('f',64);review.SyntheticProfileManifest="seed.json";
            Directory.CreateDirectory(review.Workspace);
            var seed=new ProfileSeed{Schema=1,Scenario=review.Scenario,Files=new[]{new ProfileSeedFile{Area="local",Path="settings.json",Content="{}"},new ProfileSeedFile{Area="roaming",Path="stacks.xml",Content="<ArrayOfString/>"},new ProfileSeedFile{Area="roaming",Path="config/desktop.toml",Content="schema=1\n"}}};
            string path=Path.Combine(review.Workspace,review.SyntheticProfileManifest);File.WriteAllText(path,JsonSerializer.Serialize(seed,new JsonSerializerOptions{PropertyNamingPolicy=JsonNamingPolicy.CamelCase}));
            review.Files=new[]{new ReviewedFile{Path=review.SyntheticProfileManifest,Sha256=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))}};return review;
        }
        [Theory]
        [InlineData(false)] [InlineData(true)]
        public void OwnedProfileMismatchPreventsAnyRemovalIncludingUnknownEmptyDirectories(bool directory)
        {
            var review=OwnedProfileReview();using var self=System.Diagnostics.Process.GetCurrentProcess();long start=self.StartTime.ToUniversalTime().Ticks;
            try
            {
                PhysicalOwnedProfile.Create(review);Assert.True(PhysicalOwnedProfile.Verify(review,self.Id,start));
                string unknown=Path.Combine(review.ProfileLocalDirectory,"unknown");if(directory)Directory.CreateDirectory(unknown);else File.WriteAllText(unknown,"preserve");
                Assert.Throws<PhysicalGuardException>(()=>PhysicalOwnedProfile.DeleteVerified(review,self.Id,start));
                Assert.True(File.Exists(Path.Combine(review.ProfileLocalDirectory,"settings.json")));Assert.True(File.Exists(Path.Combine(review.ProfileRoamingDirectory,"stacks.xml")));
                if(directory)Directory.Delete(unknown);else File.Delete(unknown);
                PhysicalOwnedProfile.DeleteVerified(review,self.Id,start);Assert.False(Directory.Exists(review.ProfileLocalDirectory));Assert.False(Directory.Exists(review.ProfileRoamingDirectory));
            }
            finally{Directory.Delete(review.Workspace,true);}
        }
        [Fact]
        public void OwnedProfileCreatePreservesPreexistingState()
        {
            var review=OwnedProfileReview();Directory.CreateDirectory(review.ProfileLocalDirectory);string existing=Path.Combine(review.ProfileLocalDirectory,"existing.txt");File.WriteAllText(existing,"preserve");
            try
            {
                Assert.Throws<PhysicalGuardException>(()=>PhysicalOwnedProfile.Create(review));
                Assert.Equal("preserve",File.ReadAllText(existing));Assert.False(Directory.Exists(review.ProfileRoamingDirectory));
            }
            finally{Directory.Delete(review.Workspace,true);}
        }
        [Fact]
        public void OwnedProfileCannotBeRemovedByADifferentOwner()
        {
            var review=OwnedProfileReview();using var self=System.Diagnostics.Process.GetCurrentProcess();long start=self.StartTime.ToUniversalTime().Ticks;
            try
            {
                PhysicalOwnedProfile.Create(review);
                Assert.Throws<PhysicalGuardException>(()=>PhysicalOwnedProfile.DeleteVerified(review,self.Id,start+1));
                Assert.True(File.Exists(Path.Combine(review.ProfileLocalDirectory,"settings.json")));
                PhysicalOwnedProfile.DeleteVerified(review,self.Id,start);
            }
            finally{Directory.Delete(review.Workspace,true);}
        }
        [Theory]
        [InlineData("Low",1366,768,96,100)]
        [InlineData("High",1920,1080,144,125)]
        public void RequiredPhysicalTargetsKeepDisplayAndTextIndependent(string scale,int width,int height,int dpi,int text)
        {
            var target=PhysicalDesktopPolicy.Target(scale);
            Assert.Equal(width,target.Width); Assert.Equal(height,target.Height); Assert.Equal(dpi,target.Dpi); Assert.Equal(text,target.TextPercent);
        }
        [Theory]
        [InlineData("Windows11")] [InlineData("X64")] [InlineData("StandardToken")] [InlineData("Interactive")]
        [InlineData("Active")] [InlineData("DefaultInputDesktop")] [InlineData("Explorer")] [InlineData("TaskbarVisible")]
        [InlineData("TaskbarUnoccluded")] [InlineData("DesktopUnoccluded")] [InlineData("ProfileAbsent")]
        public void EveryRequiredConsoleAndCleanlinessGateRejectsBeforeLaunch(string property)
        {
            var review=Review();var state=Context(review);PhysicalDesktopPolicy.ValidateConsole(review,state,true,true);
            typeof(ConsoleState).GetProperty(property).SetValue(state,false);
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,true));
        }
        [Theory]
        [InlineData("MachineName")] [InlineData("UserSid")] [InlineData("ProfileLocalDirectory")] [InlineData("ProfileRoamingDirectory")]
        public void AReviewCannotAuthorizeADifferentIdentityOrProfile(string property)
        {
            var review=Review();var state=Context(review);
            typeof(ConsoleState).GetProperty(property).SetValue(state,"different");
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,true));
        }
        [Theory]
        [InlineData("SessionId",0)] [InlineData("SessionId",8)] [InlineData("ConsoleSessionId",8)] [InlineData("Monitors",2)]
        public void SessionZeroOtherConsoleAndMultipleMonitorsAreNotAdmitted(string property,int value)
        {
            var review=Review();var state=Context(review);typeof(ConsoleState).GetProperty(property).SetValue(state,value);
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,true));
        }
        [Theory]
        [InlineData("Remote")] [InlineData("OtherApplication")] [InlineData("UnrelatedWindows")]
        public void RemoteAndCompetingApplicationContextsAreRejected(string property)
        {
            var review=Review();var state=Context(review);typeof(ConsoleState).GetProperty(property).SetValue(state,true);
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,true));
        }
        [Theory]
        [InlineData("SmallWindow",false,true,false,false)]
        [InlineData("MinimizedWindow",false,true,true,false)]
        [InlineData("WorkerW",false,true,false,false)]
        public void SmallMinimizedTaskAndImpersonatedDesktopWindowsBlockCleanAdmission(string name,bool explorer,bool visible,bool minimized,bool task)
            => Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop(name,explorer,true,visible,minimized,task));
        [Fact]
        public void OnlyVerifiedExplorerDesktopSurfacesAreAllowed()
        {
            foreach (string name in new[]{"Progman","WorkerW","Shell_TrayWnd"}) Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop(name,true,true,true,false,false));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("NotifyIconOverflowWindow",true,true,true,false,false));
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("other-session",false,false,true,false,false));
        }
        [Fact]
        public void InvisibleNonTasksAndObservedSurfaceLessOsToolsDoNotMasqueradeAsApps()
        {
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("invisible-appwindow",false,true,false,false,true));
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("hidden-iconic-no-task",false,true,false,true,false));
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("zero-area-tool",false,true,true,false,false,false,true,false,0,0));
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("os-one-pixel-tool",false,true,true,false,false,false,true,false,1,1,true));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("foreign-one-pixel-tool",false,true,true,false,false,false,true,false,1,1,false));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("visible-appwindow",false,true,true,false,true,false,true,false,0,0,true));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("minimized-terminal",false,true,true,true,true));
        }
        [Fact]
        public void CloakedOsInfrastructureDoesNotAdmitCloakedOrMinimizedApplications()
        {
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("DummyDWMListenerWindow",true,true,true,false,false,true,true));
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("ThumbnailDeviceHelperWnd",true,true,true,false,false,true,true));
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("EdgeUiInputTopWndClass",true,true,true,false,false,true));
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("Windows.UI.Core.CoreWindow",false,true,true,false,false,true,false,true));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("DummyDWMListenerWindow",false,true,true,false,false,true,true));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("DummyDWMListenerWindow",true,true,true,true,false,true,true));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("DummyDWMListenerWindow",true,true,true,false,true,true,true));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("Windows.UI.Core.CoreWindow",false,true,true,false,false,true,false,false));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("third-party",false,true,true,false,false,true,true));
            Assert.False(PhysicalDesktopPolicy.BlocksCleanDesktop("ApplicationFrameWindow",false,true,true,false,false,true,false,false,200,100,true,true));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("ApplicationFrameWindow",false,true,true,false,false,true,false,false,200,100,true,false));
        }
        [Fact]
        public void AnAdvertisedResolutionAloneCannotSatisfyDpiAndTextOrRestoration()
        {
            var review=Review();var state=Context(review);state.Display.Dpi=144;
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,true));
            state.Display.Dpi=96;state.Display.TextPercent=125;
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,true));
            state.Display.TextPercent=100;state.Display.Frequency=60;state.Display.BitsPerPixel=32;
            Assert.True(PhysicalDesktopPolicy.SameDisplay(state.Display,review.Baseline));state.Display.Frequency=59;
            Assert.False(PhysicalDesktopPolicy.SameDisplay(state.Display,review.Baseline));
        }
        [Theory]
        [InlineData("DesktopIcons")] [InlineData("TraySettingsNames")] [InlineData("")]
        public void PhysicalConsentDoesNotEnableUnassignedScenarios(string scenario)
        { var review=Review();review.Scenario=scenario;Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow)); }
        [Theory]
        [InlineData("HorizontalBars")] [InlineData("TaskWidgets")] [InlineData("VerticalLauncher")] [InlineData("ApplicationRules")]
        [InlineData("WidgetSdkSample")]
        public void OnlyAssignedPhysicalScenariosKeepAllReviewRequirements(string scenario)
        {
            var review = Review(); review.Scenario = scenario;
            PhysicalDesktopPolicy.ValidateReview(review, DateTimeOffset.UtcNow);
            review.Head = "unknown";
            Assert.Throws<PhysicalGuardException>(() => PhysicalDesktopPolicy.ValidateReview(review, DateTimeOffset.UtcNow));
        }
        [Fact]
        public void ReviewsExpireAndRequireAnExactSourceToolchainAndBoundedLifetime()
        {
            var review=Review();PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow);
            review.ExpiresUtc=DateTimeOffset.UtcNow.AddMinutes(-1);Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow));
            review=Review();review.ExpiresUtc=DateTimeOffset.UtcNow.AddDays(2);Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow));
            review=Review();review.Head="unknown";Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow));
            review=Review();review.TimeoutSeconds=1201;Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow));
            review=Review();review.DotnetSha256="unknown";Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow));
        }
        [Fact]
        public void ReviewBytesAndStrictSchemaAreIndependentlyPinned()
        {
            string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".json");
            try
            {
                var options=new JsonSerializerOptions {PropertyNamingPolicy=JsonNamingPolicy.CamelCase};
                File.WriteAllText(file,JsonSerializer.Serialize(Review(),options));
                string hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
                Assert.NotNull(PhysicalDesktopPolicy.ReadReview(file,hash));
                Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ReadReview(file,new string('0',64)));
                File.WriteAllText(file,File.ReadAllText(file).TrimEnd('}')+",\"unexpected\":true}");
                hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
                Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ReadReview(file,hash));
            }
            finally { File.Delete(file); }
        }
        [Theory]
        [InlineData("../escape")] [InlineData(".")]
        public void AReviewedRelativeFileCannotEscapeTheCheckout(string value)
        { Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.Within(Review().Workspace,value)); }
        [Fact]
        public void ProbeProjectionOmitsPrivateReviewIdentityAndPaths()
        {
            var review=Review();var state=Context(review);
            string json=JsonSerializer.Serialize(PhysicalDesktopNative.PublicObservation(state));
            Assert.DoesNotContain(state.UserSid,json);Assert.DoesNotContain(state.MachineName,json);Assert.DoesNotContain(state.ProfileLocalDirectory,json);
            Assert.DoesNotContain("sessionId",json,StringComparison.OrdinalIgnoreCase);Assert.DoesNotContain("title",json,StringComparison.OrdinalIgnoreCase);
            Assert.Contains("activeConsole",json); Assert.Contains("pointerOverTaskbar",json);
        }
        [Fact]
        public void BlockerCategoriesDescribeConditionsWithoutWindowIdentity()
        {
            Assert.Equal("minimized-window",PhysicalDesktopPolicy.WindowBlockerCategory(true,true,false,false));
            Assert.Equal("visible-task-window",PhysicalDesktopPolicy.WindowBlockerCategory(false,true,false,false));
            Assert.Equal("cloaked-unverified-frame",PhysicalDesktopPolicy.WindowBlockerCategory(false,false,true,true));
            Assert.Equal("unverified-system-class",PhysicalDesktopPolicy.WindowBlockerCategory(false,false,false,true));
            Assert.Equal("visible-user-window",PhysicalDesktopPolicy.WindowBlockerCategory(false,false,false,false));
        }
        [Fact]
        public void OnlyTheObservedProtectedShellExperienceShapesAreExempt()
        {
            bool Blocks(bool host=true,bool os=true,string name="Windows.UI.Core.CoreWindow",bool minimized=false,bool task=false,int width=0,int height=0,int cloak=2,int left=0,int top=0)
                => PhysicalDesktopPolicy.BlocksCleanDesktop(name,false,true,true,minimized,task,cloak!=0,false,false,width,height,os,false,host,cloak,left,top);
            Assert.False(Blocks());
            Assert.False(Blocks(left:1920,top:1128));
            Assert.False(Blocks(left:int.MinValue,top:int.MinValue));
            Assert.False(Blocks(width:1,height:1));
            Assert.True(Blocks(host:false)); Assert.True(Blocks(os:false)); Assert.True(Blocks(name:"other"));
            Assert.True(Blocks(minimized:true)); Assert.True(Blocks(task:true));
            Assert.True(Blocks(width:1)); Assert.True(Blocks(height:1));
            Assert.True(Blocks(width:2,height:2)); Assert.True(Blocks(width:-1,height:-1));
            Assert.True(Blocks(width:1,height:1,left:1)); Assert.True(Blocks(width:1,height:1,top:1));
            Assert.False(Blocks(left:-1)); Assert.False(Blocks(top:-1));
            Assert.True(Blocks(width:1,height:1,left:-1)); Assert.True(Blocks(width:1,height:1,top:-1));
            Assert.True(Blocks(width:1,height:1,left:1920,top:1128));
            Assert.True(Blocks(width:1,height:1,host:false)); Assert.True(Blocks(width:1,height:1,os:false));
            Assert.True(Blocks(width:1,height:1,name:"other")); Assert.True(Blocks(width:1,height:1,minimized:true));
            Assert.True(Blocks(width:1,height:1,task:true));
            Assert.True(Blocks(cloak:0)); Assert.True(Blocks(cloak:1)); Assert.True(Blocks(cloak:3));
            Assert.True(Blocks(width:1,height:1,cloak:0)); Assert.True(Blocks(width:1,height:1,cloak:1)); Assert.True(Blocks(width:1,height:1,cloak:3));
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("Windows.UI.Core.CoreWindow",false,true,true,false,false,true,false,false,1,1,true,false,true,2));
        }
        [Fact]
        public void AClosedSettingsFrameNeedsAnUnambiguousProtectedShellPair()
        {
            Assert.True(PhysicalDesktopPolicy.AdmitsPairedClosedSettingsFrame(1,1,0));
            Assert.False(PhysicalDesktopPolicy.AdmitsPairedClosedSettingsFrame(1,0,0));
            Assert.False(PhysicalDesktopPolicy.AdmitsPairedClosedSettingsFrame(2,1,0));
            Assert.False(PhysicalDesktopPolicy.AdmitsPairedClosedSettingsFrame(1,2,0));
            Assert.False(PhysicalDesktopPolicy.AdmitsPairedClosedSettingsFrame(1,1,1));
        }
        [Fact]
        public void ScaleMutationNeedsExplicitApprovalAndNamesForTheActualBaseline()
        {
            var review=Review();review.AllowScaleChanges=true;review.Baseline.Dpi=120;
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow));
            review.SettingsWindowName="synthetic-settings";review.SettingsApplyName="synthetic-apply";review.DisplayScale100Name="synthetic100";review.DisplayScale150Name="synthetic150";
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow));
            review.DisplayScale125Name="synthetic125";PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow);
            Assert.Equal(125,PhysicalDesktopPolicy.DisplayPercent(120));Assert.Equal("synthetic125",PhysicalDesktopPolicy.ReviewedScaleName(review,125));
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ReviewedScaleName(review,200));
        }
        [Fact]
        public void TooltipGeometryRequiresTheObservedSmallPopupAboveTheFullBottomTaskbar()
        {
            var display=PhysicalDesktopPolicy.Target("Low");int[] popup={500,675,554,716},taskbar={0,720,1366,768};
            Assert.True(PhysicalDesktopPolicy.TaskbarTooltipGeometry(display,popup,taskbar));
            Assert.False(PhysicalDesktopPolicy.TaskbarTooltipGeometry(display,new[]{500,660,554,700},taskbar));
            Assert.False(PhysicalDesktopPolicy.TaskbarTooltipGeometry(display,new[]{500,700,554,741},taskbar));
            Assert.False(PhysicalDesktopPolicy.TaskbarTooltipGeometry(display,new[]{500,675,700,716},taskbar));
            Assert.False(PhysicalDesktopPolicy.TaskbarTooltipGeometry(display,new[]{500,675,510,716},taskbar));
            Assert.False(PhysicalDesktopPolicy.TaskbarTooltipGeometry(display,popup,new[]{0,0,1366,48}));
            Assert.False(PhysicalDesktopPolicy.TaskbarTooltipGeometry(display,popup,new[]{1,720,1366,768}));
            Assert.False(PhysicalDesktopPolicy.TaskbarTooltipGeometry(display,popup,new[]{0,720,1366,767}));
            Assert.True(PhysicalDesktopPolicy.TaskbarTooltipGeometry(PhysicalDesktopPolicy.Target("High"),new[]{683,935,773,1004},new[]{0,1008,1920,1080}));
            var baseline=new DisplayState{Width=1920,Height=1200,Dpi=120};
            Assert.True(PhysicalDesktopPolicy.TaskbarTooltipGeometry(baseline,new[]{733,1083,800,1135},new[]{0,1140,1920,1200}));
        }
        [Fact]
        public void TooltipHoverNeedsConsentExactExplorerIdentityForegroundAndTheSoleBlocker()
        {
            var review=Review();var state=Context(review);state.UnrelatedWindows=true;state.UnrelatedWindowCount=1;state.BlockerCategories["visible-user-window"]=1;
            bool Allowed(bool owner=true,bool foreground=true,string name="Xaml_WindowedPopupClass",bool visible=true,bool minimized=false,bool task=false,bool tool=false,int cloak=0)
                => PhysicalDesktopPolicy.CanRecoverTaskbarTooltip(review,state,owner,foreground,name,visible,minimized,task,tool,cloak,new[]{500,675,554,716},new[]{0,720,1366,768});
            Assert.False(Allowed());review.AllowTaskbarTooltipHoverRecovery=true;Assert.True(Allowed());
            Assert.False(Allowed(owner:false));Assert.False(Allowed(foreground:false));Assert.False(Allowed(name:"other"));Assert.False(Allowed(visible:false));
            Assert.False(Allowed(minimized:true));Assert.False(Allowed(task:true));Assert.False(Allowed(tool:true));Assert.False(Allowed(cloak:1));
            foreach(string property in new[]{"Explorer","TaskbarVisible","TaskbarUnoccluded","DesktopUnoccluded","ProfileAbsent","StandardToken"})
            {typeof(ConsoleState).GetProperty(property).SetValue(state,false);Assert.False(Allowed());typeof(ConsoleState).GetProperty(property).SetValue(state,true);}
            state.UnrelatedWindowCount=2;Assert.False(Allowed());state.UnrelatedWindowCount=1;
            state.OtherApplication=true;Assert.False(Allowed());state.OtherApplication=false;
            state.BlockerCategories["minimized-window"]=1;Assert.False(Allowed());state.BlockerCategories.Remove("minimized-window");
            Assert.True(Allowed());
            // Eligibility for a pointer-only attempt never exempts the popup
            // from the normal visibility/cleanliness guard.
            Assert.True(PhysicalDesktopPolicy.BlocksCleanDesktop("Xaml_WindowedPopupClass",true,true,true,false,false));
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,false));
        }
        [Fact]
        public void TooltipMotionCanAccountOnlyForTheIndependentlyVerifiedClosedSettingsPair()
        {
            var review=Review();review.AllowTaskbarTooltipHoverRecovery=true;var state=Context(review);
            state.UnrelatedWindows=true;state.UnrelatedWindowCount=2;state.BlockerCategories["visible-user-window"]=1;state.BlockerCategories["cloaked-unverified-frame"]=1;
            bool Allowed()=>PhysicalDesktopPolicy.CanRecoverTaskbarTooltip(review,state,true,true,"Xaml_WindowedPopupClass",true,false,false,false,0,new[]{500,675,554,716},new[]{0,720,1366,768});
            Assert.False(Allowed());state.VerifiedClosedSettingsPair=true;Assert.True(Allowed());
            Assert.Throws<PhysicalGuardException>(()=>PhysicalDesktopPolicy.ValidateConsole(review,state,true,false));
            state.UnrelatedWindowCount=3;Assert.False(Allowed());state.UnrelatedWindowCount=2;
            state.BlockerCategories["cloaked-unverified-frame"]=2;Assert.False(Allowed());state.BlockerCategories["cloaked-unverified-frame"]=1;
            state.BlockerCategories["minimized-window"]=1;Assert.False(Allowed());state.BlockerCategories.Remove("minimized-window");
            Assert.True(Allowed());state.VerifiedClosedSettingsPair=false;Assert.False(Allowed());
        }
        [Fact]
        public void TooltipRepeatPinsNativeIdentityBothRectanglesAndAnOutsideReturnPoint()
        {
            PhysicalDesktopNative.TaskbarTooltipHover Plan()=>new(){Taskbar=new IntPtr(10),Popup=new IntPtr(11),ExplorerProcess=12,
                Point=new(){X=341,Y=744},PopupBounds=new[]{500,675,554,716},TaskbarBounds=new[]{0,720,1366,768}};
            var a=Plan();var b=Plan();Assert.True(PhysicalDesktopNative.SameTaskbarTooltip(a,b));
            b.Popup=new IntPtr(13);Assert.False(PhysicalDesktopNative.SameTooltipIdentity(a,b));b=Plan();
            b.Taskbar=new IntPtr(14);Assert.False(PhysicalDesktopNative.SameTooltipIdentity(a,b));b=Plan();
            b.ExplorerProcess=15;Assert.False(PhysicalDesktopNative.SameTooltipIdentity(a,b));b=Plan();
            b.PopupBounds[0]++;Assert.False(PhysicalDesktopNative.SameTaskbarTooltip(a,b));Assert.True(PhysicalDesktopNative.SameTooltipIdentity(a,b));b=Plan();
            b.TaskbarBounds[1]++;Assert.False(PhysicalDesktopNative.SameTaskbarTooltip(a,b));b=Plan();
            b.Point=new(){X=342,Y=744};Assert.False(PhysicalDesktopNative.SameTaskbarTooltip(a,b));b=Plan();
            b.PopupBounds=null;Assert.False(PhysicalDesktopNative.SameTaskbarTooltip(a,b));Assert.False(PhysicalDesktopNative.SameTooltipIdentity(a,null));
            Assert.True(PhysicalDesktopNative.CursorOutsideTaskbar(a,new(){X=683,Y=384}));
            Assert.False(PhysicalDesktopNative.CursorOutsideTaskbar(a,a.Point));
            Assert.False(PhysicalDesktopNative.CursorOutsideTaskbar(a,new(){X=800,Y=750}));
            Assert.False(PhysicalDesktopNative.CursorOutsideTaskbar(null,new(){X=683,Y=384}));
        }
        [Theory]
        [InlineData("LiveTheme", "live-theme-away.json", true)]
        [InlineData("LiveTheme", "live-theme-restored.json", true)]
        [InlineData("LiveTheme", "live-theme-abort.json", true)]
        [InlineData("HorizontalBars", "live-theme-away.json", false)]
        [InlineData("ApplicationRules", "live-theme-abort.json", false)]
        [InlineData("livetheme", "live-theme-abort.json", false)]
        [InlineData("LiveTheme", "live-theme-other.json", false)]
        [InlineData("LiveTheme", "../live-theme-abort.json", false)]
        [InlineData("LiveTheme", "run-start.json\n", false)]
        public void LiveThemeReceiptNamesStayRestrictedToReviewedScenario(string scenario, string name, bool expected) =>
            Assert.Equal(expected, PhysicalDesktopPolicy.IsReceiptName(scenario, name));

        [Theory]
        [InlineData("#32770", "#32770")]
        [InlineData("Xaml_WindowedPopupClass", "Xaml_WindowedPopupClass")]
        [InlineData("HwndWrapper[Budget-private-2026.xlsx]", "WPF")]
        [InlineData("Chrome_WidgetWin_tab-CANARY", "Chromium")]
        [InlineData("Budget-private-2026.xlsx", "other")]
        [InlineData(null, "other")]
        public void BlockerClassDiagnosticsNeverEchoArbitraryWindowClasses(string input, string expected) =>
            Assert.Equal(expected, PhysicalDesktopPolicy.PublicWindowClass(input));

        [Theory]
        [InlineData("125%", 125)]
        [InlineData("150% (Recommended)", 150)]
        [InlineData("100% (recommended)", 100)]
        [InlineData("125% Budget-private-2026.xlsx", null)]
        [InlineData("125% (Budget-private-2026.xlsx)", null)]
        [InlineData("90%", null)]
        [InlineData("150%\n", null)]
        [InlineData(null, null)]
        public void ScaleChoiceDiagnosticsRetainOnlyKnownPercentages(string input, int? expected) =>
            Assert.Equal(expected, PhysicalDesktopPolicy.PublicScaleChoice(input));
    }
}
