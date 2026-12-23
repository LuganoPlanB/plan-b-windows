using CairoDesktop.Commands;
using Xunit;

namespace CairoDesktop.Tests
{
    public class AboutVersionTests
    {
        [Fact]
        public void StableBuildShowsItsProductVersion()
        {
            Assert.Equal("0.1.0", AboutCairoCommand.VersionLabel("0.1.0", "0.1.0.0"));
            Assert.StartsWith("1.0.35.42 - ", AboutCairoCommand.VersionLabel("1.0.35+abc", "1.0.35.42"));
        }
    }
}
