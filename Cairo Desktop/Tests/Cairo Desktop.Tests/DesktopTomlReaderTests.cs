// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.IO;
using System.Text;
using CairoDesktop.Common;
using Tomlyn.Syntax;
using Xunit;

namespace CairoDesktop.Tests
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
        [InlineData("../desktop.toml")]
        [InlineData("Desktop.toml")]
        [InlineData("themes/example.toml")]
        public void RefusesUnapprovedPathsWithoutEcho(string name)
        {
            var diagnostic = Parse("schema=1", name).Diagnostic;
            Assert.Equal("<config>", diagnostic.File);
            Assert.Equal("file-not-approved", diagnostic.Code);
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
