using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Infrastructure.ObjectModel;
using ManagedShell.ShellFolders;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace CairoDesktop.Infrastructure.Services
{
    // One namespace, ordinal matching, first valid registration wins. A rejected
    // registration contributes neither its primary ID nor any of its aliases.
    internal sealed class CommandRegistry
    {
        // Existing IDs remain canonical and callable. Reserve both sides before
        // processing extensions, which are registered before inbox commands.
        internal static readonly IReadOnlyDictionary<string, string> Compatibility =
            new System.Collections.ObjectModel.ReadOnlyDictionary<string, string>(new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["shell.about"] = "AboutCairo",
                ["shell.check-for-updates"] = "CheckForUpdates",
                ["shell.exit"] = "ExitCairo",
                ["shell.hibernate"] = "Hibernate",
                ["shell.lock"] = "Lock",
                ["shell.log-off"] = "LogOff",
                ["shell.open-app-grabber"] = "OpenAppGrabber",
                ["shell.open-settings"] = "OpenCairoSettings",
                ["shell.open-control-panel"] = "OpenControlPanel",
                ["shell.open-windows-settings"] = "OpenWindowsSettings",
                ["shell.restart"] = "Restart",
                ["shell.show-file-properties"] = "ShowFileProperties",
                ["shell.show-run-dialog"] = "ShowRunDialog",
                ["shell.shut-down"] = "ShutDown",
                ["shell.sleep"] = "Sleep",
                ["shell.start-task-manager"] = "StartTaskManager",
                ["shell.toggle-desktop-overlay"] = "ToggleDesktopOverlay",
                ["shell.open-location"] = "OpenLocation",
                ["shell.open-location-in-window"] = "OpenLocationInWindow",
                ["shell.add-stack"] = "AddStack",
                ["shell.remove-stack"] = "RemoveStack",
                ["shell.copy-file"] = "CopyFile",
                ["shell.delete-file"] = "DeleteFile",
                ["shell.open-file"] = "OpenFile",
                ["shell.open-date-time-control-panel"] = "OpenDateTimeControlPanel",
                ["shell.open-display-control-panel"] = "OpenDisplayControlPanel",
                ["shell.open-personalize-control-panel"] = "OpenPersonalizeControlPanel",
                ["shell.open-programs-control-panel"] = "OpenProgramsControlPanel",
                ["shell.task-view"] = "TaskView",
                ["shell.add-to-programs"] = "AddToPrograms",
                ["shell.add-to-quick-launch"] = "AddToQuickLaunch",
                ["shell.toggle-menu"] = "ToggleCairoMenu",
                ["shell.toggle-programs-menu"] = "ToggleProgramsMenu",
                ["shell.toggle-calendar"] = "ToggleCalendar",
                ["shell.toggle-search"] = "ToggleSearch"
            });

        private readonly Dictionary<string, Entry> _index = new Dictionary<string, Entry>(StringComparer.Ordinal);
        internal IReadOnlyCollection<ICairoCommandInfo> Commands { get; }

        internal CommandRegistry(IEnumerable<ICairoCommand> commands, Action<string> reject)
        {
            var ordered = new List<ICairoCommandInfo>();
            var canonical = new HashSet<string>(Compatibility.Values, StringComparer.Ordinal);
            foreach (var command in commands)
            {
                try
                {
                    // A plugin can return a different descriptor or ID on each
                    // access. Never consult either getter again after admission.
                    var info = command?.Info;
                    var id = info?.Identifier;
                    if (!ValidIdentifier(id) || Compatibility.ContainsKey(id))
                    {
                        reject("invalid or reserved identifier");
                        continue;
                    }

                    var keys = new List<string> { id };
                    keys.AddRange(Compatibility.Where(pair => pair.Value == id).Select(pair => pair.Key));
                    if (info is ICairoCommandAliases aliases)
                    {
                        var explicitAliases = aliases.Aliases;
                        if (explicitAliases == null)
                        {
                            reject("missing alias collection");
                            continue;
                        }
                        keys.AddRange(explicitAliases);
                    }

                    var distinct = new HashSet<string>(StringComparer.Ordinal);
                    if (keys.Any(key => !ValidIdentifier(key) || !distinct.Add(key) || _index.ContainsKey(key) ||
                        (key != id && canonical.Contains(key)) ||
                        (Compatibility.TryGetValue(key, out var owner) && owner != id)))
                    {
                        reject("duplicate or conflicting identifier or alias");
                        continue;
                    }

                    var snapshot = SnapshotInfo.Create(id, info);
                    var entry = new Entry(command, snapshot);
                    foreach (var key in keys)
                        _index.Add(key, entry);
                    ordered.Add(snapshot);
                }
                catch (Exception)
                {
                    reject("metadata could not be read");
                }
            }
            Commands = ordered.AsReadOnly();
        }

        internal bool TryGet(string identifier, out Entry entry)
        {
            entry = null;
            return identifier != null && _index.TryGetValue(identifier, out entry);
        }

        private static bool ValidIdentifier(string value)
        {
            return ActionValidation.Identifier(value);
        }

        internal sealed class Entry
        {
            internal ICairoCommand Command { get; }
            internal ICairoCommandInfo Info { get; }
            internal Entry(ICairoCommand command, ICairoCommandInfo info)
            {
                Command = command;
                Info = info;
            }
        }

        private class SnapshotInfo : ICairoCommandInfo, INotifyPropertyChanged
        {
            protected readonly ICairoCommandInfo Source;
            public string Identifier { get; }
            public string Description => Source.Description;
            public string Label => Source.Label;
            public bool IsAvailable => Source.IsAvailable;
            public IReadOnlyCollection<CairoCommandParameter> Parameters => Source.Parameters;
            // Forward consumer-owned subscriptions without retaining our own
            // handler on a DI-owned command. Menu teardown removes the handler.
            public event PropertyChangedEventHandler PropertyChanged
            {
                add { if (Source is INotifyPropertyChanged notify) notify.PropertyChanged += value; }
                remove { if (Source is INotifyPropertyChanged notify) notify.PropertyChanged -= value; }
            }
            protected SnapshotInfo(string id, ICairoCommandInfo source)
            {
                Identifier = id;
                Source = source;
            }
            internal static SnapshotInfo Create(string id, ICairoCommandInfo source)
            {
                if (source is IShellItemCommandInfo && source is IShellFolderCommandInfo)
                    return new ItemAndFolderInfo(id, source);
                if (source is IShellItemCommandInfo)
                    return new ItemInfo(id, source);
                if (source is IShellFolderCommandInfo)
                    return new FolderInfo(id, source);
                return new SnapshotInfo(id, source);
            }
        }

        private class ItemInfo : SnapshotInfo, IShellItemCommandInfo
        {
            internal ItemInfo(string id, ICairoCommandInfo source) : base(id, source) { }
            public string LabelForShellItem(ShellItem item) => ((IShellItemCommandInfo)Source).LabelForShellItem(item);
            public bool IsAvailableForShellItem(ShellItem item) => ((IShellItemCommandInfo)Source).IsAvailableForShellItem(item);
        }

        private sealed class FolderInfo : SnapshotInfo, IShellFolderCommandInfo
        {
            internal FolderInfo(string id, ICairoCommandInfo source) : base(id, source) { }
            public string LabelForShellFolder(ShellFolder folder) => ((IShellFolderCommandInfo)Source).LabelForShellFolder(folder);
            public bool IsAvailableForShellFolder(ShellFolder folder) => ((IShellFolderCommandInfo)Source).IsAvailableForShellFolder(folder);
        }

        private sealed class ItemAndFolderInfo : ItemInfo, IShellFolderCommandInfo
        {
            internal ItemAndFolderInfo(string id, ICairoCommandInfo source) : base(id, source) { }
            public string LabelForShellFolder(ShellFolder folder) => ((IShellFolderCommandInfo)Source).LabelForShellFolder(folder);
            public bool IsAvailableForShellFolder(ShellFolder folder) => ((IShellFolderCommandInfo)Source).IsAvailableForShellFolder(folder);
        }
    }
}
