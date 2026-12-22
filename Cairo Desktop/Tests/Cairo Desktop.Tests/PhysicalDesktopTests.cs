// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Testing.Physical;
using System;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace CairoDesktop.Tests
{
    public class PhysicalDesktopTests
    {
        private static PhysicalReview Review()
        {
            string root = Path.Combine(Path.GetTempPath(), "physical-policy-" + Guid.NewGuid().ToString("N"));
            string id = Guid.NewGuid().ToString("N");
            return new PhysicalReview { Schema=1, RunId=id, ExpiresUtc=DateTimeOffset.UtcNow.AddHours(1), MachineName="synthetic-machine", UserSid="synthetic-principal",
                SessionId=7, Workspace=root, Head=new string('a',40), Tree=new string('b',40), BaseCommit=new string('c',40),
                Host="host/CairoDesktop.ComponentHost.dll", Binaries="bin", DotnetPath=Path.Combine(root,"dotnet.exe"), DotnetSha256=new string('d',64), SdkVersion="10.0.405",
                OutputDirectory=Path.Combine(root,"artifacts","physical-desktop",id), ProfileLocalDirectory=Path.Combine(root,"local","PlanB.Windows"), ProfileRoamingDirectory=Path.Combine(root,"roaming","PlanB.Windows"),
                Scenario="HorizontalBars", Scale="Low", TimeoutSeconds=300, Baseline=new DisplayState {Width=1366,Height=768,Dpi=96,TextPercent=100,Frequency=60,BitsPerPixel=32},
                Files=new[]{new ReviewedFile {Path="host/CairoDesktop.ComponentHost.dll",Sha256=new string('e',64)}} };
        }
        private static ConsoleState Context(PhysicalReview review) => new ConsoleState
        {
            MachineName=review.MachineName, UserSid=review.UserSid, ProfileLocalDirectory=review.ProfileLocalDirectory, ProfileRoamingDirectory=review.ProfileRoamingDirectory,
            Windows11=true,X64=true,StandardToken=true,Interactive=true,SessionId=7,ConsoleSessionId=7,Active=true,DefaultInputDesktop=true,Monitors=1,
            Explorer=true,TaskbarVisible=true,TaskbarUnoccluded=true,DesktopUnoccluded=true,ProfileAbsent=true,Display=PhysicalDesktopPolicy.Target("Low")
        };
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
