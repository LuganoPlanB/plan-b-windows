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
        public string Scale { get; set; }
        public int TimeoutSeconds { get; set; }
        public bool AllowResolutionChanges { get; set; }
        public bool AllowScaleChanges { get; set; }
        public bool AllowTaskbarTooltipHoverRecovery { get; set; }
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
        public DisplayState Display { get; set; }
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
                new[] { "live-theme-away.json", "live-theme-restored.json", "live-theme-abort.json" }.Contains(name, StringComparer.Ordinal));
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
            Require(review.Scenario == "HorizontalBars" || review.Scenario == "TaskWidgets" || review.Scenario == "VerticalLauncher" || review.Scenario == "KeybindingFeedback" || review.Scenario == "ApplicationRules" || review.Scenario == "LiveTheme" || review.Scenario == "WidgetSdkSample", "physical-scenario");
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
        }
    }
}
