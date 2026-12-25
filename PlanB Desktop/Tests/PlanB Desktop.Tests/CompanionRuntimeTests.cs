using System;
using PlanBDesktop.Infrastructure.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class CompanionRuntimeTests
    {
        [Theory]
        [InlineData("--import-upstream-profile")]
        [InlineData("--import-preview-profile")]
        [InlineData("--import-profile")]
        public void RemovedGuiImportsHaveActionableNonRecoveryGuidance(string argument)
        {
            string diagnostic = Program.ProfileArgumentDiagnostic(new[] { argument });
            Assert.Contains("PlanB.Cli.exe profile import", diagnostic);
            Assert.Contains("--programs <absolute-source-file>", diagnostic);
            Assert.Contains("--settings", diagnostic);
            Assert.DoesNotContain("/recovery=true", diagnostic);
            Assert.Null(Program.ProfileArgumentDiagnostic(Array.Empty<string>()));
        }
        [Fact]
        public void PresentExplorerStartsWithoutDelay()
        {
            int observations = 0;
            Assert.True(Program.WaitForExplorer(() => { observations++; return true; }, () => throw new Exception("Unexpected wait")));
            Assert.Equal(1, observations);
        }

        [Fact]
        public void MissingExplorerHasABoundedWait()
        {
            int observations = 0, pauses = 0;
            Assert.False(Program.WaitForExplorer(() => { observations++; return false; }, () => pauses++));
            Assert.Equal(50, observations); Assert.Equal(49, pauses);
        }

        [Theory]
        [InlineData(2)]
        [InlineData(25)]
        [InlineData(50)]
        public void LateOrRestartingExplorerIsObservedBeforeDeadline(int availableAt)
        {
            int observations = 0, pauses = 0;
            Assert.True(Program.WaitForExplorer(() => ++observations >= availableAt, () => pauses++));
            Assert.Equal(availableAt, observations); Assert.Equal(availableAt - 1, pauses);
        }

        [Theory]
        [InlineData("/shell=true")]
        [InlineData("/noshell=false")]
        [InlineData("--Shell", "true")]
        [InlineData("--NoShell", "true")]
        [InlineData("/restart=true")]
        public void RetiredFlagsCannotSelectAnOwnershipOrWatcherMode(params string[] args)
        {
            var configuration = new ConfigurationBuilder().AddCommandLine(args).Build();
            using var provider = new ServiceCollection().Configure<CommandLineOptions>(configuration).BuildServiceProvider();
            var options = provider.GetRequiredService<IOptions<CommandLineOptions>>().Value;
            Assert.False(options.Recovery); Assert.False(options.Tour);
            Assert.Null(typeof(CommandLineOptions).GetProperty("Shell"));
            Assert.Null(typeof(CommandLineOptions).GetProperty("NoShell"));
            Assert.Null(typeof(CommandLineOptions).GetProperty("Restart"));
        }
    }
}
