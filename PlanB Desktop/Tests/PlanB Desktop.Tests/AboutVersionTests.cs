// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Commands;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class AboutVersionTests
    {
        [Fact]
        public void StableBuildShowsItsProductVersion()
        {
            Assert.Equal("0.1.0", AboutPlanBCommand.VersionLabel("0.1.0", "0.1.0.0"));
            Assert.StartsWith("1.0.35.42 - ", AboutPlanBCommand.VersionLabel("1.0.35+abc", "1.0.35.42"));
        }
    }
}
