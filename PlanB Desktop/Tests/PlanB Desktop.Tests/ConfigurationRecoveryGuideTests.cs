// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Common;
using Xunit;

namespace PlanBDesktop.Tests
{
    [Collection("Application aliases")]
    public sealed class ConfigurationRecoveryGuideTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "PlanB guide recovery 空白 " + Guid.NewGuid().ToString("N"));
        public ConfigurationRecoveryGuideTests() => Directory.CreateDirectory(root);
        public void Dispose() => Directory.Delete(root, true);

        [Fact]
        public void FailedSaveThenFieldRemovalAndDirectoryQuarantineRestoreSavedPreferences()
        {
            string config = Path.Combine(root, "config"); Directory.CreateDirectory(config);
            string desktop = Path.Combine(config, "desktop.toml");
            using var owner = new SettingsConfiguration(new Settings { ShowTaskbarLabels = true }, new[] { nameof(Settings.ShowTaskbarLabels) },
                _ => throw new InvalidOperationException("Configuration must not save preferences"));
            DesktopConfigurationCandidate Read() => DesktopConfigurationCompiler.Read(config, owner);
            File.WriteAllText(desktop, "schema=1\n[taskbar]\nlabels=false\n");
            var valid = Read(); Assert.True(valid.Success); Assert.True(owner.Apply(valid.Overrides).Applied);
            Assert.False(owner.Effective.ShowTaskbarLabels);
            Assert.Equal(SettingsOrigin.TomlOverride, owner.GetProvenance(nameof(Settings.ShowTaskbarLabels)).Origin);
            const string damaged = "schema=1\n[taskbar]\nlabels='invalid'\n";
            File.WriteAllText(desktop, damaged);
            var invalid = Read(); Assert.False(invalid.Success); Assert.NotNull(invalid.Diagnostic);
            Assert.False(owner.Effective.ShowTaskbarLabels); Assert.Equal(damaged, File.ReadAllText(desktop));
            File.WriteAllText(desktop, "schema=1\n");
            Assert.True(owner.Apply(Read().Overrides).Applied); Assert.True(owner.Effective.ShowTaskbarLabels);
            Assert.Equal(SettingsOrigin.SettingsJson, owner.GetProvenance(nameof(Settings.ShowTaskbarLabels)).Origin);
            File.WriteAllText(desktop, damaged);
            string quarantine = Path.Combine(root, "config.retained"); Directory.Move(config, quarantine);
            var defaults = Read(); Assert.True(defaults.Success); Assert.True(owner.Apply(defaults.Overrides).Applied);
            Assert.True(owner.Effective.ShowTaskbarLabels); Assert.False(Directory.Exists(config));
            Assert.Equal(damaged, File.ReadAllText(Path.Combine(quarantine, "desktop.toml")));
            Assert.True(owner.PreferenceSnapshot.Tasks.Labels);
        }

        [Fact]
        public void ImportedMenuAndPinRecoverFromRetainedBackupWithoutLosingDamagedEvidence()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    string local = Path.Combine(root, "local"), roaming = Path.Combine(root, "roaming");
                    Directory.CreateDirectory(Path.Combine(local, "selected")); Directory.CreateDirectory(roaming);
                    File.WriteAllText(Path.Combine(local, "selected", "settings.json"), "{\"Theme\":\"Default\"}");
                    File.WriteAllText(Path.Combine(roaming, "selected-stacks.xml"), "<ArrayOfString />");
                    const string xml = "<CategoryList><Category Name='Quick Launch' Type='3' ShowInMenu='False'><Application AllowRunAsAdmin='False'><Name>Pin</Name><Path>pin.lnk</Path><Target>Z:\\Synthetic\\Pin.exe</Target></Application></Category><Category Name='Uncategorized' Type='2' ShowInMenu='False'/><Category Name='Imported'><Application AllowRunAsAdmin='False'><Name>Editor</Name><Path>editor.lnk</Path><Target>Z:\\Synthetic\\Editor.exe</Target></Application></Category></CategoryList>";
                    string source = Path.Combine(roaming, "selected-programs.xml"); File.WriteAllText(source, xml);
                    var profile = new ApplicationProfile(local, roaming); Assert.Equal(3, SelectedProfileImport.Import(profile, Path.Combine(local, "selected", "settings.json"), Path.Combine(roaming, "selected-stacks.xml"), Path.Combine(roaming, "selected-programs.xml")));
                    string menu = profile.AppGrabberFile, backup = menu + ".migration-backup";
                    byte[] expected = File.ReadAllBytes(backup), settings = File.ReadAllBytes(profile.SettingsFile), stacks = File.ReadAllBytes(profile.StacksFile);
                    File.Copy(backup, menu + ".bak"); File.WriteAllText(menu, "<CategoryList>");
                    var recovered = new CatalogPersistence(menu);
                    Assert.Equal("Recovered backup.", recovered.Diagnostic);
                    Assert.Equal("Z:\\Synthetic\\Editor.exe", Assert.Single(recovered.Value.GetCategory("Imported")).Target);
                    Assert.Equal("Z:\\Synthetic\\Pin.exe", Assert.Single(recovered.Value.GetSpecialCategory(AppCategoryType.QuickLaunch)).Target);
                    Assert.Equal("<CategoryList>", File.ReadAllText(menu));
                    // Follow the documented manual restore: retain both current files first.
                    File.Move(menu, menu + ".damaged-retained"); File.Move(menu + ".bak", menu + ".bak-retained");
                    File.Copy(backup, menu, false);
                    var restored = new CatalogPersistence(menu); Assert.Equal("Loaded primary settings.", restored.Diagnostic);
                    Assert.Single(restored.Value.GetCategory("Imported")); Assert.Single(restored.Value.GetSpecialCategory(AppCategoryType.QuickLaunch));
                    Assert.Equal("<CategoryList>", File.ReadAllText(menu + ".damaged-retained"));
                    Assert.Equal(expected, File.ReadAllBytes(menu)); Assert.Equal(expected, File.ReadAllBytes(backup));
                    Assert.Equal(expected, File.ReadAllBytes(menu + ".bak-retained")); Assert.Equal(xml, File.ReadAllText(source));
                    Assert.Equal(settings, File.ReadAllBytes(profile.SettingsFile)); Assert.Equal(stacks, File.ReadAllBytes(profile.StacksFile));
                    Assert.Equal(0, SelectedProfileImport.Import(profile, Path.Combine(local, "selected", "settings.json"), Path.Combine(roaming, "selected-stacks.xml"), Path.Combine(roaming, "selected-programs.xml")));
                }
                catch (Exception ex) { failure = ex; }
            });
            thread.SetApartmentState(ApartmentState.STA); thread.Start();
            Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Synthetic menu recovery timed out");
            if (failure != null) ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
