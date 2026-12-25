// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    public sealed class AliasDocumentEditorTests
    {
        private static byte[] Bytes(string value) => Encoding.UTF8.GetBytes(value);
        private static AliasEdit Exe(string name, string label = null) => new(ApplicationAliasKind.Executable, name, label);
        private static string Text(AliasEditPlan plan) => Encoding.UTF8.GetString(plan.Bytes);
        [Fact]
        public void NewDocumentAndCanonicalExportUseTheRegisteredGrammar()
        {
            var plan = AliasDocumentEditor.Prepare(null, new[] { Exe("Code.exe", "制作"), new AliasEdit(ApplicationAliasKind.Aumid, "Example_abc!Draw", "Draw") });
            Assert.Equal(AliasEditStatus.Ready, plan.Status);
            Assert.Equal("制作", plan.Aliases.Executables["CODE.EXE"]);
            Assert.Equal("Draw", plan.Aliases.Aumids["Example_abc!Draw"]);
            Assert.Equal(plan.Bytes, plan.ExportBytes);
            Assert.NotNull(AliasConfigurationCompiler.Compile(DesktopTomlReader.Parse("aliases.toml", plan.Bytes), out var error));
            Assert.Null(error);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ReplaceAddAndRemovePreserveBomCrLfAndInlineComments(bool bom)
        {
            string text = "# heading\r\nschema = 1 # schema\r\n[aliases.exe] # table\r\n'Code.exe' = 'Manual' # original\r\n'Keep.exe' = 'Keep' # unchanged\r\n";
            byte[] original = (bom ? new byte[]
            {
                239,
                187,
                191
            }

            : Array.Empty<byte>()).Concat(Bytes(text)).ToArray();
            var plan = AliasDocumentEditor.Prepare(original, new[] { Exe("CODE.EXE", "Editor"), Exe("New.exe", "New"), Exe("Keep.exe") });
            Assert.Equal(AliasEditStatus.Ready, plan.Status);
            string expected = text.Replace("[aliases.exe] # table\r\n", "[aliases.exe] # table\r\n\"New.exe\" = \"New\"\r\n").Replace("'Manual'", "\"Editor\"").Replace("'Keep.exe' = 'Keep'", "");
            Assert.Equal((bom ? "\uFEFF" : "") + expected, Text(plan));
            Assert.DoesNotContain("\n", Text(plan).Replace("\r\n", ""));
            Assert.False(plan.Aliases.Executables.ContainsKey("Keep.exe"));
        }

        [Theory]
        [InlineData("schema=1\n[aliases.exe]")]
        [InlineData("schema=1\n[aliases]\n")]
        [InlineData("schema=1")]
        public void TablesWithoutFinalNewlineAcceptSafeInsertions(string original)
        {
            var plan = AliasDocumentEditor.Prepare(Bytes(original), new[] { Exe("New.exe", "Editor") });
            Assert.Equal(AliasEditStatus.Ready, plan.Status);
            Assert.Equal("Editor", plan.Aliases.Executables["New.exe"]);
            Assert.StartsWith(original, Text(plan));
        }

        [Theory]
        [InlineData("schema=1\naliases={exe={'Code.exe'='Manual'}}")]
        [InlineData("schema=1\naliases.exe.'Code.exe'='Manual'")]
        public void UnsafeLosslessShapeOffersSeparateMergeableExportWithoutOriginalBytes(string original)
        {
            var plan = AliasDocumentEditor.Prepare(Bytes(original), new[] { Exe("Code.exe", "Editor") });
            Assert.Equal(AliasEditStatus.ExportRequired, plan.Status);
            Assert.Null(plan.Bytes);
            Assert.Equal("Editor", AliasConfigurationCompiler.Compile(DesktopTomlReader.Parse("aliases.toml", plan.ExportBytes), out _).Executables["Code.exe"]);
            Assert.DoesNotContain("Manual", Encoding.UTF8.GetString(plan.ExportBytes));
        }

        [Fact]
        public void NoOpKeepsExactOriginalBytesAndDoesNotCanonicalize()
        {
            byte[] original = Bytes("# manual\nschema=1\n[aliases.exe]\n'Code.exe' = 'Editor' # keep\n");
            var plan = AliasDocumentEditor.Prepare(original, new[] { Exe("code.EXE", "Editor"), Exe("Absent.exe") });
            Assert.Equal(AliasEditStatus.Unchanged, plan.Status);
            Assert.Same(original, plan.Bytes);
            Assert.Equal(AliasEditStatus.Unchanged, AliasDocumentEditor.Prepare(null, Array.Empty<AliasEdit>()).Status);
        }

        [Fact]
        public void ChangingOneEntryPreservesEveryOtherManualKeyAndApostrophes()
        {
            var plan = AliasDocumentEditor.Prepare(Bytes("schema=1\n[aliases.exe]\n'Code.exe'='Manual'\n[aliases.aumid]\n'Example_abc!Draw'='制作'\n"), new[] { Exe("Code.exe", "Editor's Studio") });
            Assert.Equal(AliasEditStatus.Ready, plan.Status);
            Assert.Contains("'Example_abc!Draw'='制作'", Text(plan));
            Assert.Contains("\"Editor's Studio\"", Text(plan));
            Assert.Equal("制作", plan.Aliases.Aumids["Example_abc!Draw"]);
        }

        [Theory]
        [InlineData("schema=2")]
        [InlineData("schema=1\n[aliases.exe]\n'Code.exe'='Budget-private-2026.xlsx'")]
        [InlineData("schema=1\nunknown=1")]
        [InlineData("malformed = '")]
        public void InvalidOriginalIsProtectedWithOpaqueLocatedDiagnostic(string original)
        {
            var plan = AliasDocumentEditor.Prepare(Bytes(original), new[] { Exe("Code.exe", "Editor") });
            Assert.Equal(AliasEditStatus.Invalid, plan.Status);
            Assert.Null(plan.Bytes);
            Assert.Null(plan.ExportBytes);
            Assert.Equal("aliases.toml", plan.Diagnostic.File);
            Assert.True(plan.Diagnostic.Line > 0 && plan.Diagnostic.Column > 0);
            Assert.DoesNotContain("Budget-private", plan.Diagnostic.ToString());
        }

        [Fact]
        public void InvalidChangesConflictingNormalizedKeysAndLimitsCannotProduceBytes()
        {
            var changes = new[]
            {
                new AliasEdit[]
                {
                    null
                },
                new[]
                {
                    new AliasEdit((ApplicationAliasKind)99, "Code.exe", "Editor")
                },
                new[]
                {
                    Exe(@"C:\Private\Code.exe", "Editor")
                },
                new[]
                {
                    Exe("Code.exe", "")
                },
                new[]
                {
                    Exe("Code.exe", "Editor"),
                    Exe("CODE.EXE", "Writer")
                },
                new[]
                {
                    new AliasEdit(ApplicationAliasKind.Aumid, "Example_abc!Draw", "Example_abc!Draw")
                },
                Enumerable.Range(0, 513).Select(i => Exe("App" + i + ".exe", "Editor")).ToArray()
            };
            foreach (var edits in changes)
                Assert.Equal(AliasEditStatus.Invalid, AliasDocumentEditor.Prepare(null, edits).Status);
            Assert.Equal(AliasEditStatus.Invalid, AliasDocumentEditor.Prepare(new byte[] { 255 }, new[] { Exe("Code.exe", "Editor") }).Status);
            Assert.Throws<ArgumentNullException>(() => AliasDocumentEditor.Prepare(null, null));
            Assert.False(AliasDocumentEditor.Same(null, AppNameAliases.Empty));
            Assert.Equal(nameof(AliasEdit), Exe("Code.exe").ToString());
            Assert.Equal(nameof(AliasEditPlan), AliasDocumentEditor.Prepare(null, Array.Empty<AliasEdit>()).ToString());
        }
    }
}
