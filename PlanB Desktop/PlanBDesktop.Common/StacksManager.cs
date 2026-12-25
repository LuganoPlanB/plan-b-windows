// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using ManagedShell.Common.SupportingClasses;
using ManagedShell.Interop;
using ManagedShell.ShellFolders;
using static ManagedShell.Interop.NativeMethods;

namespace PlanBDesktop.Common
{
    public class StacksManager : DependencyObject, IDisposable
    {
        private readonly string stackConfigFile;
        private StacksPersistence persistence;
        private bool hydrating;
        private readonly bool watchDevices;
        private readonly Dictionary<ShellFolder, string> persistedPaths = new Dictionary<ShellFolder, string>();
        private NativeWindowEx _messageWindow;
        private Dictionary<string, IntPtr> _notificationHandles = new Dictionary<string, IntPtr>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Microsoft.Win32.SafeHandles.SafeFileHandle> deviceHandles =
            new Dictionary<string, Microsoft.Win32.SafeHandles.SafeFileHandle>(StringComparer.OrdinalIgnoreCase);

        private InvokingObservableCollection<ShellFolder> _stackLocations = new InvokingObservableCollection<ShellFolder>(Application.Current?.Dispatcher ?? System.Windows.Threading.Dispatcher.CurrentDispatcher);
        private InvokingObservableCollection<ShellFolder> _removableDrives = new InvokingObservableCollection<ShellFolder>(Application.Current?.Dispatcher ?? System.Windows.Threading.Dispatcher.CurrentDispatcher);

        public InvokingObservableCollection<ShellFolder> StackLocations
        {
            get => _stackLocations;
            set
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.Invoke((Action)(() => StackLocations = value), null);
                    return;
                }

                _stackLocations = value;
            }
        }

        public InvokingObservableCollection<ShellFolder> RemovableDrives
        {
            get => _removableDrives;
            set
            {
                if (!Dispatcher.CheckAccess())
                {
                    Dispatcher.Invoke((Action)(() => RemovableDrives = value), null);
                    return;
                }

                _removableDrives = value;
            }
        }

        private static readonly Lazy<StacksManager> _instance = new Lazy<StacksManager>(() => new StacksManager());
        public static StacksManager Instance => _instance.Value;

        public StacksManager() : this(ApplicationIdentity.Profile.StacksFile, true) { }

        internal StacksManager(string configFile, bool watchDevices = false)
        {
            stackConfigFile = configFile;
            this.watchDevices = watchDevices;
            initialize();
        }

        private void initialize()
        {
            try
            {
                deserializeStacks();
            }
            catch (Exception e)
            {
                ShellLogger.Error($"StacksManager: Unable to deserialize stacks config: {e.Message}");
            }

            StackLocations.CollectionChanged += stackLocations_CollectionChanged;
            if (watchDevices)
            {
                Settings.Instance.PropertyChanged += Settings_PropertyChanged;
                setupRemovableDrives();
            }
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "ShowStacksRemovableDrives")
            {
                if (Settings.Instance.ShowStacksRemovableDrives)
                {
                    setupRemovableDrives();
                }
                else
                {
                    clearRemovableDrives();
                }
            }
        }

        private void registerRemovableDriveNotification(string path)
        {
            if (_messageWindow == null || _notificationHandles.ContainsKey(path) ||
                !StacksPersistence.IsFileSystemLocation(path)) return;
            try
            {
                var dirHandle = CreateFile(path, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                    IntPtr.Zero, FileMode.Open, (FileAttributes)FILE_FLAG_BACKUP_SEMANTICS, IntPtr.Zero);
                try
                {
                    if (dirHandle.IsInvalid) return;
                    DEV_BROADCAST_HANDLE dbi = new DEV_BROADCAST_HANDLE
                    {
                        dbch_devicetype = DBT_DEVTYP_HANDLE,
                        dbch_reserved = 0,
                        dbch_handle = dirHandle.DangerousGetHandle(),
                        dbch_hdevnotify = IntPtr.Zero,
                        dbch_nameoffset = 0
                    };

                    dbi.dbch_size = Marshal.SizeOf(dbi);
                    IntPtr buffer = Marshal.AllocHGlobal(dbi.dbch_size);
                    IntPtr hNotification;
                    try
                    {
                        Marshal.StructureToPtr(dbi, buffer, false);
                        hNotification = RegisterDeviceNotification(_messageWindow.Handle, buffer, 0);
                    }
                    finally { Marshal.FreeHGlobal(buffer); }

                    if (hNotification == IntPtr.Zero)
                    {
                        ShellLogger.Warning($"StacksManager: Unable to register notifications for device.");
                        return;
                    }

                    _notificationHandles.Add(path, hNotification);
                    deviceHandles.Add(path, dirHandle);
                    dirHandle = null;
                }
                finally { dirHandle?.Dispose(); }
            }
            catch (Exception e)
            {
                ShellLogger.Warning($"StacksManager: Unable to register notifications for device: {e.Message}");
            }
        }

        private void unregisterRemovableDriveNotification(string path)
        {
            try
            {
                IntPtr handle;
                if (_notificationHandles.TryGetValue(path, out handle))
                {
                    UnregisterDeviceNotification(handle);
                    _notificationHandles.Remove(path);
                }
                if (deviceHandles.TryGetValue(path, out var deviceHandle))
                {
                    deviceHandle.Dispose();
                    deviceHandles.Remove(path);
                }
            }
            catch (Exception e)
            {
                ShellLogger.Warning($"StacksManager: Unable to unregister notifications for device: {e.Message}");
            }
        }

        private void setupRemovableDrives()
        {
            if (_messageWindow == null)
            {
                try
                {
                    // create window to receive device change events
                    _messageWindow = new NativeWindowEx();
                    _messageWindow.CreateHandle(new System.Windows.Forms.CreateParams());
                    _messageWindow.MessageReceived += MessageWindowProc;
                }
                catch (Exception e)
                {
                    ShellLogger.Warning($"StacksManager: Unable to create message window: {e.Message}");
                }
            }

            // Get the initial set of drives
            if (Settings.Instance.ShowStacksRemovableDrives) populateRemovableDrives();
            foreach (ShellFolder folder in StackLocations) registerRemovableDriveNotification(folder.Path);
        }

        private void clearRemovableDrives()
        {
            // Keep the notification window for manually pinned removable locations.
            if (_messageWindow != null && !watchDevices)
            {
                try
                {
                    _messageWindow.DestroyHandle();
                    _messageWindow = null;
                }
                catch (Exception e)
                {
                    ShellLogger.Warning($"StacksManager: Unable to destroy message window: {e.Message}");
                }
            }

            foreach (ShellFolder drive in RemovableDrives)
            {
                if (!persistence.Contains(drive.Path)) unregisterRemovableDriveNotification(drive.Path);
                drive.Dispose();
            }

            RemovableDrives.Clear();
        }

        private void MessageWindowProc(ref System.Windows.Forms.Message msg, ref bool handled)
        {
            // Update our drive list when a volume is added or removed

            if ((WM)msg.Msg != WM.DEVICECHANGE)
            {
                return;
            }

            if (msg.WParam == (IntPtr)DBT_DEVICEQUERYREMOVE)
            {
                if (msg.LParam == IntPtr.Zero || Marshal.ReadInt32(msg.LParam, 4) != DBT_DEVTYP_HANDLE) return;
                // A device is being removed for a drive we're watching
                // Stop watchers, as they prevent device removal
                foreach (ShellFolder drive in RemovableDrives)
                {
                    drive.StopWatchingChanges();
                }
                foreach (ShellFolder folder in StackLocations) folder.StopWatchingChanges();
                foreach (var handle in deviceHandles.Values) handle.Dispose();
                deviceHandles.Clear();
                return;
            }
            else if (msg.WParam == (IntPtr)DBT_DEVICEQUERYREMOVEFAILED)
            {
                if (msg.LParam == IntPtr.Zero || Marshal.ReadInt32(msg.LParam, 4) != DBT_DEVTYP_HANDLE) return;
                // No changes, resume watchers that we stopped above
                foreach (ShellFolder drive in RemovableDrives)
                {
                    drive.BeginWatchingChanges();
                }
                foreach (ShellFolder folder in StackLocations) folder.BeginWatchingChanges();
                refreshDeviceRegistrations();
                return;
            }

            if ((msg.WParam != (IntPtr)DBT_DEVICEARRIVAL && msg.WParam != (IntPtr)DBT_DEVICEREMOVECOMPLETE) ||
                msg.LParam == IntPtr.Zero || Marshal.ReadInt32(msg.LParam, 4) != DBT_DEVTYP_VOLUME)
            {
                // We only want to proceed further for volumes added or removed
                return;
            }

            RefreshLocations();
            if (Settings.Instance.ShowStacksRemovableDrives) populateRemovableDrives();

            if (msg.WParam == (IntPtr)DBT_DEVICEREMOVECOMPLETE)
            {
                // Resume watchers that we stopped above, now that we have removed the drive from the list
                foreach (ShellFolder drive in RemovableDrives)
                {
                    drive.BeginWatchingChanges();
                }
                refreshDeviceRegistrations();
                return;
            }
        }

        private void populateRemovableDrives()
        {
            try
            {
                DriveInfo[] drives = DriveInfo.GetDrives();
                List<DriveInfo> drivesToAdd = new List<DriveInfo>();
                List<ShellFolder> drivesToRemove = new List<ShellFolder>();

                foreach (DriveInfo drive in drives)
                {
                    if (drive.IsReady && drive.DriveType == DriveType.Removable && !persistence.Contains(drive.Name))
                    {
                        drivesToAdd.Add(drive);
                    }
                }

                foreach (ShellFolder drive in RemovableDrives)
                {
                    int driveIndex = drivesToAdd.FindIndex(d => d.Name == drive.Path);
                    if (driveIndex < 0)
                    {
                        drivesToRemove.Add(drive);
                    }
                    else
                    {
                        drivesToAdd.RemoveAt(driveIndex);
                    }
                }

                foreach (DriveInfo drive in drivesToAdd)
                {
                    RemovableDrives.Add(new ShellFolder(drive.Name, IntPtr.Zero, true));
                    registerRemovableDriveNotification(drive.Name);
                }

                foreach (ShellFolder drive in drivesToRemove)
                {
                    if (!persistence.Contains(drive.Path)) unregisterRemovableDriveNotification(drive.Path);
                    RemovableDrives.Remove(drive);
                    drive.Dispose();
                }
            }
            catch (Exception e)
            {
                ShellLogger.Warning($"StacksManager: Error populating removable drives: {e.Message}");
            }
        }

        private void stackLocations_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            if (hydrating) return;
            if (e.Action != NotifyCollectionChangedAction.Move)
            {
                var removed = e.Action == NotifyCollectionChangedAction.Reset ? persistedPaths.Keys.ToArray() :
                    e.OldItems?.Cast<ShellFolder>().ToArray() ?? Array.Empty<ShellFolder>();
                foreach (ShellFolder folder in removed)
                    {
                        persistence.Remove(persistedPaths.TryGetValue(folder, out string path) ? path : folder.Path);
                        persistedPaths.Remove(folder);
                        unregisterRemovableDriveNotification(folder.Path);
                        folder.Dispose();
                    }
                if (e.NewItems != null)
                    foreach (ShellFolder folder in e.NewItems)
                    {
                        persistence.Add(folder.Path);
                        persistedPaths[folder] = folder.Path;
                    }
            }
            persistence.Order(StackLocations.Select(folder => persistedPaths.TryGetValue(folder, out string path) ? path : folder.Path));
            serializeStacks();
            if (watchDevices && Settings.Instance.ShowStacksRemovableDrives &&
                e.Action != NotifyCollectionChangedAction.Move)
                populateRemovableDrives();
        }

        private void refreshDeviceRegistrations()
        {
            foreach (string path in _notificationHandles.Keys.ToArray()) unregisterRemovableDriveNotification(path);
            foreach (string path in StacksPersistence.RegistrationPaths(
                StackLocations.Select(folder => folder.Path), RemovableDrives.Select(folder => folder.Path)))
                registerRemovableDriveNotification(path);
        }

        public bool AddLocation(string path)
        {
            if (!CanAdd(path)) return false;
            ShellFolder folder = OpenLocation(path);
            if (folder == null) return false;
            if (persistence.Contains(folder.Path) || StackLocations.Any(existing => StacksPersistence.Same(existing.Path, folder.Path)))
            { folder.Dispose(); return false; }
            StackLocations.Add(folder);
            if (watchDevices) registerRemovableDriveNotification(folder.Path);
            if (watchDevices && Settings.Instance.ShowStacksRemovableDrives) populateRemovableDrives();
            return true;
        }

        private ShellFolder OpenLocation(string path)
        {
            ShellFolder folder = null;
            try
            {
                folder = new ShellFolder(path, IntPtr.Zero, true);
                if (folder.IsNavigableFolder) return folder;
            }
            catch (Exception ex)
            {
                ShellLogger.Warning($"StacksManager: Unavailable location: {ex.Message}");
            }
            folder?.Dispose();
            return null;
        }

        public void RefreshLocations()
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.Invoke(RefreshLocations);
                return;
            }
            hydrating = true;
            try
            {
                foreach (ShellFolder folder in StackLocations.ToArray())
                {
                    unregisterRemovableDriveNotification(folder.Path);
                    folder.Dispose();
                    StackLocations.Remove(folder);
                }
                persistedPaths.Clear();
                foreach (string path in persistence.Paths)
                {
                    ShellFolder folder = OpenLocation(path);
                    if (folder != null)
                    {
                        if (StackLocations.Any(existing => StacksPersistence.Same(existing.Path, folder.Path)))
                            folder.Dispose();
                        else
                        {
                            StackLocations.Add(folder);
                            persistedPaths[folder] = path;
                            if (watchDevices) registerRemovableDriveNotification(folder.Path);
                        }
                    }
                }
            }
            finally { hydrating = false; }
        }

        public bool CanAdd(string path)
        {
            return !string.IsNullOrWhiteSpace(path) && !persistence.Contains(path);
        }

        public void RemoveLocation(ShellFolder directory)
        {
            StackLocations.Remove(directory);
        }

        public void RemoveLocation(string path)
        {
            for (int i = 0; i < StackLocations.Count; i++)
            {
                if (StacksPersistence.Same(StackLocations[i].Path, path))
                {
                    StackLocations.RemoveAt(i);
                    return;
                }
            }
            persistence.Remove(path);
            serializeStacks();
        }

        private void serializeStacks()
        {
            try { persistence.Save(); }
            catch (Exception ex)
            {
                ShellLogger.Error($"StacksManager: Unable to save stacks: {ex.Message}");
            }
        }

        private void deserializeStacks()
        {
            persistence = new StacksPersistence(stackConfigFile, () => {
                if (!watchDevices) return Array.Empty<string>();
                try { return new[] {
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.None),
                    KnownFolders.GetPath(KnownFolder.Downloads, NativeMethods.KnownFolderFlags.None)
                }; }
                catch (Exception ex)
                {
                    ShellLogger.Warning($"StacksManager: Default folders unavailable: {ex.Message}");
                    return Array.Empty<string>();
                }
            });
            RefreshLocations();
        }

        public void Dispose()
        {
            if (watchDevices) Settings.Instance.PropertyChanged -= Settings_PropertyChanged;
            foreach (string path in _notificationHandles.Keys.ToArray()) unregisterRemovableDriveNotification(path);
            if (_messageWindow != null)
            {
                _messageWindow.MessageReceived -= MessageWindowProc;
                _messageWindow.DestroyHandle();
                _messageWindow = null;
            }
            hydrating = true;
            foreach (ShellFolder folder in StackLocations) folder.Dispose();
            foreach (ShellFolder folder in RemovableDrives) folder.Dispose();
            StackLocations.Clear();
            RemovableDrives.Clear();
            persistedPaths.Clear();
        }
    }
}
