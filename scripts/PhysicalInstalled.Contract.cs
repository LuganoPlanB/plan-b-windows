// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// External installed-package test tooling. Never included in the shipping app.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace PlanBDesktop.Testing.Physical
{
    public sealed class InstalledInitialState
    {
        public bool InstallAbsent { get; set; }
        public bool RegistryAbsent { get; set; }
        public bool UninstallRegistryAbsent { get; set; }
        public bool ShortcutAbsent { get; set; }
        public bool ProfilesAbsent { get; set; }
        public bool NoAppOrMutex { get; set; }
        public bool PackageVerified { get; set; }
    }
    public sealed class InstalledCleanupState
    {
        public bool OwnedReceipt { get; set; }
        public bool PayloadMatches { get; set; }
        public bool RegistryOwned { get; set; }
        public bool ShortcutOwned { get; set; }
        public bool WritersStopped { get; set; }
        public bool RegistrationsUnchanged { get; set; }
        public bool KnownContents { get; set; }
        public bool UninstallComplete { get; set; }
        public bool RetentionVerified { get; set; }
    }
    public static class PhysicalInstalledPolicy
    {
        public const string SyntheticExecutable="planb.installed.synthetic.exe";
        public const string InitialAlias="Seed Studio", EditedAlias="Installed Studio";
        public static bool CanInstall(PhysicalReview review,ConsoleState console,InstalledInitialState state)
        {
            if(review?.AllowPerUserInstallation!=true || review.Scenario!="InstalledRecovery" || state==null)return false;
            try{PhysicalDesktopPolicy.ValidateReview(review,DateTimeOffset.UtcNow);PhysicalDesktopPolicy.ValidateConsole(review,console,true,true);}catch(PhysicalGuardException){return false;}
            return state.InstallAbsent && state.RegistryAbsent && state.UninstallRegistryAbsent && state.ShortcutAbsent && state.ProfilesAbsent && state.NoAppOrMutex && state.PackageVerified;
        }
        public static void ValidateLiveIdentity(PhysicalReview review,ConsoleState state)
        {
            PhysicalDesktopPolicy.Require(review?.Scenario=="InstalledRecovery" && review.AllowPerUserInstallation,"physical-installation-not-authorized");
            PhysicalDesktopPolicy.ValidateConsole(review,state,false,true);
        }
        public static bool CanRemoveBeforeInstallerLaunch(PhysicalReview review,bool attempted,InstalledInitialState absence,InstalledCleanupState owned)=>
            review?.Scenario=="InstalledRecovery" && review.AllowPerUserInstallation && !attempted && absence!=null && owned!=null &&
            owned.OwnedReceipt && owned.WritersStopped && owned.KnownContents && owned.RegistrationsUnchanged &&
            absence.InstallAbsent && absence.RegistryAbsent && absence.UninstallRegistryAbsent && absence.ShortcutAbsent &&
            !absence.ProfilesAbsent && absence.NoAppOrMutex && absence.PackageVerified;
        public static bool CanUninstall(PhysicalReview review,InstalledCleanupState state)=>review?.AllowPerUserInstallation==true && review.Scenario=="InstalledRecovery" && state!=null &&
            state.OwnedReceipt && state.PayloadMatches && state.RegistryOwned && state.ShortcutOwned && state.WritersStopped && state.RegistrationsUnchanged && state.KnownContents;
        public static bool CanRemoveSyntheticProfile(InstalledCleanupState state)=>state!=null && state.OwnedReceipt && state.WritersStopped && state.KnownContents && state.UninstallComplete && state.RetentionVerified;
        public static bool SafePayloadPath(string value)
        {
            if(string.IsNullOrWhiteSpace(value) || value.Length>240 || Regex.IsMatch(value,@"\A(?:[A-Za-z]:|[/\\])") || value.Any(c=>c<32 || "\":$;[]".Contains(c)))return false;
            string[] parts=value.Replace('\\','/').Split('/');
            return parts.All(part=>part.Length>0 && part is not ("." or "..") && !part.EndsWith(' ') && !part.EndsWith('.') &&
                !Regex.IsMatch(part.Split('.')[0],@"\A(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])\z",RegexOptions.IgnoreCase));
        }
        public static bool ForbiddenPayload(string path)=>Regex.IsMatch(path??"",@"(?:Tests|ComponentHost|RecoveryFixture|CliFixture|SampleWidget|TrustedWidget|PhysicalWatchFixtures|DesktopWatchProbe|CSharp\.Scripting|Jint|MoonSharp|ClearScript|WinSparkle)",RegexOptions.IgnoreCase);
        public static string HashFile(string path){PhysicalDesktopPolicy.RejectLinks(path);using var stream=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(stream));}
        public static IReadOnlyDictionary<string,string> ValidatePayload(JsonElement files)
        {
            PhysicalDesktopPolicy.Require(files.ValueKind==JsonValueKind.Array && files.GetArrayLength() is >0 and <=8192,"installed-payload-inventory");
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in files.EnumerateArray())
            {
                string path=item.GetProperty("path").GetString()?.Replace('\\','/'),hash=item.GetProperty("sha256").GetString();
                PhysicalDesktopPolicy.Require(SafePayloadPath(path) && !ForbiddenPayload(path) && PhysicalDesktopPolicy.Hash(hash,64) && result.TryAdd(path,hash),"installed-payload-path-or-hash");
            }
            foreach(string required in new[]{"PlanBDesktop.exe","PlanBDesktop.dll","PlanBDesktop.deps.json","PlanBDesktop.runtimeconfig.json","PlanB.Cli.exe","PlanB.Cli.dll","PlanB.Cli.deps.json","PlanB.Cli.runtimeconfig.json","LICENSE","LICENSES/Apache-2.0.txt","LICENSES/GPL-3.0-or-later.txt","LICENSES/Tomlyn-BSD-2-Clause.txt"})
                PhysicalDesktopPolicy.Require(result.ContainsKey(required),"installed-payload-required-file");
            foreach(string app in new[]{"PlanBDesktop.exe","PlanB.Cli.exe"})PhysicalDesktopPolicy.Require(files.EnumerateArray().Single(x=>x.GetProperty("path").GetString().Replace('\\','/')==app).GetProperty("architecture").GetString()=="AMD64","installed-apphost-amd64");
            return result;
        }
        public static string PayloadPath(string root,string relative)
        {
            PhysicalDesktopPolicy.Require(SafePayloadPath(relative),"installed-relative-path");
            return PhysicalDesktopPolicy.Within(root,relative.Replace('/',Path.DirectorySeparatorChar).Replace('\\',Path.DirectorySeparatorChar));
        }
        public static bool SameInventory(IReadOnlyDictionary<string,string> a,IReadOnlyDictionary<string,string> b)=>a!=null && b!=null && a.Count==b.Count && a.All(x=>b.TryGetValue(x.Key,out var hash) && string.Equals(hash,x.Value,StringComparison.OrdinalIgnoreCase));
    }
}
