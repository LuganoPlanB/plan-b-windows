// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Linq;
using System.IO;
using System.Text;
using PlanBDesktop.Common;
using Tomlyn.Syntax;
using Xunit;

namespace PlanBDesktop.Tests
{
    public class DesktopTomlReaderTests
    {
        private static TomlReadResult Parse(string text, string file = "desktop.toml") =>
            DesktopTomlReader.Parse(file, Encoding.UTF8.GetBytes(text));

        [Fact]
        public void Utf8CommentsCrLfBomAndQuotedDottedKeysRetainExactKeysAndLocations()
        {
            var result = Parse("\uFEFFschema = 1\r\n# 日本語\r\n[aliases.exe]\r\n\"Code.exe\" = \"Éditeur\"\r\n", "aliases.toml");
            Assert.True(result.Success);
            Assert.False(result.Missing);
            var table = Assert.Single(result.Document.Tables.OfType<TableSyntax>());
            Assert.Equal(new[] { "aliases", "exe" }, DesktopTomlReader.KeyParts(table.Name));
            var item = Assert.Single(table.Items);
            Assert.Equal(new[] { "Code.exe" }, DesktopTomlReader.KeyParts(item.Key));
            Assert.Equal("Éditeur", Assert.IsType<StringValueSyntax>(item.Value).Value);
            Assert.Equal(3, item.Span.Start.Line);
            Assert.Equal(0, item.Span.Start.Column);
        }

        [Fact]
        public void KeyCaseRemainsDistinct()
        {
            var result = Parse("schema=1\na=1\nA=2");
            Assert.True(result.Success);
            Assert.Equal(3, result.Document.KeyValues.Count());
        }

        [Theory]
        [InlineData("schema=1\nschema=1", 2, "schema")]
        [InlineData("schema=1\na=\"Budget-private-2026.xlsx", 2, "$")]
        [InlineData("schema=1\n[a]\nx=1\nx=2", 4, "$")]
        [InlineData("schema=1\n[a]\n[a]", 3, "$")]
        public void InvalidGrammarHasSafeLocatedDiagnostics(string text, int line, string key)
        {
            var result = Parse(text);
            Assert.False(result.Success);
            Assert.Null(result.Document);
            Assert.Equal(line, result.Diagnostic.Line);
            Assert.True(result.Diagnostic.Column > 0);
            Assert.Equal(key, result.Diagnostic.Key);
            Assert.Equal("desktop.toml", result.Diagnostic.File);
            Assert.DoesNotContain("Budget-private", result.Diagnostic.ToString());
            Assert.DoesNotContain(text, result.Diagnostic.ToString());
        }

        [Theory]
        [InlineData("")]
        [InlineData("Schema=1")]
        [InlineData("schema=2")]
        [InlineData("schema=\"1\"")]
        [InlineData("schema=1.0")]
        [InlineData("schema=true")]
        public void RequiresExactIntegerSchemaOne(string text)
        {
            var result = Parse(text);
            Assert.Equal("unsupported-schema", result.Diagnostic.Code);
            Assert.Equal("schema", result.Diagnostic.Key);
            Assert.Null(result.Document);
        }

        [Fact]
        public void RejectsInvalidUtf8WithoutReplacementDecoding() =>
            Assert.Equal("invalid-utf8", DesktopTomlReader.Parse("desktop.toml", new byte[] { 0xff }).Diagnostic.Code);

        [Fact]
        public void ByteLimitIncludesCommentsAndAllowsExactBoundary()
        {
            string text = "schema=1\n#";
            text = text.PadRight(DesktopTomlReader.MaximumBytes, 'x');
            Assert.True(Parse(text).Success);
            Assert.Equal("file-too-large", Parse(text + "x").Diagnostic.Code);
        }

        [Theory]
        [InlineData("desktop.toml")]
        [InlineData("aliases.toml")]
        [InlineData("menus.toml")]
        [InlineData("keybindings.toml")]
        [InlineData("rules.toml")]
        public void ReservedNamesUseOneReader(string name) => Assert.True(Parse("schema=1", name).Success);

        [Theory]
        [InlineData("themes/example.toml")]
        [InlineData("themes/Example_2-dark.toml")]
        public void NamedPalettesUseTheSameSchemaAndSafeSyntaxReader(string name)
        {
            var valid = Parse("schema=1\nappearance.background='#123456'", name);
            Assert.True(valid.Success); Assert.False(valid.Missing); Assert.NotNull(valid.Document);
            Assert.Equal("unsupported-schema", Parse("schema=2", name).Diagnostic.Code);
            const string privateText = "schema=1\nappearance.background='Budget-private-2026.xlsx";
            var invalid = Parse(privateText, name);
            Assert.False(invalid.Success); Assert.Null(invalid.Document);
            Assert.Equal(name, invalid.Diagnostic.File);
            Assert.Equal(2, invalid.Diagnostic.Line); Assert.True(invalid.Diagnostic.Column > 0);
            Assert.Contains(invalid.Diagnostic.Key, new[] { "$", "appearance.background" });
            Assert.DoesNotContain("Budget-private", invalid.Diagnostic.ToString());
            Assert.DoesNotContain(privateText, invalid.Diagnostic.ToString());
        }

        [Theory]
        [InlineData("../desktop.toml")]
        [InlineData("Desktop.toml")]
        [InlineData("themes/nested/example.toml")]
        [InlineData("themes/../Budget-private-2026.xlsx.toml")]
        [InlineData("themes/./example.toml")]
        [InlineData("themes\\example.toml")]
        [InlineData("themes//example.toml")]
        [InlineData("Themes/example.toml")]
        [InlineData("themes/.toml")]
        [InlineData("themes/example.TOML")]
        [InlineData("themes/example.xaml")]
        [InlineData("themes/example.toml:Budget-private-2026.xlsx")]
        [InlineData("themes/Budget-private-2026.xlsx.toml")]
        [InlineData("themes/example name.toml")]
        [InlineData("/themes/example.toml")]
        [InlineData("C:\\Private\\Budget-private-2026.xlsx\\example.toml")]
        [InlineData("https://Budget-private-2026.xlsx/example.toml")]
        [InlineData("themes/example.toml/extra")]
        public void RefusesUnapprovedPathsWithoutEcho(string name) => AssertUnapproved(name);

        [Fact]
        public void EveryWindowsDeviceAliasIsRejectedBeforeParsingInEitherCase()
        {
            foreach (string name in new[] { "CON", "PRN", "AUX", "NUL" }.Concat(
                Enumerable.Range(1, 9).SelectMany(number => new[] { "COM" + number, "LPT" + number })))
            {
                AssertUnapproved("themes/" + name + ".toml");
                AssertUnapproved("themes/" + name.ToLowerInvariant() + ".toml");
            }
        }

        [Fact]
        public void PaletteBasenameLengthBoundaryIsExact()
        {
            Assert.True(Parse("schema=1", "themes/" + new string('a', 48) + ".toml").Success);
            AssertUnapproved("themes/" + new string('a', 49) + ".toml");
        }

        private static void AssertUnapproved(string name)
        {
            const string privateText = "schema=1\n#Budget-private-2026.xlsx";
            var result = Parse(privateText, name);
            Assert.False(result.Success); Assert.Null(result.Document);
            var diagnostic = result.Diagnostic;
            Assert.Equal("<config>", diagnostic.File);
            Assert.Equal("file-not-approved", diagnostic.Code);
            Assert.Equal("<config>:1:1 [$] file-not-approved", diagnostic.ToString());
            Assert.DoesNotContain(name, diagnostic.ToString());
            Assert.DoesNotContain("Budget-private", diagnostic.ToString());
            Assert.DoesNotContain(privateText, diagnostic.ToString());
        }

        [Fact]
        public void ContainerDepthIsBoundedInsideDependencyBeforeRecursion()
        {
            Assert.True(Parse("schema=1\na=" + new string('[', 16) + "1" + new string(']', 16)).Success);
            var arrays = Parse("schema=1\na=" + new string('[', 1000) + "1" + new string(']', 1000));
            Assert.Equal("configuration-limit", arrays.Diagnostic.Code);
            Assert.Equal(2, arrays.Diagnostic.Line);
            string inline = string.Concat(Enumerable.Repeat("{a=", 1000)) + "1" + new string('}', 1000);
            Assert.Equal("configuration-limit", Parse("schema=1\na=" + inline).Diagnostic.Code);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DottedKeysAndTablePathsAreBoundedBeforeSemanticValidation(bool table)
        {
            string key = string.Join(".", Enumerable.Repeat("a", 1000));
            var result = Parse("schema=1\n" + (table ? "[" + key + "]" : key + "=1"));
            Assert.Equal("configuration-limit", result.Diagnostic.Code);
            Assert.Equal(2, result.Diagnostic.Line);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CombinedTableAndItemDepthCannotEvadeLimit(bool array)
        {
            string key = string.Join(".", Enumerable.Repeat("a", 9));
            Assert.Equal("configuration-limit", Parse("schema=1\n" + (array ? "[[" : "[") + key +
                (array ? "]]" : "]") + "\n" + key + "=1").Diagnostic.Code);
        }

        [Fact]
        public void LexerBudgetIgnoresBracketsInCommentsAndAllStringForms()
        {
            string brackets = new string('[', 100);
            Assert.True(Parse("schema=1\n#" + brackets + "\na=\"" + brackets + "\"\nb='" + brackets +
                "'\nc=\"\"\"" + brackets + "\"\"\"\nd='''" + brackets + "'''").Success);
        }

        [Fact]
        public void InlineDottedKeysCountTheFullSemanticPath()
        {
            string key = string.Join(".", Enumerable.Repeat("a", 9));
            Assert.Equal("configuration-limit", Parse("schema=1\n" + key + "={" + key + "=1}").Diagnostic.Code);
        }

        [Fact]
        public void ItemLimitCountsArrayElementsAndAcceptsBoundary()
        {
            string values = string.Join(",", Enumerable.Repeat("1", DesktopTomlReader.MaximumItems - 2));
            Assert.True(Parse("schema=1\na=[" + values + "]").Success);
            Assert.Equal("configuration-limit", Parse("schema=1\na=[" + values + ",1]").Diagnostic.Code);
        }

        [Theory]
        [InlineData("a", "1")]
        [InlineData("\"Code.exe\"", "1")]
        [InlineData("aliases.\"Code.exe\"", "1")]
        [InlineData("a", "\"Editor\"")]
        [InlineData("\"Code.exe\"", "\"Editor\"")]
        [InlineData("aliases.\"Code.exe\"", "\"Editor\"")]
        public void KeyRepresentationDoesNotConsumeValueBudget(string key, string value)
        {
            string values = string.Join(",", Enumerable.Repeat(value, DesktopTomlReader.MaximumItems - 2));
            Assert.True(Parse("schema=1\n" + key + "=[" + values + "]").Success);
            Assert.Equal("configuration-limit", Parse("schema=1\n" + key + "=[" + values + "," + value + "]").Diagnostic.Code);
        }

        [Fact]
        public void DeclaredTableConsumesOneItemAndQuotedKeysDoNot()
        {
            string values = string.Join(",", Enumerable.Repeat("\"Editor\"", DesktopTomlReader.MaximumItems - 3));
            const string prefix = "schema=1\n[aliases.\"exe.names\"]\n\"Code.exe\"=[";
            Assert.True(Parse(prefix + values + "]").Success);
            Assert.Equal("configuration-limit", Parse(prefix + values + ",\"Editor\"]").Diagnostic.Code);
        }

        [Theory]
        [InlineData(DriveType.Network, false)]
        [InlineData(DriveType.Unknown, false)]
        [InlineData(DriveType.NoRootDirectory, false)]
        [InlineData(DriveType.CDRom, false)]
        [InlineData(DriveType.Fixed, true)]
        [InlineData(DriveType.Removable, true)]
        [InlineData(DriveType.Ram, true)]
        public void MappedNetworkAndUnestablishedDrivesFailBeforeOpening(DriveType type, bool local) =>
            Assert.Equal(local, DesktopConfigurationFiles.IsLocalDrive(type));

        [Theory]
        [InlineData("schema=1\n[Budget-private-2026.xlsx", 2)]
        [InlineData("schema=1\na.=", 2)]
        [InlineData("schema=1\n=1", 2)]
        public void PartialSyntaxDoesNotBorrowPreviousSchemaOrExposeKeys(string text, int line)
        {
            var result = Parse(text);
            Assert.Equal(line, result.Diagnostic.Line);
            Assert.Equal("$", result.Diagnostic.Key);
            Assert.DoesNotContain("Budget-private", result.Diagnostic.ToString());
        }

        [Theory]
        [InlineData("schema=1\ntaskbar.labels=Budget-private-2026.xlsx")]
        [InlineData("schema=1\ntaskbar.=\"Budget-private-2026.xlsx\"")]
        [InlineData("schema=1\n[taskbar\nlabels=false")]
        [InlineData("schema=1\ntaskbar={labels=}")]
        public void PartialConfiguredSyntaxProducesOnlyRegisteredKeysAndSafeLocations(string text)
        {
            var result = Parse(text);
            Assert.False(result.Success);
            Assert.Equal(2, result.Diagnostic.Line);
            Assert.True(result.Diagnostic.Column > 0);
            Assert.Contains(result.Diagnostic.Key, new[] { "$", "taskbar", "taskbar.labels" });
            Assert.DoesNotContain("Budget-private", result.Diagnostic.ToString());
        }
    }
}
