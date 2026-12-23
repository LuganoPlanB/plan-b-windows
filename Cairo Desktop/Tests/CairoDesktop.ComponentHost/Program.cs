using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CairoDesktop.Testing
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try
            {
                var options = new Dictionary<string, string>(StringComparer.Ordinal);
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "--reviewed") { options.Add("reviewed", "true"); continue; }
                    if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 == args.Length) throw new InvalidOperationException("Arguments");
                    options.Add(args[i++].Substring(2), args[i]);
                }
                if (!options.ContainsKey("load-mode")) options.Add("load-mode", "cold");
                if (options.ContainsKey("physical-review")) PhysicalDesktopAuthorization.Guard(options);
                else Guard(options);
                string binaries = Path.GetFullPath(options["binary-directory"]);
                AssemblyLoadContext.Default.Resolving += (context, name) =>
                {
                    string path = Path.Combine(binaries, name.Name + ".dll");
                    return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
                };
                return Launch(options);
            }
            catch (Exception error)
            {
                if (error is Physical.PhysicalGuardException)
                { Console.Error.WriteLine("Physical host refused: " + error.Message); return 1; }
                Console.Error.WriteLine("Component host refused or failed: " + error.GetType().FullName + " " + error.HResult);
                return 1;
            }
        }

        private static void Guard(Dictionary<string, string> options)
        {
            string Env(string name) => Environment.GetEnvironmentVariable(name) ?? "";
            if (!options.ContainsKey("reviewed") || RuntimeInformation.ProcessArchitecture != Architecture.X64 || !OperatingSystem.IsWindows() ||
                Env("GITHUB_ACTIONS") != "true" || Env("RUNNER_ENVIRONMENT") != "github-hosted" || Env("RUNNER_OS") != "Windows" || Env("RUNNER_ARCH") != "X64" || Env("ImageOS") != "win22" || Env("GITHUB_EVENT_NAME") != "pull_request") throw new InvalidOperationException("Hosted Windows AMD64 guard");
            string repo = options["trusted-repository"], head = options["reviewed-head"];
            bool names = options["component"] is "TaskbarNames" or "ProgramsRecovery" or "LauncherNames" or "TraySettingsNames" or "TaskInteractions" or "SettingsLiveReload" or "AliasRefresh" or "AliasEditor" or "MenuComposition" or "MenuExtrasHost" or "NavigationWidgets" or "TaskWidgets" or "HorizontalBars";
            if ((options["component"] != "DesktopIcons" && options["component"] != "StacksScroller" && options["component"] != "SettingsUpdates" && !names) || (options["variant"] != "before" && options["variant"] != "after") || ((options["component"] == "SettingsUpdates" || names) && options["variant"] != "after")) throw new InvalidOperationException("Scenario selection");
            if (options["resolution"] != "1366x768" && options["resolution"] != "1920x1080") throw new InvalidOperationException("Resolution selection");
            if (options["load-mode"] != "cold" && options["load-mode"] != "stable") throw new InvalidOperationException("Load mode");
            if (options["component"] == "SettingsUpdates" && options["load-mode"] != "cold") throw new InvalidOperationException("Settings load mode");
            if (names && options["load-mode"] != "cold") throw new InvalidOperationException("Task names load mode");
            if (!Regex.IsMatch(head, "^[a-fA-F0-9]{40}$") || repo != Env("GITHUB_REPOSITORY")) throw new InvalidOperationException("Reviewed head");
            using var payload = JsonDocument.Parse(File.ReadAllText(Env("GITHUB_EVENT_PATH")));
            var pr = payload.RootElement.GetProperty("pull_request");
            if (!pr.GetProperty("draft").GetBoolean() || pr.GetProperty("number").GetInt32().ToString() != options["approved-pr"] ||
                pr.GetProperty("head").GetProperty("repo").GetProperty("full_name").GetString() != repo || pr.GetProperty("base").GetProperty("repo").GetProperty("full_name").GetString() != repo ||
                pr.GetProperty("head").GetProperty("ref").GetString() != options["approved-head-ref"] || pr.GetProperty("base").GetProperty("ref").GetString() != options["approved-base-ref"] || pr.GetProperty("head").GetProperty("sha").GetString() != head) throw new InvalidOperationException("Approved PR");
            var start = new ProcessStartInfo("git") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string value in new[] { "-C", Env("GITHUB_WORKSPACE"), "rev-parse", "HEAD" }) start.ArgumentList.Add(value);
            using var git = Process.Start(start);
            string actual = git.StandardOutput.ReadToEnd().Trim();
            git.WaitForExit();
            if (git.ExitCode != 0 || actual != head) throw new InvalidOperationException("Pinned checkout");
            if (names) VerifyTaskSource(options["reviewed-source-tree"]);
            string output = Path.GetFullPath(options["output-directory"]);
            string allowed = Path.Combine(Path.GetFullPath(Env("GITHUB_WORKSPACE")), "artifacts", "hosted-desktop") + Path.DirectorySeparatorChar;
            if (!output.StartsWith(allowed, StringComparison.OrdinalIgnoreCase) || Directory.Exists(output) || File.Exists(output)) throw new InvalidOperationException("Fresh output");
            string binaries = Path.GetFullPath(options["binary-directory"]);
            bool inWorkspace = binaries.StartsWith(Path.GetFullPath(Env("GITHUB_WORKSPACE")) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            bool inTemp = binaries.StartsWith(Path.GetFullPath(Env("RUNNER_TEMP")) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            if ((!inWorkspace && !inTemp) || !File.Exists(Path.Combine(binaries, "CairoDesktop.dll"))) throw new InvalidOperationException("Reviewed binary directory");
            foreach (string path in new[] { output, binaries })
                for (string ancestor = path; !string.IsNullOrEmpty(ancestor); ancestor = Path.GetDirectoryName(ancestor))
                    if ((Directory.Exists(ancestor) || File.Exists(ancestor)) && (File.GetAttributes(ancestor) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Linked path");
            AliasEditorScenario.GuardRestart(options);
        }

        private static void VerifyTaskSource(string expected)
        {
            if (!Regex.IsMatch(expected, "^[a-f0-9]{40}$")) throw new InvalidOperationException("Reviewed source tree");
            string index = Path.Combine(Environment.GetEnvironmentVariable("RUNNER_TEMP"), "TaskNamesSource-" + Guid.NewGuid().ToString("N") + ".index");
            try
            {
                Git(false, "diff", "--quiet", "HEAD");
                if (Git(false, "status", "--porcelain", "--untracked-files=normal").Length != 0) throw new InvalidOperationException("Unreviewed working tree");
                Git(true, "read-tree", "HEAD");
                Git(true, "update-index", "--force-remove", ".github/workflows/taskbar-names-verify.yml");
                if (Git(true, "write-tree") != expected) throw new InvalidOperationException("Unreviewed source tree");
            }
            finally { if (File.Exists(index)) File.Delete(index); }
            string Git(bool isolated, params string[] args)
            {
                var start = new ProcessStartInfo("git") { UseShellExecute = false, RedirectStandardOutput = true };
                if (isolated) start.Environment["GIT_INDEX_FILE"] = index;
                else start.Environment.Remove("GIT_INDEX_FILE");
                start.ArgumentList.Add("-C"); start.ArgumentList.Add(Environment.GetEnvironmentVariable("GITHUB_WORKSPACE"));
                foreach (string value in args) start.ArgumentList.Add(value);
                using var process = Process.Start(start);
                string result = process.StandardOutput.ReadToEnd().Trim(); process.WaitForExit();
                if (process.ExitCode != 0) throw new InvalidOperationException("Source tree inspection");
                return result;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Launch(Dictionary<string, string> options)
        {
            if (File.Exists(ProfileSettingsPath())) throw new InvalidOperationException("Existing application profile");
            return options["component"] == "InstalledRecovery" ? InstalledRecoveryScenario.Run(options) :
                options["component"] == "DesktopWatch" ? DesktopWatchScenario.Run(options) :
                options["component"] == "DesktopTransitions" ? DesktopIntegratedScenario.Run(options) :
                options["component"] == "DesktopComparison" ? DesktopComparisonWorkload.RunPhysical(options) :
                options["component"] == "DesktopIntegrated" ? DesktopIntegratedScenario.Run(options) :
                options["component"] == "WidgetSdkSample" ? WidgetSdkSampleScenario.Run(options) :
                options["component"] == "LiveTheme" ? LiveThemeScenario.Run(options) :
                options["component"] == "ApplicationRules" ? ApplicationRulesScenario.Run(options) :
                options["component"] == "KeybindingFeedback" ? KeybindingFeedbackScenario.Run(options) :
                options["component"] == "VerticalLauncher" ? VerticalLauncherScenario.Run(options) :
                options["component"] == "HorizontalBars" ? HorizontalBarsScenario.Run(options) :
                options["component"] == "TaskWidgets" ? TaskWidgetsScenario.Run(options) :
                options["component"] == "NavigationWidgets" ? NavigationWidgetsScenario.Run(options) :
                options["component"] == "MenuExtrasHost" ? MenuExtrasHostScenario.Run(options) :
                options["component"] == "MenuComposition" ? MenuCompositionScenario.Run(options) :
                options["component"] == "SettingsUpdates" ? SettingsUpdateScenario.Run(options) :
                options["component"] == "AliasEditor" ? AliasEditorScenario.Run(options) :
                options["component"] == "AliasRefresh" ? AliasRefreshScenario.Run(options) :
                options["component"] == "SettingsLiveReload" ? SettingsLiveReloadScenario.Run(options) :
                options["component"] == "TaskInteractions" ? TaskInteractionsScenario.Run(options) :
                options["component"] == "TaskbarNames" ? TaskbarNamesScenario.Run(options) :
                options["component"] == "ProgramsRecovery" ? ProgramsRecoveryScenario.Run(options) :
                options["component"] == "LauncherNames" ? LauncherNamesScenario.Run(options) :
                options["component"] == "TraySettingsNames" ? TraySettingsNamesScenario.Run(options) : ComponentScenario.Run(options);
        }

        // Historical comparison binaries predate the development identity.
        internal static string ProfileSettingsPath()
        {
            var identity = Assembly.Load("CairoDesktop.Common").GetType("CairoDesktop.Common.ApplicationIdentity");
            if (identity == null) return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cairo Desktop", "settings.json");
            var profile = identity.GetProperty("Profile").GetValue(null);
            return (string)profile.GetType().GetProperty("SettingsFile").GetValue(profile);
        }
    }

    // Error messages, source URIs, paths and full stacks may contain arbitrary
    // content. Retain only bounded typed structure and known method names.
    internal static class ComponentFailure
    {
        internal static object Describe(Exception error)
        {
            var chain = new List<object>();
            var allowed = new HashSet<string>(StringComparer.Ordinal)
            {
                "InitializeComponent", "Connect", "_CreateDelegate", "CreateDelegate", "Load", "LoadBaml",
                "FindResource", "Convert", "Attach", "AttachInput", "TaskButton", "TaskActionButton",
                ".ctor", "OnInitialized", "SetValue", "ProvideValue", "Run", "Invoke"
            };
            int depth = 0;
            for (var current = error; current != null && depth < 8; current = current.InnerException, depth++)
            {
                var methods = new List<string>();
                foreach (var frame in new StackTrace(current, false).GetFrames() ?? Array.Empty<StackFrame>())
                {
                    string name = frame.GetMethod()?.Name;
                    if (name != null && allowed.Contains(name) && !methods.Contains(name)) methods.Add(name);
                    if (methods.Count >= 12) break;
                }
                var xaml = current as System.Windows.Markup.XamlParseException;
                chain.Add(new { type = current.GetType().FullName, current.HResult,
                    line = xaml?.LineNumber, position = xaml?.LinePosition, methods });
            }
            return new { chain, truncated = depth == 8 };
        }
    }
}
