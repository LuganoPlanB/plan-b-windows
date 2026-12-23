// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Common;
using CairoDesktop.Testing.Physical;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CairoDesktop.Testing
{
    internal sealed class InstalledRecoveryOwnership
    {
        internal const string Broken="schema=1\nclock.format=[\n";
        internal const string MissingWidget="schema=1\n[menubar]\nleft=['plan-b','programs','installed-missing-widget']\n";
        private readonly PhysicalReview review;
        private readonly InstalledPackage package;
        private readonly int controller=Environment.ProcessId;
        private readonly long controllerStart;
        private readonly Dictionary<string,byte[]> seed=new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string,string> generatedInstall=new(StringComparer.OrdinalIgnoreCase);
        private readonly object shellBefore,startupBefore;
        internal readonly string Install,App,Cli,Shortcut;
        internal readonly HashSet<int> AppPids=new();
        internal bool ProfileCreated,InstallVerified,UninstallVerified,RetentionVerified;
        internal InstalledRecoveryOwnership(PhysicalReview review,InstalledPackage package)
        {
            this.review=review;this.package=package;using var self=Process.GetCurrentProcess();controllerStart=self.StartTime.ToUniversalTime().Ticks;
            Install=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","PlanB.Windows");
            App=Path.Combine(Install,"CairoDesktop.exe");Cli=Path.Combine(Install,"PlanB.Cli.exe");
            Shortcut=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Plan-B Windows.lnk");
            shellBefore=ReadValue("Software\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon","Shell");
            startupBefore=ReadValue("Software\\Microsoft\\Windows\\CurrentVersion\\Run","PlanB.Windows");
        }
        private static object ReadValue(string path,string name) => new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine}.Select(hive=>new[]{RegistryView.Registry64,RegistryView.Registry32}.Select(view=>ReadRegistryValue(hive,view,path,name)).ToArray()).ToArray();
        private static object ReadRegistryValue(RegistryHive hive,RegistryView view,string path,string name)
        {
            using var root=RegistryKey.OpenBaseKey(hive,view);using var key=root.OpenSubKey(path);
            bool exists=key?.GetValueNames().Contains(name,StringComparer.OrdinalIgnoreCase)==true;
            return new{exists,kind=exists?key.GetValueKind(name).ToString():null,value=exists?key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames):null};
        }
        private static bool RegistryAbsent(string path)
        {
            foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
            {using var root=RegistryKey.OpenBaseKey(hive,view);using var key=root.OpenSubKey(path);if(key!=null)return false;}
            return true;
        }
        private static bool Absent(string path){PhysicalDesktopPolicy.RejectLinks(path);return !Directory.Exists(path)&&!File.Exists(path);}
        internal bool RegistrationsUnchanged()=>JsonSerializer.Serialize(shellBefore)==JsonSerializer.Serialize(ReadValue("Software\\Microsoft\\Windows NT\\CurrentVersion\\Winlogon","Shell")) &&
            JsonSerializer.Serialize(startupBefore)==JsonSerializer.Serialize(ReadValue("Software\\Microsoft\\Windows\\CurrentVersion\\Run","PlanB.Windows"));
        internal InstalledInitialState InitialState()
        {
            string local=Path.GetDirectoryName(review.ProfileLocalDirectory),roaming=Path.GetDirectoryName(review.ProfileRoamingDirectory);
            bool auto=new[]{Path.Combine(local,"Cairo Desktop"),Path.Combine(local,"CairoShell.Dev"),Path.Combine(roaming,"CairoShell.Dev"),Path.Combine(roaming,"CairoAppConfig.xml"),Path.Combine(roaming,"CairoStacksConfig.xml")}.All(Absent);
            bool process=false;foreach(var p in Process.GetProcessesByName("CairoDesktop"))using(p){process=true;}
            bool mutex=System.Threading.Mutex.TryOpenExisting("PlanB.Windows",out var existing);existing?.Dispose();
            return new(){InstallAbsent=Absent(Install),RegistryAbsent=RegistryAbsent("Software\\PlanB.Windows"),UninstallRegistryAbsent=RegistryAbsent("Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PlanB.Windows"),
                ShortcutAbsent=Absent(Shortcut)&&Absent(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),"Plan-B Windows.lnk")),ProfilesAbsent=Absent(review.ProfileLocalDirectory)&&Absent(review.ProfileRoamingDirectory),AutoImportAbsent=auto,NoAppOrMutex=!process&&!mutex&&StartupAbsent(),PackageVerified=true};
        }
        private static bool StartupAbsent()
        {
            foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine})foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32})
            {using var root=RegistryKey.OpenBaseKey(hive,view);using var key=root.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Run");if(key?.GetValueNames().Contains("PlanB.Windows",StringComparer.OrdinalIgnoreCase)==true)return false;}
            return true;
        }
        internal void CreateProfile()
        {
            var definition=PhysicalOwnedProfile.ReadSeed(review);
            PhysicalOwnedProfile.Create(review);ProfileCreated=true;
            foreach(var file in definition.Files)
            {
                string root=file.Area=="local"?review.ProfileLocalDirectory:review.ProfileRoamingDirectory;
                seed.Add(PhysicalDesktopPolicy.Within(root,file.Path),System.Text.Encoding.UTF8.GetBytes(file.Content));
            }
            VerifyProfile(false);
        }
        internal void VerifyMarker()
        {
            string path=Path.Combine(review.ProfileLocalDirectory,"physical-desktop-owner.json");PhysicalDesktopPolicy.RejectLinks(path);
            using var d=JsonDocument.Parse(File.ReadAllBytes(path));var p=d.RootElement;
            PhysicalDesktopPolicy.Require(p.GetProperty("reviewDigest").GetString()==review.Digest && p.GetProperty("RunId").GetString()==review.RunId && p.GetProperty("pid").GetInt32()==controller &&
                p.GetProperty("startTicksUtc").GetInt64()==controllerStart,"installed-profile-owner");
        }
        internal string AliasLabel()
        {
            var state=new AliasEditorStore(Path.Combine(review.ProfileRoamingDirectory,"config")).ReadAsync().GetAwaiter().GetResult();
            PhysicalDesktopPolicy.Require(state.Diagnostic==null && state.Aliases?.Executables.Count==1 && state.Aliases.Aumids.Count==0 &&
                state.Aliases.Executables.TryGetValue(PhysicalInstalledPolicy.SyntheticExecutable,out var alias) && alias is PhysicalInstalledPolicy.InitialAlias or PhysicalInstalledPolicy.EditedAlias,"installed-synthetic-alias-map");
            return state.Aliases.Executables[PhysicalInstalledPolicy.SyntheticExecutable];
        }
        private bool SettingsMatch(byte[] actual,byte[] expected)
        {
            using var raw=JsonDocument.Parse(actual);
            var allowed=typeof(Settings).GetProperties(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public).Where(p=>!Attribute.IsDefined(p,typeof(System.Text.Json.Serialization.JsonIgnoreAttribute))).Select(p=>p.Name).ToHashSet(StringComparer.Ordinal);
            if(raw.RootElement.ValueKind!=JsonValueKind.Object || raw.RootElement.EnumerateObject().Any(p=>!allowed.Contains(p.Name)))return false;
            var a=JsonSerializer.Deserialize<Settings>(actual);var b=JsonSerializer.Deserialize<Settings>(expected);
            return JsonSerializer.Serialize(a)==JsonSerializer.Serialize(b);
        }
        private List<string> ProfileFiles(bool stopped)
        {
            var files=new List<string>();var allowedDirectories=new HashSet<string>(StringComparer.OrdinalIgnoreCase){review.ProfileLocalDirectory,review.ProfileRoamingDirectory,Path.Combine(review.ProfileLocalDirectory,"Logs"),Path.Combine(review.ProfileRoamingDirectory,"config")};
            foreach(string root in new[]{review.ProfileLocalDirectory,review.ProfileRoamingDirectory})
            {
                var pending=new Stack<string>();pending.Push(root);
                while(pending.Count>0)
                {
                    string dir=pending.Pop();PhysicalDesktopPolicy.RejectLinks(dir);
                    foreach(string path in Directory.EnumerateFileSystemEntries(dir))
                    {
                        PhysicalDesktopPolicy.RejectLinks(path);
                        if(Directory.Exists(path)){PhysicalDesktopPolicy.Require(allowedDirectories.Contains(path),"installed-profile-unknown-directory");pending.Push(path);continue;}
                        bool known=seed.ContainsKey(path) || path==Path.Combine(review.ProfileLocalDirectory,"physical-desktop-owner.json") ||
                            path==Path.Combine(review.ProfileRoamingDirectory,"config","aliases.toml.bak") ||
                            new[]{"lifecycle.jsonl","lifecycle.jsonl.previous","recovery-state.json","recovery-state.json.tmp"}.Any(leaf=>path==Path.Combine(review.ProfileLocalDirectory,leaf)) ||
                            Path.GetDirectoryName(path)==Path.Combine(review.ProfileLocalDirectory,"Logs") && Regex.IsMatch(Path.GetFileName(path),@"\A[0-9]{2}-[0-9]{2}-[0-9]{4}(?:-Backup)?\.log\z") ||
                            !stopped && Path.GetDirectoryName(path)==Path.Combine(review.ProfileRoamingDirectory,"config") && Regex.IsMatch(Path.GetFileName(path),@"\A\.aliases-[a-f0-9]{32}\.tmp\z");
                        PhysicalDesktopPolicy.Require(known && new FileInfo(path).Length<=4*1024*1024,"installed-profile-unknown-file");files.Add(path);
                        PhysicalDesktopPolicy.Require(files.Count<=32,"installed-profile-file-cap");
                    }
                }
            }
            return files;
        }
        internal void VerifyProfile(bool stopped)
        {
            VerifyMarker();ProfileFiles(stopped);
            foreach(var item in seed)
            {
                byte[] current=File.ReadAllBytes(item.Key);
                if(Path.GetFileName(item.Key)=="settings.json")PhysicalDesktopPolicy.Require(SettingsMatch(current,item.Value),"installed-settings-preserved");
                else if(item.Key==Path.Combine(review.ProfileRoamingDirectory,"config","aliases.toml"))AliasLabel();
                else if(item.Key==Path.Combine(review.ProfileRoamingDirectory,"config","desktop.toml"))PhysicalDesktopPolicy.Require(new[]{System.Text.Encoding.UTF8.GetString(item.Value),Broken,MissingWidget}.Contains(System.Text.Encoding.UTF8.GetString(current),StringComparer.Ordinal),"installed-owned-config-content");
                else PhysicalDesktopPolicy.Require(current.SequenceEqual(item.Value),"installed-import-and-data-preserved");
            }
            string backup=Path.Combine(review.ProfileRoamingDirectory,"config","aliases.toml.bak");
            if(File.Exists(backup))PhysicalDesktopPolicy.Require(File.ReadAllBytes(backup).SequenceEqual(seed[Path.Combine(review.ProfileRoamingDirectory,"config","aliases.toml")]),"installed-alias-backup-preserved");
            if(stopped)
            {
                foreach(string file in new[]{"lifecycle.jsonl","lifecycle.jsonl.previous"}.Select(n=>Path.Combine(review.ProfileLocalDirectory,n)).Where(File.Exists))
                    foreach(string line in File.ReadLines(file))
                    {using var d=JsonDocument.Parse(line);PhysicalDesktopPolicy.Require(AppPids.Contains(d.RootElement.GetProperty("process").GetInt32()),"installed-journal-owned-process");}
                string state=Path.Combine(review.ProfileLocalDirectory,"recovery-state.json");if(File.Exists(state))
                {using var d=JsonDocument.Parse(File.ReadAllBytes(state));PhysicalDesktopPolicy.Require(d.RootElement.EnumerateObject().All(p=>p.Name is "WindowUtc" or "Attempts" or "Recovery") && d.RootElement.GetProperty("Attempts").GetInt32() is >=0 and <=3,"installed-owned-recovery-state");}
                PhysicalDesktopPolicy.Require(!File.Exists(state+".tmp"),"installed-profile-pending-writer");
            }
        }
        internal Dictionary<string,string> ProfileSnapshot()
        {VerifyProfile(true);return ProfileFiles(true).ToDictionary(p=>p,PhysicalInstalledPolicy.HashFile,StringComparer.OrdinalIgnoreCase);}
        internal void WriteConfig(string text)
        {VerifyProfile(false);string path=Path.Combine(review.ProfileRoamingDirectory,"config","desktop.toml");File.WriteAllText(path,text);}
        internal void RepairConfiguration()
        {
            VerifyProfile(true);File.WriteAllBytes(Path.Combine(review.ProfileRoamingDirectory,"config","desktop.toml"),seed[Path.Combine(review.ProfileRoamingDirectory,"config","desktop.toml")]);
            string state=Path.Combine(review.ProfileLocalDirectory,"recovery-state.json");if(File.Exists(state)){using(var d=JsonDocument.Parse(File.ReadAllBytes(state)))PhysicalDesktopPolicy.Require(d.RootElement.GetProperty("Recovery").GetBoolean(),"installed-owned-recovery-marker");File.Delete(state);}
        }
        internal void VerifyInstalled(bool acquire=false)
        {
            PhysicalDesktopPolicy.RejectLinks(Install);
            var directories=new HashSet<string>(StringComparer.OrdinalIgnoreCase){Install};
            foreach(string relative in package.Payload.Keys)
                for(string parent=Path.GetDirectoryName(PhysicalInstalledPolicy.PayloadPath(Install,relative));parent!=null && !directories.Contains(parent);parent=Path.GetDirectoryName(parent))directories.Add(parent);
            var found=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);var pending=new Stack<string>();pending.Push(Install);
            while(pending.Count>0)foreach(string path in Directory.EnumerateFileSystemEntries(pending.Pop()))
            {
                PhysicalDesktopPolicy.RejectLinks(path);if(Directory.Exists(path)){PhysicalDesktopPolicy.Require(directories.Contains(path),"installed-unknown-payload-directory");pending.Push(path);continue;}
                string rel=Path.GetRelativePath(Install,path).Replace('\\','/');found.Add(rel,PhysicalInstalledPolicy.HashFile(path));
            }
            foreach(var file in package.Payload)PhysicalDesktopPolicy.Require(found.Remove(file.Key,out var hash) && string.Equals(hash,file.Value,StringComparison.OrdinalIgnoreCase),"installed-shipping-payload-matches");
            foreach(string extra in new[]{".planb-owned.ini",".fork-shortcut.lnk","RemovePlanBWindows.exe"})
            {
                PhysicalDesktopPolicy.Require(found.Remove(extra,out var hash),"installed-owned-bookkeeping");
                if(acquire)generatedInstall.Add(extra,hash);else PhysicalDesktopPolicy.Require(generatedInstall.TryGetValue(extra,out var expected)&&hash==expected,"installed-bookkeeping-unchanged");
            }
            PhysicalDesktopPolicy.Require(found.Count==0,"installed-unknown-payload-file");
            PhysicalDesktopPolicy.Require(PhysicalInstalledPolicy.OwnershipIniMatches(File.ReadAllLines(Path.Combine(Install,".planb-owned.ini")),package.Payload.Keys),"installed-ownership-inventory");
            PhysicalDesktopPolicy.Require(File.Exists(Shortcut) && PhysicalInstalledPolicy.HashFile(Shortcut)==generatedInstall[".fork-shortcut.lnk"],"installed-owned-shortcut");
            using var root=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry64);using var key=root.OpenSubKey("Software\\PlanB.Windows");using var owner=root.OpenSubKey("Software\\PlanB.Windows\\Ownership");using var uninstall=root.OpenSubKey("Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PlanB.Windows");
            PhysicalDesktopPolicy.Require(key!=null && PhysicalDesktopPolicy.SamePath(key.GetValue("Install_Dir") as string,Install) && key.GetValueNames().SequenceEqual(new[]{"Install_Dir"},StringComparer.OrdinalIgnoreCase) &&
                key.GetSubKeyNames().SequenceEqual(new[]{"Ownership"},StringComparer.OrdinalIgnoreCase) && owner?.ValueCount==1 && owner.GetValue("ShortcutDecided") is int value && value==1 && owner.SubKeyCount==0 &&
                uninstall!=null && uninstall.GetValueNames().ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(new[]{"DisplayName","DisplayIcon","DisplayVersion","UninstallString","Publisher","NoModify","NoRepair"}) && uninstall.SubKeyCount==0 &&
                uninstall.GetValue("DisplayName") as string=="Plan-B Windows" && uninstall.GetValue("DisplayVersion") as string==package.Version && uninstall.GetValue("Publisher") as string=="Plan-B foundation" &&
                uninstall.GetValue("DisplayIcon") as string=="\""+Path.Combine(Install,"RemovePlanBWindows.exe")+"\"" && uninstall.GetValue("UninstallString") as string=="\""+Path.Combine(Install,"RemovePlanBWindows.exe")+"\"" &&
                uninstall.GetValue("NoModify") is int noModify && noModify==1 && uninstall.GetValue("NoRepair") is int noRepair && noRepair==1,"installed-owned-registration");
            PhysicalDesktopPolicy.Require(RegistrationsUnchanged(),"installed-no-shell-or-startup-changes");InstallVerified=true;
        }
        internal bool Removed()=>Absent(Install) && RegistryAbsent("Software\\PlanB.Windows") && RegistryAbsent("Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\PlanB.Windows") && Absent(Shortcut);
        internal void DeleteBeforeInstallerLaunchVerified(bool attempted)
        {
            PhysicalDesktopPolicy.ValidateConsole(review,PhysicalDesktopNative.ReadIdentity(),false,false);
            PhysicalOwnedProfile.Verify(review,controller,controllerStart,false);
            var absence=InitialState();var proof=new InstalledCleanupState{OwnedReceipt=ProfileCreated,WritersStopped=absence.NoAppOrMutex,KnownContents=true,RegistrationsUnchanged=RegistrationsUnchanged()};
            PhysicalDesktopPolicy.Require(PhysicalInstalledPolicy.CanRemoveBeforeInstallerLaunch(review,attempted,absence,proof),"installed-prelaunch-profile-removal-not-authorized");
            PhysicalOwnedProfile.DeleteVerified(review,controller,controllerStart,false);ProfileCreated=false;
        }
        internal void DeleteProfileVerified(bool stopped)
        {
            VerifyProfile(true);var snapshot=ProfileSnapshot();var proof=new InstalledCleanupState{OwnedReceipt=true,WritersStopped=stopped,KnownContents=true,UninstallComplete=UninstallVerified,RetentionVerified=RetentionVerified};
            PhysicalDesktopPolicy.Require(PhysicalInstalledPolicy.CanRemoveSyntheticProfile(proof),"installed-profile-removal-not-authorized");
            foreach(var entry in snapshot){PhysicalDesktopPolicy.Require(PhysicalInstalledPolicy.HashFile(entry.Key)==entry.Value,"installed-profile-raced-before-remove");File.Delete(entry.Key);}
            foreach(string dir in new[]{Path.Combine(review.ProfileLocalDirectory,"Logs"),Path.Combine(review.ProfileRoamingDirectory,"config"),review.ProfileLocalDirectory,review.ProfileRoamingDirectory})if(Directory.Exists(dir)){PhysicalDesktopPolicy.RejectLinks(dir);Directory.Delete(dir,false);}
            ProfileCreated=false;
        }
    }
}
