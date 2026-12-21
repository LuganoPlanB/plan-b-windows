using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.ShellFolders;
using ManagedShell.ShellFolders.Interfaces;
using System;
using ApplicationIdentity = CairoDesktop.Common.ApplicationIdentity;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Data;

namespace CairoDesktop.AppGrabber
{
    public class AppGrabberService : DependencyObject, IAppGrabber, IDisposable
    {
        // TODO: Do something better than static properties here

        private static DependencyProperty programsListProperty = DependencyProperty.Register("ProgramsList", typeof(List<ApplicationInfo>), typeof(AppGrabberService), new PropertyMetadata(new List<ApplicationInfo>()));

        public static AppGrabberUI uiInstance;

        private static readonly object storeAppFetchLock = new object();

        private static readonly string[] excludedNames = { "documentation", "help", "install", "more info", "read me", "read first", "readme", "remove", "setup", "what's new", "support", "on the web", "safe mode" };

        public static readonly string[] ExecutableExtensions = {
                ".exe",
                ".bat",
                ".com",
                ".lnk",
                ".msc",
                ".appref-ms",
                ".url"
            };

        private static readonly string[] searchLocations = {
                ShellHelper.UsersStartMenuPath,
                ShellHelper.AllUsersStartMenuPath
        };

        public CategoryList CategoryList { get; set; }

        public List<ApplicationInfo> ProgramList
        {
            get
            {
                ProgramList = GetApps();
                var retObject = GetValue(programsListProperty) as List<ApplicationInfo>;

                return retObject;
            }
            private set
            {
                if (Dispatcher.CheckAccess())
                {
                    SetValue(programsListProperty, value);
                }
                else
                {
                    Dispatcher.Invoke((Action)(() => ProgramList = value), null);
                }
            }
        }

        public List<ApplicationInfo> NewApps { get; private set; }

        public Category QuickLaunch
        {
            get
            {
                return CategoryList.GetSpecialCategory(AppCategoryType.QuickLaunch);
            }
        }

        public string ConfigFile { get; set; }

        public QuickLaunchManager QuickLaunchManager { get; set; }
        private CatalogPersistence persistence;
        private CategoryList lastValid;
        private readonly Action<CatalogSaveResult> notify;
        private readonly Func<string, string> readStoreEntryPoint;
        public CatalogSaveResult LastSaveResult { get; private set; } = new CatalogSaveResult(CatalogSaveStatus.Unchanged);
        public event EventHandler<CatalogSaveResult> EditCompleted;

        public AppGrabberService()
            : this(null, result => CairoMessage.Show(result.Message, DisplayString.sProgramsMenu, MessageBoxButton.OK, CairoMessageImage.Warning)) { }

        public AppGrabberService(string configFile) : this(configFile, null) { }

        public AppGrabberService(string configFile, Action<CatalogSaveResult> notify)
            : this(configFile, notify, ReadStoreEntryPoint) { }

        internal AppGrabberService(string configFile, Action<CatalogSaveResult> notify, Func<string, string> readStoreEntryPoint)
        {
            this.notify = notify;
            this.readStoreEntryPoint = readStoreEntryPoint;
            ConfigFile = configFile ?? ApplicationIdentity.Profile.AppGrabberFile;

            Load();
            NewApps = new List<ApplicationInfo>();
            QuickLaunchManager = new QuickLaunchManager(this);
        }

        public void Load()
        {
            persistence = new CatalogPersistence(ConfigFile);
            CategoryList = persistence.Value;
            LegacyCatalogMetadata.Apply(CategoryList, readStoreEntryPoint);
            ShellLogger.Info($"AppGrabber: {persistence.Diagnostic}");
            // Only a genuinely new profile imports Windows pins.
            if (persistence.IsNew)
                getPinnedApps();
            lastValid = CatalogEditor.CreateDraft(CategoryList);
        }

        internal static string ReadStoreEntryPoint(string aumid) => EnvironmentHelper.IsWindows8OrBetter ?
            ManagedShell.UWPInterop.StoreAppHelper.AppList.GetAppByAumid(aumid)?.EntryPoint : null;

        public void Save()
        {
            SaveCatalog();
        }

        public CatalogSaveResult SaveCatalog()
            => PublishResult(CommitCatalog());

        internal CatalogSaveResult CommitCatalog()
        {
            var result = persistence.Save(CategoryList);
            if (result.Succeeded) lastValid = CatalogEditor.CreateDraft(CategoryList);
            else new CatalogEditor(CategoryList).Restore(lastValid);
            return result;
        }

        internal CatalogSaveResult PublishResult(CatalogSaveResult result)
        {
            LastSaveResult = result;
            EditCompleted?.Invoke(this, result);
            if (!result.Succeeded) notify?.Invoke(result);
            return result;
        }

        private void getPinnedApps()
        {
            // add Windows taskbar pinned apps to QuickLaunch
            string pinnedPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) + @"\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar";

            if (ShellHelper.Exists(pinnedPath))
                QuickLaunch.AddRange(generateAppList(pinnedPath));
        }

        public List<ApplicationInfo> GetApps()
        {
            List<List<ApplicationInfo>> listsToMerge = new List<List<ApplicationInfo>>();
            foreach (string location in searchLocations)
            {
                listsToMerge.Add(generateAppList(location));
            }

            listsToMerge.Add(getStoreApps());

            return mergeLists(listsToMerge);
        }

        private List<ApplicationInfo> getStoreApps()
        {
            List<ApplicationInfo> storeApps = new List<ApplicationInfo>();

            if (!EnvironmentHelper.IsWindows8OrBetter || EnvironmentHelper.IsServerCore)
            {
                // Package management components are not available before Windows 8 or on Server Core installations
                // Just return an empty list
                return storeApps;
            }

            // Because this is a singleton collection, add a lock in case multiple threads are calling at once
            lock (storeAppFetchLock)
            {
                // Fetch all store apps
                ManagedShell.UWPInterop.StoreAppHelper.AppList.FetchApps();

                foreach (ManagedShell.UWPInterop.StoreApp app in ManagedShell.UWPInterop.StoreAppHelper.AppList)
                {
                    ApplicationInfo ai = ApplicationInfo.FromStoreApp(app);

                    if (ai.Name != "")
                        storeApps.Add(ai);
                }
            }

            return storeApps;
        }

        internal static IReadOnlyList<string> RegisteredApplicationIds()
        {
            if (!EnvironmentHelper.IsWindows8OrBetter || EnvironmentHelper.IsServerCore) return Array.Empty<string>();
            lock (storeAppFetchLock)
            {
                ManagedShell.UWPInterop.StoreAppHelper.AppList.FetchApps();
                // Only exact registration identity leaves this adapter. DisplayName,
                // entry-point text and shortcut discovery never enter suggestions.
                var ids = new List<string>();
                foreach (ManagedShell.UWPInterop.StoreApp app in ManagedShell.UWPInterop.StoreAppHelper.AppList)
                {
                    if (ids.Count > ApplicationDiscovery.MaximumSourceItems) break;
                    try { ids.Add(app.AppUserModelId); }
                    catch { ids.Add(null); } // one stale registration cannot hide other applications
                }
                return ids;
            }
        }

        private List<ApplicationInfo> generateAppList(string directory)
        {
            List<ApplicationInfo> rval = new List<ApplicationInfo>();
            ShellFolder folder = null;

            try
            {
                folder = new ShellFolder(directory, IntPtr.Zero, false, false);

                foreach (var file in folder.Files)
                {
                    if (file.IsFolder)
                    {
                        if (!file.Path.ToLower().EndsWith("\\startup"))
                            rval.AddRange(generateAppList(file.Path));
                    }
                    else
                    {
                        ApplicationInfo app = PathToApp(file.Path, file.DisplayName, false, false);
                        if (!ReferenceEquals(app, null))
                            rval.Add(app);
                    }
                }
            }
            catch (Exception)
            {
                ShellLogger.Warning("AppGrabber: operation unavailable.");
            }
            finally
            {
                folder?.Dispose();
            }

            return rval;
        }

        private string getAppParentDirectory(ApplicationInfo app)
        {
            if (app.IsStoreApp) return null;

            string parent = null;

            try
            {
                string path = app.Path;

                if (path.EndsWith(".lnk") && !ShellHelper.Exists(app.Path) && !string.IsNullOrEmpty(app.Target) && ShellHelper.Exists(app.Target))
                {
                    // Use target if the shortcut has been deleted
                    path = app.Target;
                }

                parent = Directory.GetParent(path).FullName;
            }
            catch (Exception)
            {
                ShellLogger.Warning("AppGrabber: operation unavailable.");
            }

            return parent;
        }

        public static ApplicationInfo PathToApp(string filePath, bool allowNonApps, bool allowExcludedNames)
        {
            string fileDisplayName = ShellHelper.GetDisplayName(filePath);

            if (filePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string fileDescription = FileVersionInfo.GetVersionInfo(filePath).FileDescription;
                    if (!string.IsNullOrEmpty(fileDescription))
                    {
                        fileDisplayName = fileDescription;
                    }
                }
                catch (Exception)
                {
                    ShellLogger.Warning("AppGrabber: operation unavailable.");
                }
            }

            return PathToApp(filePath, fileDisplayName, allowNonApps, allowExcludedNames);
        }

        public static ApplicationInfo PathToApp(string filePath, string fileDisplayName, bool allowNonApps, bool allowExcludedNames)
        {
            ApplicationInfo ai = new ApplicationInfo();
            ai.AllowRunAsAdmin = true;
            string fileExt = Path.GetExtension(filePath);

            if (!(allowNonApps || ExecutableExtensions.Contains(fileExt, StringComparer.OrdinalIgnoreCase)))
            {
                return null;
            }

            try
            {
                ai.Name = fileDisplayName;
                ai.Path = filePath;
                string target;

                if (fileExt.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        // Get the target from the link
                        IShellLink link = ShellLinkHelper.Load(IntPtr.Zero, filePath);

                        StringBuilder builder = new StringBuilder(260);
                        link.GetPath(builder, 260, out ManagedShell.ShellFolders.Structs.WIN32_FIND_DATA pfd, ManagedShell.ShellFolders.Enums.SLGP_FLAGS.SLGP_RAWPATH);

                        target = builder.ToString();
                        Marshal.FinalReleaseComObject(link);
                    }
                    catch (Exception)
                    {
                        ShellLogger.Warning("AppGrabber: operation unavailable.");
                        target = filePath;
                    }
                }
                else
                {
                    target = filePath;
                }

                ai.Target = target;

                // remove items that we can't execute.
                if (!allowNonApps)
                {
                    if (!string.IsNullOrEmpty(target) && !ExecutableExtensions.Contains(Path.GetExtension(target), StringComparer.OrdinalIgnoreCase))
                    {
                        return null;
                    }

                    // remove things that aren't apps (help, uninstallers, etc)
                    if (!allowExcludedNames)
                    {
                        foreach (string word in excludedNames)
                        {
                            if (ai.Name.ToLower().Contains(word))
                            {
                                return null;
                            }
                        }
                    }
                }

                return ai;
            }
            catch (Exception)
            {
                ShellLogger.Warning("AppGrabber: operation unavailable.");
                return null;
            }
        }

        private List<ApplicationInfo> mergeLists(List<List<ApplicationInfo>> listOfApplicationLists)
        {
            List<ApplicationInfo> rval = new List<ApplicationInfo>(listOfApplicationLists[0].Count);
            rval.AddRange(listOfApplicationLists[0]);
            for (int i = 1; i < listOfApplicationLists.Count; i++)
            {
                foreach (ApplicationInfo ai in listOfApplicationLists[i])
                {
                    if (!rval.Contains(ai))
                    {
                        rval.Add(ai);
                    }
                }
            }
            return rval;
        }

        public void ShowDialog()
        {
            try
            {
                if (uiInstance == null)
                {
                    uiInstance = new AppGrabberUI(this);
                    uiInstance.Show();
                }

                uiInstance.Activate();
            }
            catch (Exception)
            {
                ShellLogger.Warning("AppGrabber: operation unavailable.");
            }
        }

        public void LaunchProgram(ApplicationInfo app)
            => LaunchProgramWithOutcome(app);

        // Optional success-aware consumer. Existing callers retain the same
        // launch behavior; deferred elevation cannot report a synchronous win.
        public bool LaunchProgramWithOutcome(ApplicationInfo app) => LaunchProgramWithOutcome(app,
            (path, arguments, working) => ShellHelper.StartProcess(path, arguments, workingDirectory: working),
            id => ShellHelper.ActivateApplication(id), () => CairoMessage.Show(DisplayString.sError_FileNotFoundInfo,
                DisplayString.sError_OhNo, MessageBoxButton.OK, CairoMessageImage.Error), EnvironmentHelper.IsAppRunningAsShell);

        internal bool LaunchProgramWithOutcome(ApplicationInfo app, Func<string, string, string, bool> start,
            Func<string, bool> activate, Action unavailable, bool runningAsShell)
        {
            if (app == null)
            {
                return false;
            }

            // so that we only prompt to always run as admin if it's done consecutively
            if (app.AskAlwaysAdmin)
            {
                app.AskAlwaysAdmin = false;
                Save();
            }

            if (app.AllowRunAsAdmin && app.AlwaysAdmin)
            {
                LaunchProgramVerb(app, "runas");
                return false;
            }
            else if (runningAsShell && app.Target.ToLower().EndsWith("explorer.exe"))
            {
                // special case: if we are shell and launching explorer, give it a parameter so that it doesn't do shell things.
                bool launched = start(app.Path, ShellFolderPath.ComputerFolder.Value, null);
                if (!launched) unavailable();
                return launched;
            }
            else
            {
                // Store apps that are FullTrust can be activated, which works even without Explorer
                // Non-FullTrust apps will not launch without Explorer and will hang us, so don't use activation for them
                if (app.IsStoreApp && app.AllowRunAsAdmin)
                {
                    bool launched = activate(app.Target);
                    if (!launched) unavailable();
                    return launched;
                }
                else if (!start(app.Path, null, getAppParentDirectory(app)))
                {
                    // Retry with target if this is a shortcut
                    if (!app.Path.EndsWith(".lnk") || string.IsNullOrEmpty(app.Target) || !start(app.Target, null, getAppParentDirectory(app)))
                    {
                        unavailable(); return false;
                    }
                }
                return true;
            }
        }

        public void LaunchProgramVerb(ApplicationInfo app, string verb)
        {
            if (app == null)
            {
                return;
            }

            string path = app.Path;

            if (path.EndsWith(".lnk") && !ShellHelper.Exists(app.Path) && !string.IsNullOrEmpty(app.Target) && ShellHelper.Exists(app.Target))
            {
                // Use target if the shortcut has been deleted
                path = app.Target;
            }

            if (!ShellHelper.StartProcess(path, "", verb, getAppParentDirectory(app)))
            {
                CairoMessage.Show(DisplayString.sError_FileNotFoundInfo, DisplayString.sError_OhNo, MessageBoxButton.OK, CairoMessageImage.Error);
            }
        }

        public void LaunchProgramAdmin(ApplicationInfo app)
        {
            if (app == null)
            {
                return;
            }

            if (!app.AllowRunAsAdmin)
            {
                LaunchProgram(app);
                return;
            }

            if (!app.AlwaysAdmin && app.AskAlwaysAdmin)
            {
                app.AskAlwaysAdmin = false;
                Save();

                CairoMessage.Show(string.Format(DisplayString.sProgramsMenu_AlwaysAdminInfo, app.AccessibleName),
                    DisplayString.sProgramsMenu_AlwaysAdminTitle,
                    MessageBoxButton.YesNo, CairoMessageImage.Information,
                    result =>
                    {
                        if (result == true)
                        {
                            app.AlwaysAdmin = true;
                            Save();
                        }
                    });
            }
            else if (!app.AlwaysAdmin)
            {
                app.AskAlwaysAdmin = true;
                Save();
            }

            LaunchProgramVerb(app, "runas");
        }

        public void RemoveAppConfirm(ApplicationInfo app, CairoMessage.DialogResultDelegate resultCallback)
        {
            if (app == null || app.Category == null)
            {
                resultCallback?.Invoke(false);
                return;
            }

            string menu;
            if (app.Category.Type == AppCategoryType.QuickLaunch)
                menu = DisplayString.sAppGrabber_QuickLaunch;
            else
                menu = DisplayString.sProgramsMenu;

            CairoMessage.ShowOkCancel(string.Format(DisplayString.sProgramsMenu_RemoveInfo, app.AccessibleName, menu),
                DisplayString.sProgramsMenu_RemoveTitle, CairoMessageImage.Warning,
                DisplayString.sProgramsMenu_Remove, DisplayString.sInterface_Cancel,
                result =>
                {
                    result = CatalogEditor.Confirm(result, () => CatalogEditor.For(this).Delete(app));

                    resultCallback?.Invoke(result);
                });
        }

        public void RenameAppDialog(ApplicationInfo app, CairoMessage.DialogResultDelegate resultCallback)
        {
            if (app == null)
            {
                return;
            }

            Common.MessageControls.Input inputControl = new Common.MessageControls.Input();
            // An empty app draft avoids displaying private stored shortcut text and
            // avoids writing a resolved placeholder back when confirmation is passive.
            bool application = CatalogApplicationNames.IsApplication(app);
            inputControl.Initialize(application ? "" : app.Name);

            CairoMessage.ShowControl(string.Format(DisplayString.sProgramsMenu_RenameAppInfo, app.AccessibleName),
                string.Format(DisplayString.sProgramsMenu_RenameTitle, app.AccessibleName),
                app.GetIconImageSource(app.IsStoreApp ? IconSize.Jumbo : IconSize.ExtraLarge),
                app.IsStoreApp,
                inputControl,
                DisplayString.sInterface_Rename,
                DisplayString.sInterface_Cancel,
                (bool? result) =>
                {
                    result = CatalogEditor.Confirm(result, () => application && string.IsNullOrWhiteSpace(inputControl.Text) || RenameAndRefresh(app, inputControl.Text));

                    resultCallback?.Invoke(result);
                });
        }

        public void Rename(ApplicationInfo app, string newName)
            => RenameAndRefresh(app, newName);

        private bool RenameAndRefresh(ApplicationInfo app, string newName)
        {
            if (app == null)
            {
                return false;
            }

            if (!CatalogEditor.For(this).Rename(app, newName)) return false;

            CollectionViewSource.GetDefaultView(CategoryList.GetSpecialCategory(AppCategoryType.All)).Refresh();
            CollectionViewSource.GetDefaultView(app.Category).Refresh();
            return true;
        }

        public void ShowAppProperties(ApplicationInfo app)
        {
            if (app == null)
            {
                return;
            }

            if (app.IsStoreApp)
                CairoMessage.Show(DisplayString.sProgramsMenu_UWPInfo, app.AccessibleName, app.GetIconImageSource(IconSize.Jumbo), true);
            else
            {
                string path = app.Path;

                if (path.EndsWith(".lnk") && !ShellHelper.Exists(app.Path) && !string.IsNullOrEmpty(app.Target) && ShellHelper.Exists(app.Target))
                {
                    // Use target if the shortcut has been deleted
                    path = app.Target;
                }

                ShellHelper.ShowFileProperties(path);
            }
        }

        public bool CanAddPathToCategory(string fileName, AppCategoryType categoryType)
        {
            ApplicationInfo customApp = PathToApp(fileName, false, false);
            if (ReferenceEquals(customApp, null))
            {
                return false;
            }

            Category category = CategoryList.GetSpecialCategory(categoryType);
            return !category.Contains(customApp);
        }

        public void InsertByPath(string[] fileNames, int index, AppCategoryType categoryType)
        {
            var discovered = new List<ApplicationInfo>();
            foreach (string fileName in fileNames)
            {
                if (!ShellHelper.Exists(fileName))
                {
                    continue;
                }

                ApplicationInfo customApp = PathToApp(fileName, false, true);
                if (ReferenceEquals(customApp, null))
                {
                    continue;
                }

                discovered.Add(customApp);
            }

            CatalogEditor.For(this).Add(discovered, categoryType, index);
        }

        public void AddByPath(string fileName, AppCategoryType categoryType)
        {
            InsertByPath(new string[] { fileName }, -1, categoryType);
        }

        public void AddByPath(string[] fileNames, AppCategoryType categoryType)
        {
            InsertByPath(fileNames, -1, categoryType);
        }

        public void AddStoreApp(string appUserModelId, AppCategoryType categoryType)
        {
            var storeApp = ManagedShell.UWPInterop.StoreAppHelper.AppList.GetAppByAumid(appUserModelId);

            if (storeApp == null)
            {
                return;
            }

            ApplicationInfo ai = ApplicationInfo.FromStoreApp(storeApp);

            // add it
            if (!ReferenceEquals(ai, null))
            {
                CatalogEditor.For(this).Add(new[] { ai }, categoryType);
            }
        }

        public void Dispose()
        {
            QuickLaunchManager.Dispose();
            EditCompleted = null;
        }
    }

    public interface IAppGrabber
    {
        CategoryList CategoryList { get; set; }
        Category QuickLaunch { get; }
        List<ApplicationInfo> ProgramList { get; }
        QuickLaunchManager QuickLaunchManager { get; set; }
        List<ApplicationInfo> GetApps();

        void AddByPath(string[] fileNames, AppCategoryType categoryType);
        void AddByPath(string fileName, AppCategoryType categoryType);
        void AddStoreApp(string appUserModelId, AppCategoryType categoryType);
        void InsertByPath(string[] fileNames, int index, AppCategoryType categoryType);
        bool CanAddPathToCategory(string fileName, AppCategoryType categoryType);
        void LaunchProgram(ApplicationInfo app);
        void LaunchProgramAdmin(ApplicationInfo app);
        void LaunchProgramVerb(ApplicationInfo app, string verb);
        void RemoveAppConfirm(ApplicationInfo app, CairoMessage.DialogResultDelegate resultCallback);
        void RenameAppDialog(ApplicationInfo app, CairoMessage.DialogResultDelegate resultCallback);
        void Save();
        void ShowAppProperties(ApplicationInfo app);
        void ShowDialog();
    }
}
