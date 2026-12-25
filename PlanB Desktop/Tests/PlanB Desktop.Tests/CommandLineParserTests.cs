// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class CommandLineParserTests
    {
        [Fact]
        public void ParsesSwitchesQuotedValuesAndCaseInsensitiveNames()
        {
            using (var parser = new CommandLineParser(new[] { "--debug", "/profile:\"Work profile\"", "-count", "42" }))
            {
                Assert.True(parser.ToBoolean("DEBUG"));
                Assert.Equal("Work profile", parser["profile"]);
                Assert.Equal(42, parser.ToInt32("count"));
                Assert.False(parser.Exists("missing"));
                Assert.Equal(string.Empty, parser["missing"]);
            }
        }

        [Fact]
        public void ReparseReplacesPreviousArgumentsAndKeepsFirstDuplicate()
        {
            using (var parser = new CommandLineParser(new[] { "--old" }))
            {
                parser.Parse(new[] { "--name=first", "--name=second" });
                Assert.False(parser.Exists("old"));
                Assert.Equal("first", parser["name"]);
            }
        }
    }
}
