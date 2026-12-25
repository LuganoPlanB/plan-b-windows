// SPDX-License-Identifier: GPL-3.0-or-later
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
        public static bool ForbiddenPayload(string path)=>Regex.IsMatch(path??"",@"(?:Tests|ComponentHost|RecoveryFixture|CliFixture|SampleWidget|TrustedWidget|PhysicalWatchFixtures|DesktopWatchProbe|CSharp\.Scripting|Jint|MoonSharp|ClearScript|WinSparkle)",RegexOptions.IgnoreCase) ||
            new[]{".planb-owned.ini",".fork-shortcut.lnk","RemovePlanBWindows.exe"}.Contains(path,StringComparer.OrdinalIgnoreCase);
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
            foreach(string required in new[]{"PlanBDesktop.exe","PlanBDesktop.dll","PlanBDesktop.deps.json","PlanBDesktop.runtimeconfig.json","PlanB.Cli.exe","PlanB.Cli.dll","PlanB.Cli.deps.json","PlanB.Cli.runtimeconfig.json","LICENSE","LICENSES/Apache-2.0.txt","LICENSES/GPL-3.0.txt","LICENSES/Tomlyn-BSD-2-Clause.txt"})
                PhysicalDesktopPolicy.Require(result.ContainsKey(required),"installed-payload-required-file");
            foreach(string app in new[]{"PlanBDesktop.exe","PlanB.Cli.exe"})PhysicalDesktopPolicy.Require(files.EnumerateArray().Single(x=>x.GetProperty("path").GetString().Replace('\\','/')==app).GetProperty("architecture").GetString()=="AMD64","installed-apphost-amd64");
            return result;
        }
        public static bool OwnershipIniMatches(IEnumerable<string> lines,IEnumerable<string> payload)
        {
            if(lines==null || payload==null)return false;
            var entries=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool files=false, package=false, schema=false, appHost=false;
            foreach(string raw in lines)
            {
                if(raw==null)return false;
                string line=raw.Trim();if(line.Length==0)continue;
                if(!files){if(line!="[Files]")return false;files=true;continue;}
                if(package)
                {
                    if(!schema && line=="Schema=1")schema=true;
                    else if(!appHost && line=="AppHost=PlanBDesktop.exe")appHost=true;
                    else return false;
                    continue;
                }
                if(line=="[Package]"){package=true;continue;}
                int equals=line.LastIndexOf('=');if(equals<=0 || line[(equals+1)..]!="1")return false;
                string path=line[..equals].Replace('\\','/');if(!SafePayloadPath(path) || !entries.Add(path))return false;
            }
            return schema && appHost && entries.Contains("PlanBDesktop.exe") &&
                entries.SetEquals(payload.Select(x=>x.Replace('\\','/')));
        }
        public static bool OwnershipRegistrationMatches(RegistryKey owner)
        {
            if(owner==null || owner.SubKeyCount!=0 || owner.ValueCount!=2)return false;
            foreach(string name in new[]{"ShortcutDecided","DesktopStartupReceiptSchema"})
                if(owner.GetValue(name) is not int value || value!=1 || owner.GetValueKind(name)!=RegistryValueKind.DWord)return false;
            return true;
        }
        public static string PayloadPath(string root,string relative)
        {
            PhysicalDesktopPolicy.Require(SafePayloadPath(relative),"installed-relative-path");
            return PhysicalDesktopPolicy.Within(root,relative.Replace('/',Path.DirectorySeparatorChar).Replace('\\',Path.DirectorySeparatorChar));
        }
        public static bool SameInventory(IReadOnlyDictionary<string,string> a,IReadOnlyDictionary<string,string> b)=>a!=null && b!=null && a.Count==b.Count && a.All(x=>b.TryGetValue(x.Key,out var hash) && string.Equals(hash,x.Value,StringComparison.OrdinalIgnoreCase));
    }

    public sealed class InstalledPackage
    {
        public IReadOnlyDictionary<string,string> Payload { get; }
        public string Version { get; }
        public int ManagedImagesChecked { get; private set; }
        private InstalledPackage(IReadOnlyDictionary<string,string> payload,string version){Payload=payload;Version=version;}
        private static JsonDocument Read(PhysicalReview review,string relative,string hash)
        {
            string path=PhysicalDesktopPolicy.Within(review.Workspace,relative);
            PhysicalDesktopPolicy.Require(new FileInfo(path).Length is >0 and <=16777216 && string.Equals(PhysicalInstalledPolicy.HashFile(path),hash,StringComparison.OrdinalIgnoreCase),"installed-artifact-hash");
            return JsonDocument.Parse(File.ReadAllBytes(path));
        }
        public static InstalledPackage Verify(PhysicalReview review)
        {
            PhysicalDesktopPolicy.Require(review.Scenario=="InstalledRecovery","installed-scenario");
            PhysicalDesktopPolicy.Require(new[]{review.Installer,review.PackageManifest,review.ReleaseManifest,review.Sbom,review.PackageChecksums}.Select(path=>Path.GetDirectoryName(PhysicalDesktopPolicy.Within(review.Workspace,path))).Distinct(StringComparer.OrdinalIgnoreCase).Count()==1,"installed-artifact-directory");
            using var release=Read(review,review.ReleaseManifest,review.ReleaseManifestSha256);var r=release.RootElement;
            PhysicalDesktopPolicy.Require(r.GetProperty("profile").GetString()=="x64" && r.GetProperty("framework").GetString()=="net10.0-windows" && r.GetProperty("runtime").GetString()=="win-x64" &&
                r.GetProperty("source").GetProperty("revision").GetString()==review.Head && !r.GetProperty("source").GetProperty("dirty").GetBoolean() && !r.GetProperty("publicReleaseAllowed").GetBoolean() &&
                r.GetProperty("signing").GetProperty("status").GetString()=="unsigned","installed-release-provenance");
            string installer=PhysicalDesktopPolicy.Within(review.Workspace,review.Installer);
            PhysicalDesktopPolicy.Require(Path.GetFileName(installer)==r.GetProperty("installer").GetProperty("path").GetString() &&
                string.Equals(r.GetProperty("installer").GetProperty("sha256").GetString(),review.InstallerSha256,StringComparison.OrdinalIgnoreCase) &&
                string.Equals(PhysicalInstalledPolicy.HashFile(installer),review.InstallerSha256,StringComparison.OrdinalIgnoreCase),"installed-installer-identity");
            var payload=PhysicalInstalledPolicy.ValidatePayload(r.GetProperty("files"));
            using var package=Read(review,review.PackageManifest,review.PackageManifestSha256);var p=package.RootElement;
            string version=p.GetProperty("version").GetString();
            PhysicalDesktopPolicy.Require(Regex.IsMatch(version??"",@"\A[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+\z") && p.GetProperty("profile").GetString()=="x64" &&
                string.Equals(p.GetProperty("sha256").GetString(),review.InstallerSha256,StringComparison.OrdinalIgnoreCase),"installed-package-provenance");
            var inputs=p.GetProperty("inputs").EnumerateArray().ToDictionary(x=>x.GetProperty("path").GetString().Replace('\\','/'),x=>x.GetProperty("sha256").GetString(),StringComparer.OrdinalIgnoreCase);
            PhysicalDesktopPolicy.Require(PhysicalInstalledPolicy.SameInventory(payload,inputs),"installed-package-release-inventory");
            string binaries=PhysicalDesktopPolicy.Within(review.Workspace,review.Binaries);
            foreach(var file in payload)PhysicalDesktopPolicy.Require(string.Equals(PhysicalInstalledPolicy.HashFile(PhysicalInstalledPolicy.PayloadPath(binaries,file.Key)),file.Value,StringComparison.OrdinalIgnoreCase),"installed-reviewed-publish-hash");
            using var sbom=Read(review,review.Sbom,review.SbomSha256);var bom=sbom.RootElement;
            PhysicalDesktopPolicy.Require(bom.GetProperty("bomFormat").GetString()=="CycloneDX","installed-sbom-format");
            var bomFiles=bom.GetProperty("components").EnumerateArray().Where(x=>x.GetProperty("type").GetString()=="file").ToDictionary(x=>x.GetProperty("name").GetString().Replace('\\','/'),x=>x.GetProperty("hashes").EnumerateArray().Single(h=>h.GetProperty("alg").GetString()=="SHA-256").GetProperty("content").GetString(),StringComparer.OrdinalIgnoreCase);
            PhysicalDesktopPolicy.Require(PhysicalInstalledPolicy.SameInventory(payload,bomFiles),"installed-sbom-payload");
            string checksums=PhysicalDesktopPolicy.Within(review.Workspace,review.PackageChecksums);
            PhysicalDesktopPolicy.Require(string.Equals(PhysicalInstalledPolicy.HashFile(checksums),review.PackageChecksumsSha256,StringComparison.OrdinalIgnoreCase),"installed-checksums-pin");
            var wanted=new Dictionary<string,string>(StringComparer.Ordinal){[Path.GetFileName(installer)]=review.InstallerSha256,[Path.GetFileName(review.ReleaseManifest)]=review.ReleaseManifestSha256,[Path.GetFileName(review.Sbom)]=review.SbomSha256};
            string[] lines=File.ReadAllLines(checksums);PhysicalDesktopPolicy.Require(lines.Length==3,"installed-checksums-inventory");
            foreach(string line in lines){var m=Regex.Match(line,@"\A([a-f0-9]{64})  ([A-Za-z0-9._-]+)\z");PhysicalDesktopPolicy.Require(m.Success && wanted.Remove(m.Groups[2].Value,out var hash) && string.Equals(hash,m.Groups[1].Value,StringComparison.OrdinalIgnoreCase),"installed-checksum");}
            PhysicalDesktopPolicy.Require(wanted.Count==0,"installed-checksums-complete");
            var result=new InstalledPackage(payload,version);
            foreach(var file in payload.Where(x=>Path.GetExtension(x.Key) is ".dll" or ".exe"))
            {
                using var stream=File.OpenRead(PhysicalInstalledPolicy.PayloadPath(binaries,file.Key));using var image=new PEReader(stream);
                PhysicalDesktopPolicy.Require(image.PEHeaders.PEHeader!=null,"installed-payload-pe-image");
                if(!image.HasMetadata)continue;var metadata=image.GetMetadataReader();result.ManagedImagesChecked++;
                foreach(var type in metadata.TypeDefinitions)
                {
                    var definition=metadata.GetTypeDefinition(type);string ns=metadata.GetString(definition.Namespace),name=metadata.GetString(definition.Name);
                    PhysicalDesktopPolicy.Require(!ns.StartsWith("PlanBDesktop.Testing",StringComparison.Ordinal) &&
                        !Regex.IsMatch(name,@"DesktopWatchProbe|PhysicalWatch|NativeDpiObservation|RecoveryFixture|CliFixture",RegexOptions.IgnoreCase),"installed-payload-test-hook-type");
                }
                foreach(var reference in metadata.AssemblyReferences)
                    PhysicalDesktopPolicy.Require(!Regex.IsMatch(metadata.GetString(metadata.GetAssemblyReference(reference).Name),@"CSharp\.Scripting|Jint|MoonSharp|ClearScript|ComponentHost",RegexOptions.IgnoreCase),"installed-payload-test-or-script-reference");
            }
            return result;
        }
    }
}
