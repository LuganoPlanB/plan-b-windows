// SPDX-License-Identifier: GPL-3.0-or-later
// Test tooling only. Physical authorization is independent of hosted-job authorization.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace CairoDesktop.Testing.Physical
{
    public sealed class PhysicalGuardException : Exception
    {
        public PhysicalGuardException(string code) : base(code) { }
    }
    public sealed class ReviewedFile
    {
        public string Path { get; set; }
        public string Sha256 { get; set; }
    }
    public sealed class DisplayState
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public int Dpi { get; set; }
        public int TextPercent { get; set; }
        public int Frequency { get; set; }
        public int BitsPerPixel { get; set; }
        public int Orientation { get; set; }
    }
    public sealed class PhysicalReview
    {
        public int Schema { get; set; }
        public string RunId { get; set; }
        public DateTimeOffset ExpiresUtc { get; set; }
        public string MachineName { get; set; }
        public string UserSid { get; set; }
        public int SessionId { get; set; }
        public string Workspace { get; set; }
        public string Head { get; set; }
        public string Tree { get; set; }
        public string BaseCommit { get; set; }
        public string Host { get; set; }
        public string Binaries { get; set; }
        public string DotnetPath { get; set; }
        public string DotnetSha256 { get; set; }
        public string SdkVersion { get; set; }
        public string OutputDirectory { get; set; }
        public string ProfileLocalDirectory { get; set; }
        public string ProfileRoamingDirectory { get; set; }
        public string Scenario { get; set; }
        public string SyntheticProfileManifest { get; set; }
        public string PwshPath { get; set; }
        public string PwshSha256 { get; set; }
        public string Scale { get; set; }
        public int TimeoutSeconds { get; set; }
        public bool AllowResolutionChanges { get; set; }
        public bool AllowScaleChanges { get; set; }
        public bool AllowTaskbarTooltipHoverRecovery { get; set; }
        public bool AllowSearchHostRecovery { get; set; }
        public bool AllowPerUserInstallation { get; set; }
        public string Installer { get; set; }
        public string InstallerSha256 { get; set; }
        public string PackageManifest { get; set; }
        public string PackageManifestSha256 { get; set; }
        public string ReleaseManifest { get; set; }
        public string ReleaseManifestSha256 { get; set; }
        public string Sbom { get; set; }
        public string SbomSha256 { get; set; }
        public string PackageChecksums { get; set; }
        public string PackageChecksumsSha256 { get; set; }
        public string SettingsWindowName { get; set; }
        public string SettingsApplyName { get; set; }
        public string DisplayScale100Name { get; set; }
        public string DisplayScale125Name { get; set; }
        public string DisplayScale150Name { get; set; }
        public string DisplayScale175Name { get; set; }
        public string DisplayScale200Name { get; set; }
        public DisplayState Baseline { get; set; }
        public ReviewedFile[] Files { get; set; }
        [JsonIgnore] public string Digest { get; set; }
    }
    public sealed class ConsoleState
    {
        // Private review values are compared, never included in the public probe report.
        public string MachineName { get; set; }
        public string UserSid { get; set; }
        public string ProfileLocalDirectory { get; set; }
        public string ProfileRoamingDirectory { get; set; }
        public bool Windows11 { get; set; }
        public bool X64 { get; set; }
        public bool StandardToken { get; set; }
        public bool Interactive { get; set; }
        public int SessionId { get; set; }
        public int ConsoleSessionId { get; set; }
        public bool Active { get; set; }
        public bool DefaultInputDesktop { get; set; }
        public bool Remote { get; set; }
        public int Monitors { get; set; }
        public bool Explorer { get; set; }
        public bool TaskbarVisible { get; set; }
        public bool TaskbarUnoccluded { get; set; }
        public bool PointerObservationAvailable { get; set; }
        public bool PointerOverTaskbar { get; set; }
        public bool DesktopUnoccluded { get; set; }
        public bool OtherApplication { get; set; }
        public bool UnrelatedWindows { get; set; }
        public int UnrelatedWindowCount { get; set; }
        public bool VerifiedClosedSettingsPair { get; set; }
        public Dictionary<string,int> BlockerCategories { get; set; } = new Dictionary<string,int>();
        public List<object> BlockerDetails { get; set; } = new List<object>();
        public int OmittedBlockerDetails { get; set; }
        public int OwnedChildWindows { get; set; }
        public bool ProfileAbsent { get; set; }
        public bool OwnedSyntheticProfile { get; set; }
        public bool DesktopClearExceptOwnedEdgeBars { get; set; }
        public DisplayState Display { get; set; }
    }
    // Evidence for a single narrowly reviewed post-Explorer Search dismissal.
    public sealed class SearchHostRecoveryState
    {
        public bool AfterExplorerRestart { get; set; }
        public bool OutsideCaptureAndInput { get; set; }
        public bool OwnedChild { get; set; }
        public bool ExactSignedSearchHost { get; set; }
        public bool SearchSameSession { get; set; }
        public bool ExpectedForeground { get; set; }
        public bool NoUserInput { get; set; }
        public bool PointerUnchanged { get; set; }
        public bool SearchBackground { get; set; }
        public bool OpenedByThisAttempt { get; set; }
        public int SearchProbeMask { get; set; }
        public int DesktopProbeMask { get; set; }
        public int Attempt { get; set; }
    }

    public static class PhysicalDesktopPolicy
    {
        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        public static void Require(bool good, string code)
        { if (!good) throw new PhysicalGuardException(code); }
        public static bool IsReceiptName(string scenario, string name) => name != null &&
            (Regex.IsMatch(name, @"\A(run-start|metadata|display-[a-f0-9]{32})\.json\z") || scenario == "LiveTheme" &&
                new[] { "live-theme-away.json", "live-theme-restored.json", "live-theme-abort.json" }.Contains(name, StringComparer.Ordinal) ||
                scenario == "InstalledRecovery" && name == "installed-recovery-abort.json" ||
                scenario == "DesktopTransitions" && Regex.IsMatch(name, @"\Adesktop-transitions-(?:(default|combined|recovered)-(away|restored)|abort)\.json\z"));
        public static string PublicWindowClass(string name) => new[] { "#32770", "ApplicationFrameWindow", "Windows.UI.Core.CoreWindow", "Xaml_WindowedPopupClass", "Shell_TrayWnd", "Progman", "WorkerW", "tooltips_class32", "Microsoft.UI.Content.DesktopChildSiteBridge", "Windows.UI.Composition.DesktopWindowContentBridge" }.Contains(name, StringComparer.Ordinal) ? name :
            name?.StartsWith("HwndWrapper[", StringComparison.Ordinal) == true ? "WPF" : name?.StartsWith("Chrome_WidgetWin_", StringComparison.Ordinal) == true ? "Chromium" : "other";
        public static int? PublicScaleChoice(string name)
        {
            if(name==null || name.Length>32) return null;
            var match=Regex.Match(name,@"\A(100|125|150|175|200|225|250|300|350|400|450|500)%(?: \([Rr]ecommended\))?\z");
            return match.Success ? int.Parse(match.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture) : null;
        }
        public static bool Hash(string value, int length) => value != null && Regex.IsMatch(value, "^[a-fA-F0-9]{" + length + "}$");
        public static PhysicalReview ReadReview(string path, string digest)
        {
            Require(Hash(digest, 64), "review-digest-required"); RejectLinks(path);
            Require(File.Exists(path) && new FileInfo(path).Length <= 262144, "review-file");
            byte[] bytes = File.ReadAllBytes(path);
            Require(string.Equals(Convert.ToHexString(SHA256.HashData(bytes)), digest, StringComparison.OrdinalIgnoreCase), "review-digest-mismatch");
            PhysicalReview review;
            try { review = JsonSerializer.Deserialize<PhysicalReview>(bytes, JsonOptions); }
            catch { throw new PhysicalGuardException("review-schema"); }
            ValidateReview(review, DateTimeOffset.UtcNow); review.Digest = digest.ToLowerInvariant(); return review;
        }
        public static void ValidateReview(PhysicalReview review, DateTimeOffset now)
        {
            Require(review != null && review.Schema == 1, "review-schema");
            Require(Guid.TryParseExact(review.RunId, "N", out _), "review-run-id");
            Require(review.ExpiresUtc > now && review.ExpiresUtc <= now.AddDays(1), "review-expiry");
            Require(!string.IsNullOrWhiteSpace(review.MachineName) && !string.IsNullOrWhiteSpace(review.UserSid) && review.SessionId > 0, "review-identity");
            Require(Hash(review.Head, 40) && Hash(review.Tree, 40) && Hash(review.BaseCommit, 40), "review-source");
            Require(review.Scenario == "HorizontalBars" || review.Scenario == "TaskWidgets" || review.Scenario == "VerticalLauncher" || review.Scenario == "KeybindingFeedback" || review.Scenario == "ApplicationRules" || review.Scenario == "LiveTheme" || review.Scenario == "WidgetSdkSample" || review.Scenario == "DesktopIntegrated" || review.Scenario == "DesktopComparison" || review.Scenario == "DesktopTransitions" || review.Scenario == "DesktopWatch" || review.Scenario == "InstalledRecovery", "physical-scenario");
            Require(review.Scenario is not ("DesktopTransitions" or "DesktopWatch" or "InstalledRecovery") || !string.IsNullOrWhiteSpace(review.SyntheticProfileManifest), "physical-profile-manifest-required");
            Require(review.Scenario is "DesktopTransitions" or "DesktopWatch" or "InstalledRecovery" || review.SyntheticProfileManifest == null, "physical-profile-manifest-scenario");
            Require(review.Scenario != "DesktopWatch" || !string.IsNullOrWhiteSpace(review.PwshPath) && Path.IsPathFullyQualified(review.PwshPath) && Hash(review.PwshSha256,64), "physical-watch-powershell-pin");
            Require(review.Scenario == "DesktopWatch" || review.PwshPath == null && review.PwshSha256 == null, "physical-watch-powershell-scenario");
            Require(!review.AllowSearchHostRecovery || review.Scenario == "DesktopTransitions", "physical-search-recovery-scenario");
            var installedPaths=new[]{review.Installer,review.PackageManifest,review.ReleaseManifest,review.Sbom,review.PackageChecksums};
            var installedHashes=new[]{review.InstallerSha256,review.PackageManifestSha256,review.ReleaseManifestSha256,review.SbomSha256,review.PackageChecksumsSha256};
            if(review.Scenario=="InstalledRecovery")
                Require(installedPaths.All(value=>!string.IsNullOrWhiteSpace(value)) && installedHashes.All(value=>Hash(value,64)),"physical-installed-package-pins");
            else Require(!review.AllowPerUserInstallation && installedPaths.All(value=>value==null) && installedHashes.All(value=>value==null),"physical-installation-scenario");
            Require(review.Scale == "Low" || review.Scale == "High", "physical-scale");
            Require(review.TimeoutSeconds >= 60 && review.TimeoutSeconds <= 1200, "physical-timeout");
            Require(review.Files != null && review.Files.Length > 0 && review.Files.Length <= 4096, "review-files");
            Require(review.Files.All(file => file != null && Hash(file.Sha256, 64)) && review.Files.Select(file => file.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() == review.Files.Length, "review-files");
            Require(review.Baseline != null && review.Baseline.Width > 0 && review.Baseline.Height > 0 && review.Baseline.Dpi > 0 && review.Baseline.TextPercent > 0 && review.Baseline.Frequency > 0 && review.Baseline.BitsPerPixel > 0 && review.Baseline.Orientation >= 0 && review.Baseline.Orientation <= 3, "review-baseline");
            if (review.AllowScaleChanges)
            {
                Require(new[] {review.SettingsWindowName,review.SettingsApplyName,review.DisplayScale100Name,review.DisplayScale150Name}.All(value=>!string.IsNullOrWhiteSpace(value)), "review-scale-control-identity");
                ReviewedScaleName(review, DisplayPercent(review.Baseline.Dpi));
            }
            Require(Hash(review.DotnetSha256, 64) && review.SdkVersion != null && Regex.IsMatch(review.SdkVersion, "^10\\.0\\.4[0-9]{2}$"), "review-toolchain");
            foreach (string value in new[] { review.Workspace, review.OutputDirectory, review.ProfileLocalDirectory, review.ProfileRoamingDirectory, review.DotnetPath })
                Require(!string.IsNullOrWhiteSpace(value) && Path.IsPathFullyQualified(value) && !value.StartsWith("\\\\", StringComparison.Ordinal), "review-local-path");
        }
        public static DisplayState Target(string scale) => scale == "Low"
            ? new DisplayState { Width = 1366, Height = 768, Dpi = 96, TextPercent = 100 }
            : scale == "High" ? new DisplayState { Width = 1920, Height = 1080, Dpi = 144, TextPercent = 125 }
            : throw new PhysicalGuardException("physical-scale");
        public static bool SameTarget(DisplayState a, DisplayState b) => a != null && b != null && a.Width == b.Width && a.Height == b.Height && a.Dpi == b.Dpi && a.TextPercent == b.TextPercent;
        public static int DisplayPercent(int dpi)
        {
            double percent=dpi*100d/96;int value=(int)Math.Round(percent);
            Require(Math.Abs(value-percent)<0.001,"physical-scale-percentage");return value;
        }
        public static string ReviewedScaleName(PhysicalReview review,int percent)
        {
            string value=percent==100?review.DisplayScale100Name:percent==125?review.DisplayScale125Name:percent==150?review.DisplayScale150Name:percent==175?review.DisplayScale175Name:percent==200?review.DisplayScale200Name:null;
            Require(!string.IsNullOrWhiteSpace(value),"review-scale-control-identity");return value;
        }
        public static bool AdmitsPairedClosedSettingsFrame(int frameCount,int settingsCoreCount,int otherBlockers)
            => frameCount==1 && settingsCoreCount==1 && otherBlockers==0;
        public static bool SamePhysicalMode(DisplayState a, DisplayState b) => a != null && b != null && a.Width == b.Width && a.Height == b.Height && a.Frequency == b.Frequency && a.BitsPerPixel == b.BitsPerPixel && a.Orientation == b.Orientation;
        public static bool SameDisplay(DisplayState a, DisplayState b) => SameTarget(a, b) && SamePhysicalMode(a,b);
        public static void ValidateConsole(PhysicalReview review, ConsoleState state, bool clean, bool target)
        {
            Require(state != null && state.Windows11 && state.X64 && state.StandardToken, "physical-platform-token");
            Require(string.Equals(state.MachineName, review.MachineName, StringComparison.OrdinalIgnoreCase) && state.UserSid == review.UserSid, "physical-identity");
            Require(state.SessionId == review.SessionId && state.SessionId > 0 && state.SessionId == state.ConsoleSessionId && state.Active && state.Interactive && state.DefaultInputDesktop && !state.Remote, "physical-console");
            Require(state.Monitors == 1, "physical-monitor-count");
            Require(SamePath(state.ProfileLocalDirectory, review.ProfileLocalDirectory) && SamePath(state.ProfileRoamingDirectory, review.ProfileRoamingDirectory), "physical-profile-path");
            RejectLinks(state.ProfileLocalDirectory); RejectLinks(state.ProfileRoamingDirectory);
            if (clean)
                Require(state.Explorer && state.TaskbarVisible && state.TaskbarUnoccluded && state.DesktopUnoccluded && !state.OtherApplication && !state.UnrelatedWindows && state.ProfileAbsent, "physical-clean-state");
            if (target) Require(SameTarget(state.Display, Target(review.Scale)), "physical-target-display");
        }
        public static bool BlocksCleanDesktop(string windowClass, bool verifiedExplorer, bool sameSession, bool visible, bool minimized, bool taskCandidate,
            bool cloaked = false, bool toolWindow = false, bool verifiedTextInputHost = false, int width = 2, int height = 2, bool verifiedOsInfrastructure = false, bool verifiedSettings = false, bool verifiedShellExperienceHost = false, int cloakFlags = 0,
            int left = int.MinValue, int top = int.MinValue)
        {
            if (!sameSession || !visible && !minimized || !visible && !taskCandidate) return false;
            if (toolWindow && !minimized && !taskCandidate && (width <= 0 || height <= 0 || verifiedOsInfrastructure && width <= 1 && height <= 1)) return false;
            // Observed after Explorer renewal on Windows 11: this protected
            // shell host has no usable surface. Preserve the observed 0x0 case
            // at any origin; only the additional DPI-rounded 1x1 case is origin-bound.
            if (verifiedShellExperienceHost && verifiedOsInfrastructure && windowClass == "Windows.UI.Core.CoreWindow" &&
                visible && !minimized && !taskCandidate && cloaked && cloakFlags == 2 &&
                (width == 0 && height == 0 || !toolWindow && left == 0 && top == 0 && width == 1 && height == 1)) return false;
            if (verifiedExplorer && (windowClass == "Progman" || windowClass == "WorkerW" || windowClass == "Shell_TrayWnd")) return false;
            // Only observed, cloaked OS infrastructure is exempt. Cloaking is
            // never a general exemption for apps, minimized windows or tasks.
            if (cloaked && !minimized && !taskCandidate &&
                (verifiedExplorer && (toolWindow && (windowClass == "ThumbnailDeviceHelperWnd" || windowClass == "DummyDWMListenerWindow") || windowClass == "EdgeUiInputTopWndClass") ||
                 verifiedTextInputHost && windowClass == "Windows.UI.Core.CoreWindow" ||
                 verifiedSettings && (windowClass == "Windows.UI.Core.CoreWindow" || windowClass == "ApplicationFrameWindow"))) return false;
            return true;
        }
        public static string WindowBlockerCategory(bool minimized,bool task,bool cloaked,bool possibleSystemSurface)
            => minimized ? "minimized-window" : task ? "visible-task-window" : cloaked ? "cloaked-unverified-frame" : possibleSystemSurface ? "unverified-system-class" : "visible-user-window";
        public static bool TaskbarTooltipGeometry(DisplayState display, int[] popup, int[] taskbar)
        {
            if(display==null || display.Dpi<=0 || popup?.Length!=4 || taskbar?.Length!=4) return false;
            double scale=display.Dpi/96d, width=popup[2]-popup[0], height=popup[3]-popup[1], gap=taskbar[1]-popup[3];
            return taskbar[0]==0 && taskbar[2]==display.Width && taskbar[3]==display.Height && taskbar[1]>0 &&
                taskbar[3]-taskbar[1]>=24*scale && taskbar[3]-taskbar[1]<=96*scale &&
                popup[0]>=0 && popup[2]<=display.Width && popup[1]>0 &&
                width>=32*scale && width<=80*scale && height>=24*scale && height<=56*scale && gap>=0 && gap<=8*scale;
        }
        public static bool CanRecoverTaskbarTooltip(PhysicalReview review, ConsoleState state, bool verifiedExplorer,
            bool expectedExplorerForeground, string windowClass, bool visible, bool minimized, bool task, bool tool, int cloak,
            int[] popup, int[] taskbar)
        {
            if(review?.AllowTaskbarTooltipHoverRecovery!=true || state==null) return false;
            try { ValidateConsole(review,state,false,false); } catch(PhysicalGuardException) { return false; }
            return state.Explorer && state.TaskbarVisible && state.TaskbarUnoccluded && state.DesktopUnoccluded && state.ProfileAbsent &&
                !state.OtherApplication && state.UnrelatedWindows && (state.UnrelatedWindowCount==1 && state.BlockerCategories.Count==1 ||
                    state.VerifiedClosedSettingsPair && state.UnrelatedWindowCount==2 && state.BlockerCategories.Count==2 &&
                    state.BlockerCategories.TryGetValue("cloaked-unverified-frame",out int frames) && frames==1) &&
                state.BlockerCategories.TryGetValue("visible-user-window",out int count) && count==1 &&
                verifiedExplorer && expectedExplorerForeground && windowClass=="Xaml_WindowedPopupClass" && visible &&
                !minimized && !task && !tool && cloak==0 && TaskbarTooltipGeometry(state.Display,popup,taskbar);
        }
        // Separate installed route. The absence-based route above is unchanged.
        public static bool CanRecoverInstalledTaskbarTooltip(PhysicalReview review,ConsoleState state,bool stoppedExitOrPrelaunch,bool ownedProfileVerified,
            bool verifiedExplorer,bool expectedExplorerForeground,string windowClass,bool visible,bool minimized,bool task,bool tool,int cloak,int[] popup,int[] taskbar)
        {
            if(review?.Scenario!="InstalledRecovery" || !review.AllowPerUserInstallation || !review.AllowTaskbarTooltipHoverRecovery ||
                !stoppedExitOrPrelaunch || !ownedProfileVerified || state==null || state.BlockerCategories==null)return false;
            try{ValidateConsole(review,state,false,true);}catch(PhysicalGuardException){return false;}
            return state.Explorer && state.TaskbarVisible && state.TaskbarUnoccluded && state.DesktopUnoccluded && !state.ProfileAbsent && state.OwnedSyntheticProfile &&
                !state.OtherApplication && state.UnrelatedWindows && state.OmittedBlockerDetails==0 && state.BlockerDetails?.Count==1 &&
                state.PointerObservationAvailable && (state.UnrelatedWindowCount==1 && state.BlockerCategories.Count==1 ||
                    state.VerifiedClosedSettingsPair && state.UnrelatedWindowCount==2 && state.BlockerCategories.Count==2 &&
                    state.BlockerCategories.TryGetValue("cloaked-unverified-frame",out int frames) && frames==1) &&
                state.BlockerCategories.TryGetValue("visible-user-window",out int count) && count==1 &&
                verifiedExplorer && expectedExplorerForeground && windowClass=="Xaml_WindowedPopupClass" && visible &&
                !minimized && !task && !tool && cloak==0 && TaskbarTooltipGeometry(state.Display,popup,taskbar);
        }

        public static bool SamePath(string a, string b) => !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b) && string.Equals(Path.GetFullPath(a).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(b).TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
        public static string Within(string root, string relative)
        {
            Require(!string.IsNullOrWhiteSpace(relative) && !Path.IsPathRooted(relative), "review-relative-path");
            string path = Path.GetFullPath(Path.Combine(root, relative));
            Require(path.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "review-path-escape");
            RejectLinks(path); return path;
        }
        public static void RejectLinks(string path)
        {
            for (string current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            {
                Require(new FileInfo(current).LinkTarget == null && new DirectoryInfo(current).LinkTarget == null, "physical-linked-path");
                Require(!(File.Exists(current) || Directory.Exists(current)) || (File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "physical-linked-path");
            }
        }
        private static string Command(PhysicalReview review, string executable, params string[] args)
        {
            var start = new ProcessStartInfo(executable) { WorkingDirectory = review.Workspace, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            start.Environment.Remove("GIT_INDEX_FILE");
            foreach (string arg in args) start.ArgumentList.Add(arg);
            using (var process = Process.Start(start))
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();
                if (!Task.WhenAll(new Task[] { output, error, process.WaitForExitAsync() }).Wait(30000))
                {
                    // This is the exact child we started, never a process tree.
                    try { process.Kill(); process.WaitForExit(2000); } catch { }
                    throw new PhysicalGuardException("physical-source-command-timeout");
                }
                Require(process.ExitCode == 0, "physical-source-command"); return output.GetAwaiter().GetResult().Trim();
            }
        }
        private static string Git(PhysicalReview review, params string[] args) => Command(review, "git", new[] { "-C", review.Workspace }.Concat(args).ToArray());
        public static void ValidateSourceAndFiles(PhysicalReview review)
        {
            RejectLinks(review.Workspace);
            Require(SamePath(Git(review, "rev-parse", "--show-toplevel"), review.Workspace), "physical-checkout-root");
            Require(Git(review, "rev-parse", "HEAD") == review.Head && Git(review, "rev-parse", "HEAD^{tree}") == review.Tree, "physical-source-identity");
            Git(review, "merge-base", "--is-ancestor", review.BaseCommit, "HEAD");
            Require(Git(review, "status", "--porcelain", "--untracked-files=normal").Length == 0, "physical-dirty-source");
            var expected = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in review.Files)
            {
                string path = Within(review.Workspace, file.Path);
                Require(File.Exists(path) && !expected.ContainsKey(path), "physical-reviewed-file");
                using (var stream = File.OpenRead(path))
                    Require(string.Equals(Convert.ToHexString(SHA256.HashData(stream)), file.Sha256, StringComparison.OrdinalIgnoreCase), "physical-file-digest");
                expected.Add(path, file.Sha256);
            }
            foreach (string relative in new[] { "scripts/PhysicalDesktop.ps1", "scripts/PhysicalDisplay.ps1", "scripts/PhysicalDesktop.Common.psm1", "scripts/PhysicalScale.Common.psm1", "scripts/PhysicalDesktop.Contract.cs", "scripts/PhysicalDesktop.Native.cs", "scripts/HostedDesktop.Native.cs", review.Host })
                Require(expected.ContainsKey(Within(review.Workspace, relative)), "physical-required-file");
            if(review.Scenario=="InstalledRecovery")
            {
                string[] paths={review.Installer,review.PackageManifest,review.ReleaseManifest,review.Sbom,review.PackageChecksums};
                string[] hashes={review.InstallerSha256,review.PackageManifestSha256,review.ReleaseManifestSha256,review.SbomSha256,review.PackageChecksumsSha256};
                for(int i=0;i<paths.Length;i++)Require(expected.TryGetValue(Within(review.Workspace,paths[i]),out var hash) && string.Equals(hash,hashes[i],StringComparison.OrdinalIgnoreCase),"physical-installed-artifact-pin");
                Require(expected.ContainsKey(Within(review.Workspace,"scripts/PhysicalInstalled.Contract.cs")),"physical-installed-contract-pin");
            }
            if (review.SyntheticProfileManifest != null)
                Require(expected.ContainsKey(Within(review.Workspace, review.SyntheticProfileManifest)), "physical-profile-manifest-pin");
            string host = Within(review.Workspace, review.Host), binaries = Within(review.Workspace, review.Binaries);
            if (review.Scenario == "WidgetSdkSample")
                foreach (string leaf in new[] { "PlanB.SampleWidget.dll", "widget.json" })
                    Require(expected.ContainsKey(Path.Combine(Path.GetDirectoryName(host), "sdk-sample", leaf)), "physical-required-sample-file");
            Require(Path.GetFileName(host) == "CairoDesktop.ComponentHost.dll" && File.Exists(Path.Combine(binaries, "CairoDesktop.dll")), "physical-reviewed-host");
            foreach (string directory in new[] { Path.GetDirectoryName(host), binaries })
            {
                var pending = new Stack<string>(); pending.Push(directory);
                while (pending.Count > 0)
                    foreach (string entry in Directory.EnumerateFileSystemEntries(pending.Pop()))
                    {
                        // Inspect the directory itself before any traversal.
                        RejectLinks(entry);
                        if (Directory.Exists(entry)) pending.Push(entry);
                        else Require(expected.ContainsKey(Path.GetFullPath(entry)), "physical-unreviewed-binary");
                    }
            }
            string allowed = Path.Combine(review.Workspace, "artifacts", "physical-desktop", review.RunId);
            Require(SamePath(allowed, review.OutputDirectory), "physical-output-path"); RejectLinks(allowed);
            RejectLinks(review.DotnetPath);
            using (var stream = File.OpenRead(review.DotnetPath))
                Require(string.Equals(Convert.ToHexString(SHA256.HashData(stream)), review.DotnetSha256, StringComparison.OrdinalIgnoreCase), "physical-toolchain-digest");
            Require(Command(review, review.DotnetPath, "--version") == review.SdkVersion, "physical-sdk-version");
            if (review.Scenario == "DesktopWatch")
            {
                RejectLinks(review.PwshPath);
                Require(Path.GetFileName(review.PwshPath).Equals("pwsh.exe",StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(review.PwshPath))),review.PwshSha256,StringComparison.OrdinalIgnoreCase),"physical-watch-powershell-digest");
            }
        }

        public static void ValidateLiveConsole(PhysicalReview review, ConsoleState state)
        {
            if (review.Scenario == "LiveTheme") { ValidateConsole(review, state, true, false); return; }
            Require(review.Scenario == "DesktopTransitions", "physical-live-scenario");
            ValidateConsole(review, state, false, false);
            Require(state.Explorer && state.TaskbarVisible && state.TaskbarUnoccluded && (state.DesktopUnoccluded || state.DesktopClearExceptOwnedEdgeBars) &&
                !state.OtherApplication && !state.UnrelatedWindows && !state.ProfileAbsent && state.OwnedSyntheticProfile, "physical-owned-live-clean-state");
        }

        private static bool SearchRecoveryCommon(PhysicalReview review, ConsoleState state, SearchHostRecoveryState proof)
        {
            if(review?.AllowSearchHostRecovery!=true || review.Scenario!="DesktopTransitions" || state==null || proof==null) return false;
            try { ValidateReview(review,DateTimeOffset.UtcNow);ValidateConsole(review,state,false,false); } catch(PhysicalGuardException) { return false; }
            return state.Explorer && state.TaskbarVisible && state.TaskbarUnoccluded && !state.OtherApplication && !state.UnrelatedWindows && state.UnrelatedWindowCount==0 && state.BlockerCategories?.Count==0 &&
                !state.ProfileAbsent && state.OwnedSyntheticProfile && state.OwnedChildWindows>0 &&
                proof.AfterExplorerRestart && proof.OutsideCaptureAndInput && proof.OwnedChild && proof.ExactSignedSearchHost &&
                proof.SearchSameSession && proof.ExpectedForeground && proof.NoUserInput && proof.PointerUnchanged;
        }
        public static bool CanRecoverSearchHost(PhysicalReview review,ConsoleState state,SearchHostRecoveryState proof) =>
            SearchRecoveryCommon(review,state,proof) && !state.DesktopUnoccluded && !state.DesktopClearExceptOwnedEdgeBars &&
            proof.SearchBackground && !proof.OpenedByThisAttempt && proof.Attempt==0 &&
            proof.SearchProbeMask==0x38 && proof.DesktopProbeMask==0x1c7;
        public static bool CanCloseRecoveredSearchHost(PhysicalReview review,ConsoleState state,SearchHostRecoveryState proof) =>
            SearchRecoveryCommon(review,state,proof) && !proof.SearchBackground && proof.OpenedByThisAttempt && proof.Attempt==1;

        public static bool WatchConsoleMembers(int watcherPid, int appPid, int callerPid, int[] members) =>
            watcherPid > 0 && appPid > 0 && callerPid > 0 && watcherPid != appPid && watcherPid != callerPid && appPid != callerPid &&
            members != null && members.Length is >= 1 and <= 2 && members.Distinct().Count() == members.Length &&
            members.Contains(watcherPid) && members.All(pid => pid == watcherPid || pid == appPid);
    }

    public sealed class ProfileSeedFile
    {
        public string Area { get; set; }
        public string Path { get; set; }
        public string Content { get; set; }
    }
    public sealed class ProfileSeed
    {
        public int Schema { get; set; }
        public string Scenario { get; set; }
        public ProfileSeedFile[] Files { get; set; }
    }
    public static class PhysicalOwnedProfile
    {
        private const string Marker = "physical-desktop-owner.json";
        public static ProfileSeed ReadSeed(PhysicalReview review)
        {
            PhysicalDesktopPolicy.Require(review.Scenario is "DesktopTransitions" or "DesktopWatch" or "InstalledRecovery", "physical-owned-profile-scenario");
            string path = PhysicalDesktopPolicy.Within(review.Workspace, review.SyntheticProfileManifest);
            var pin = review.Files.SingleOrDefault(f => PhysicalDesktopPolicy.SamePath(PhysicalDesktopPolicy.Within(review.Workspace, f.Path), path));
            PhysicalDesktopPolicy.Require(pin != null && File.Exists(path) && new FileInfo(path).Length < 65536 &&
                string.Equals(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), pin.Sha256, StringComparison.OrdinalIgnoreCase), "physical-profile-seed-pin");
            var seed = JsonSerializer.Deserialize<ProfileSeed>(File.ReadAllBytes(path), new JsonSerializerOptions {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow });
            PhysicalDesktopPolicy.Require(seed?.Schema == 1 && seed.Scenario == review.Scenario && seed.Files?.Length is >= 3 and <= 16, "physical-profile-seed-schema");
            PhysicalDesktopPolicy.Require(seed.Files.All(f => f != null && f.Area is "local" or "roaming" && f.Content != null && f.Content.Length < 32768) &&
                seed.Files.Select(f => f.Area + "/" + f.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() == seed.Files.Length, "physical-profile-seed-files");
            foreach (var file in seed.Files) FilePath(review, file);
            return seed;
        }
        private static string FilePath(PhysicalReview review, ProfileSeedFile file) => PhysicalDesktopPolicy.Within(
            file.Area == "local" ? review.ProfileLocalDirectory : review.ProfileRoamingDirectory, file.Path);
        public static void Create(PhysicalReview review)
        {
            PhysicalDesktopPolicy.Require(review.Scenario!="InstalledRecovery" || review.AllowPerUserInstallation,"physical-installation-not-authorized");
            var seed = ReadSeed(review);
            foreach (string root in new[] { review.ProfileLocalDirectory, review.ProfileRoamingDirectory })
            {
                PhysicalDesktopPolicy.RejectLinks(root);
                PhysicalDesktopPolicy.Require(!Directory.Exists(root) && !File.Exists(root), "physical-owned-profile-preexists");
            }
            // Rollback remembers only entries this invocation created.
            var createdDirectories=new List<string>();var createdFiles=new List<string>();
            void EnsureDirectory(string path)
            {
                if(createdDirectories.Contains(path,StringComparer.OrdinalIgnoreCase))return;
                string root=path.StartsWith(review.ProfileLocalDirectory,StringComparison.OrdinalIgnoreCase)?review.ProfileLocalDirectory:review.ProfileRoamingDirectory;
                if(!PhysicalDesktopPolicy.SamePath(path,root))EnsureDirectory(System.IO.Path.GetDirectoryName(path));
                PhysicalDesktopPolicy.RejectLinks(path);PhysicalDesktopPolicy.Require(!Directory.Exists(path)&&!File.Exists(path),"physical-owned-profile-raced-entry");
                Directory.CreateDirectory(path);createdDirectories.Add(path);
            }
            try
            {
                EnsureDirectory(review.ProfileLocalDirectory);EnsureDirectory(review.ProfileRoamingDirectory);
                foreach(var file in seed.Files)
                {
                    string path=FilePath(review,file);EnsureDirectory(System.IO.Path.GetDirectoryName(path));
                    using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);createdFiles.Add(path);stream.Write(System.Text.Encoding.UTF8.GetBytes(file.Content));
                }
                Mark(review);
            }
            catch
            {
                foreach(string path in createdFiles){PhysicalDesktopPolicy.RejectLinks(path);File.Delete(path);}
                foreach(string directory in createdDirectories.OrderByDescending(x=>x.Length)){PhysicalDesktopPolicy.RejectLinks(directory);Directory.Delete(directory,false);}
                throw;
            }
        }

        public static void Mark(PhysicalReview review)
        {
            var seed = ReadSeed(review);
            foreach (var file in seed.Files)
                PhysicalDesktopPolicy.Require(File.ReadAllBytes(FilePath(review, file)).SequenceEqual(System.Text.Encoding.UTF8.GetBytes(file.Content)), "physical-profile-seed-content");
            using var self = Process.GetCurrentProcess();
            string marker = System.IO.Path.Combine(review.ProfileLocalDirectory, Marker); PhysicalDesktopPolicy.RejectLinks(marker);
            using var stream = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            JsonSerializer.Serialize(stream, new { reviewDigest = review.Digest, review.RunId, pid = self.Id, startTicksUtc = self.StartTime.ToUniversalTime().Ticks });
        }
        // Caller first proves every owned writer is stopped. No recursive
        // deletion: a new or unknown directory/file prevents root removal.
        public static void DeleteVerified(PhysicalReview review,int ownerPid,long startTicksUtc,bool allowGenerated=false)
        {
            var files=new List<string>();var directories=new List<string>();
            Inspect(review,ownerPid,startTicksUtc,allowGenerated,files,directories);
            // Delete only the inspected snapshot. A subsequently added entry
            // makes nonrecursive directory removal fail and remains untouched.
            foreach(string path in files){PhysicalDesktopPolicy.RejectLinks(path);File.Delete(path);}
            foreach(string directory in directories.OrderByDescending(x=>x.Length)){PhysicalDesktopPolicy.RejectLinks(directory);Directory.Delete(directory,false);}
        }
        public static bool Verify(PhysicalReview review,int ownerPid,long startTicksUtc,bool allowGenerated=false) => Inspect(review,ownerPid,startTicksUtc,allowGenerated,null,null);
        private static bool Inspect(PhysicalReview review,int ownerPid,long startTicksUtc,bool allowGenerated,List<string> verifiedFiles,List<string> verifiedDirectories)
        {
            var seed = ReadSeed(review); string marker = System.IO.Path.Combine(review.ProfileLocalDirectory, Marker); PhysicalDesktopPolicy.RejectLinks(marker);
            PhysicalDesktopPolicy.Require(File.Exists(marker) && new FileInfo(marker).Length < 2048, "physical-profile-owner-marker");
            using var document = JsonDocument.Parse(File.ReadAllBytes(marker)); var root = document.RootElement;
            PhysicalDesktopPolicy.Require(root.GetProperty("reviewDigest").GetString() == review.Digest && root.GetProperty("RunId").GetString() == review.RunId &&
                root.GetProperty("pid").GetInt32() == ownerPid && root.GetProperty("startTicksUtc").GetInt64() == startTicksUtc, "physical-profile-owner-identity");
            var expected = seed.Files.ToDictionary(f => FilePath(review, f), f => f, StringComparer.OrdinalIgnoreCase);
            var allowedDirectories=new HashSet<string>(StringComparer.OrdinalIgnoreCase){review.ProfileLocalDirectory,review.ProfileRoamingDirectory};
            foreach(string path in expected.Keys)
                for(string parent=System.IO.Path.GetDirectoryName(path);parent!=null && !allowedDirectories.Contains(parent);parent=System.IO.Path.GetDirectoryName(parent))allowedDirectories.Add(parent);
            if(review.Scenario=="DesktopTransitions")allowedDirectories.Add(System.IO.Path.Combine(review.ProfileRoamingDirectory,"config"));
            if(allowGenerated && review.Scenario=="DesktopWatch")allowedDirectories.Add(System.IO.Path.Combine(review.ProfileLocalDirectory,"Logs"));
            foreach (string directory in new[] { review.ProfileLocalDirectory, review.ProfileRoamingDirectory })
            {
                PhysicalDesktopPolicy.RejectLinks(directory);
                var pending = new Stack<string>(); pending.Push(directory);
                while(pending.Count>0)
                {
                    string current=pending.Pop();verifiedDirectories?.Add(current);
                    foreach(string path in Directory.EnumerateFileSystemEntries(current))
                    {
                    PhysicalDesktopPolicy.RejectLinks(path);
                    if(Directory.Exists(path)){PhysicalDesktopPolicy.Require(allowedDirectories.Contains(path),"physical-profile-unexpected-directory");pending.Push(path);continue;}
                    verifiedFiles?.Add(path);
                    if (PhysicalDesktopPolicy.SamePath(path, marker)) continue;
                    if (expected.Remove(path, out var file))
                    {
                        byte[] bytes=File.ReadAllBytes(path);
                        bool allowedConfig=allowGenerated && review.Scenario=="DesktopWatch" && file.Area=="roaming" && file.Path=="config/desktop.toml" &&
                            bytes.SequenceEqual(System.Text.Encoding.UTF8.GetBytes("schema=1\nclock.format='HH:mm:ss'\n"));
                        PhysicalDesktopPolicy.Require(bytes.SequenceEqual(System.Text.Encoding.UTF8.GetBytes(file.Content)) || allowedConfig, "physical-profile-seed-changed"); continue;
                    }
                    bool transitionConfig=review.Scenario=="DesktopTransitions" && PhysicalDesktopPolicy.SamePath(System.IO.Path.GetDirectoryName(path),System.IO.Path.Combine(review.ProfileRoamingDirectory,"config")) &&
                        (System.IO.Path.GetFileName(path)=="aliases.toml" && File.ReadAllText(path)=="schema=1\n[aliases.aumid]\n'PlanB.Integrated_abc!Draw'='Draw'\n" ||
                         System.IO.Path.GetFileName(path)=="rules.toml" && File.ReadAllText(path)=="schema=1\n[[rules]]\nmatch.aumid=['PlanB.Integrated_abc!Draw']\ngroup='制作'\npreviews=false\n" ||
                         System.IO.Path.GetFileName(path)=="desktop.toml" && new[]{"schema=1\n[[bar]]\nid='integrated'\nreplaces=['menubar','taskbar']\nsize=48\nleft=['programs','quicklaunch']\ncenter=['windows']\nright=['clock','task-list']\n","schema=1\n[[bar]]\nsize='invalid'\n"}.Contains(File.ReadAllText(path),StringComparer.Ordinal));
                    if(transitionConfig)continue;
                    bool generated = allowGenerated && review.Scenario == "DesktopWatch" && new FileInfo(path).Length <= 4 * 1024 * 1024 &&
                        (PhysicalDesktopPolicy.SamePath(System.IO.Path.GetDirectoryName(path), System.IO.Path.Combine(review.ProfileLocalDirectory, "Logs")) && System.IO.Path.GetExtension(path) == ".log" ||
                        PhysicalDesktopPolicy.SamePath(System.IO.Path.GetDirectoryName(path), review.ProfileLocalDirectory) && new[] { "lifecycle.jsonl", "lifecycle.jsonl.previous", "recovery-state.json", "recovery-state.json.tmp" }.Contains(System.IO.Path.GetFileName(path), StringComparer.Ordinal));
                    PhysicalDesktopPolicy.Require(generated, "physical-profile-unexpected-file");
                    }
                }
            }
            PhysicalDesktopPolicy.Require(expected.Count == 0, "physical-profile-seed-missing"); return true;
        }
    }
}
