// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class ReleasedUpgradeRecoveryTests
    {
        [Fact]
        public async Task WindowsRecoveryGuardsPreserveChangedStateAndPublishedBytes()
        {
            if (!OperatingSystem.IsWindows()) return;
            var root = new DirectoryInfo(AppContext.BaseDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "scripts", "Test-ReleasedUpgradeRecovery.ps1"))) root = root.Parent;
            Assert.NotNull(root);
            string output = Path.Combine(Path.GetTempPath(), "PlanB-recovery-contract-" + Guid.NewGuid().ToString("N"));
            try
            {
                var start = new ProcessStartInfo("pwsh") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = root.FullName };
                foreach (string value in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-File", Path.Combine(root.FullName, "scripts", "Test-ReleasedUpgradeRecovery.ps1"), "-RepositoryRoot", root.FullName, "-OutputDirectory", output }) start.ArgumentList.Add(value);
                using var process = Process.Start(start);
                var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
                if (!process.WaitForExit(60000)) { process.Kill(entireProcessTree: true); process.WaitForExit(); Assert.True(false, "Owned recovery regression process exceeded its bound."); }
                string text = await stdout, errors = await stderr;
                Assert.True(process.ExitCode == 0, text + errors);
                using var result = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(output, "results.json")));
                Assert.Equal(0, result.RootElement.GetProperty("failed").GetInt32());
                Assert.True(result.RootElement.GetProperty("passed").GetInt32() >= 30);
            }
            finally { if (Directory.Exists(output)) Directory.Delete(output, true); }
        }
    }
}
