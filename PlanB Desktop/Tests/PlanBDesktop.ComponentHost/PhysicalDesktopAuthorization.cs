// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Testing.Physical;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;

namespace PlanBDesktop.Testing
{
    internal static class PhysicalDesktopAuthorization
    {
        internal static bool IsPhysical { get; private set; }
        internal static void Guard(Dictionary<string, string> options)
        {
            var allowed = new[] { "physical-review", "physical-review-sha256", "component", "variant", "binary-directory", "output-directory", "resolution", "expected-dpi", "load-mode" };
            PhysicalDesktopPolicy.Require(options.Count == allowed.Length && allowed.All(options.ContainsKey), "physical-invocation-options");
            PhysicalDesktopPolicy.Require(Environment.GetEnvironmentVariable("GITHUB_ACTIONS") != "true" && Environment.GetEnvironmentVariable("RUNNER_ENVIRONMENT") != "github-hosted", "physical-authorization-channel");
            var review = PhysicalDesktopPolicy.ReadReview(options["physical-review"], options["physical-review-sha256"]);
            PhysicalDesktopPolicy.ValidateSourceAndFiles(review);
            PhysicalDesktopPolicy.ValidateConsole(review, PhysicalDesktopNative.ReadContext(), true, true);
            var target = PhysicalDesktopPolicy.Target(review.Scale);
            string component = Path.Combine(review.OutputDirectory, "component");
            bool restart = review.Scenario == "ApplicationRules" && PhysicalDesktopPolicy.SamePath(options["output-directory"], Path.Combine(component, "restart"));
            if (restart)
            {
                string marker = Path.Combine(component, "restart-state", "identity.txt");
                PhysicalDesktopPolicy.RejectLinks(marker);
                PhysicalDesktopPolicy.Require(File.Exists(marker) && new FileInfo(marker).Length <= 128 && File.ReadAllText(marker) == review.Digest + "\n" + options["resolution"], "physical-rules-restart-identity");
            }
            PhysicalDesktopPolicy.Require(options["component"] == review.Scenario && options["variant"] == "after" && options["load-mode"] == "cold" &&
                options["resolution"] == target.Width.ToString(CultureInfo.InvariantCulture) + "x" + target.Height.ToString(CultureInfo.InvariantCulture) && options["expected-dpi"] == target.Dpi.ToString(CultureInfo.InvariantCulture), "physical-invocation-scenario");
            PhysicalDesktopPolicy.Require(PhysicalDesktopPolicy.SamePath(typeof(PhysicalDesktopAuthorization).Assembly.Location, PhysicalDesktopPolicy.Within(review.Workspace, review.Host)) &&
                PhysicalDesktopPolicy.SamePath(options["binary-directory"], PhysicalDesktopPolicy.Within(review.Workspace, review.Binaries)) &&
                (PhysicalDesktopPolicy.SamePath(options["output-directory"], component) || restart), "physical-invocation-paths");
            PhysicalDesktopPolicy.RejectLinks(options["output-directory"]);
            PhysicalDesktopPolicy.Require(!Directory.Exists(options["output-directory"]) && !File.Exists(options["output-directory"]), "physical-child-output-not-fresh");
            string receipt = Path.Combine(review.OutputDirectory, "run-start.json"); PhysicalDesktopPolicy.RejectLinks(receipt);
            PhysicalDesktopPolicy.Require(File.Exists(receipt) && new FileInfo(receipt).Length < 32768, "physical-wrapper-receipt");
            using (var document = JsonDocument.Parse(File.ReadAllBytes(receipt)))
            {
                var root = document.RootElement;
                PhysicalDesktopPolicy.Require(root.GetProperty("reviewDigest").GetString() == review.Digest && root.GetProperty("runId").GetString() == review.RunId && root.GetProperty("head").GetString() == review.Head, "physical-wrapper-review");
                using (var wrapper = Process.GetProcessById(root.GetProperty("wrapperPid").GetInt32()))
                    PhysicalDesktopPolicy.Require(!wrapper.HasExited && wrapper.SessionId == review.SessionId && string.Equals(wrapper.ProcessName, "pwsh", StringComparison.OrdinalIgnoreCase) && wrapper.StartTime.ToUniversalTime().Ticks == root.GetProperty("wrapperStartTicksUtc").GetInt64(), "physical-wrapper-process");
            }
            Mutex mutex;
            PhysicalDesktopPolicy.Require(Mutex.TryOpenExisting("Local\\PlanB.PhysicalDesktopTest", out mutex), "physical-wrapper-lock");
            using (mutex)
            {
                bool acquired = false;
                try { acquired = mutex.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; }
                finally { if (acquired) mutex.ReleaseMutex(); }
                PhysicalDesktopPolicy.Require(!acquired, "physical-wrapper-lock");
            }
            IsPhysical = true;
        }
    }
}
