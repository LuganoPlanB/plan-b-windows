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
                Guard(options);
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
            if ((options["component"] != "DesktopIcons" && options["component"] != "StacksScroller" && options["component"] != "SettingsUpdates") || (options["variant"] != "before" && options["variant"] != "after") || (options["component"] == "SettingsUpdates" && options["variant"] != "after")) throw new InvalidOperationException("Scenario selection");
            if (options["resolution"] != "1366x768" && options["resolution"] != "1920x1080") throw new InvalidOperationException("Resolution selection");
            if (options["load-mode"] != "cold" && options["load-mode"] != "stable") throw new InvalidOperationException("Load mode");
            if (options["component"] == "SettingsUpdates" && options["load-mode"] != "cold") throw new InvalidOperationException("Settings load mode");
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
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int Launch(Dictionary<string, string> options)
        {
            if (File.Exists(ProfileSettingsPath())) throw new InvalidOperationException("Existing application profile");
            return options["component"] == "SettingsUpdates" ? SettingsUpdateScenario.Run(options) : ComponentScenario.Run(options);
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
}
