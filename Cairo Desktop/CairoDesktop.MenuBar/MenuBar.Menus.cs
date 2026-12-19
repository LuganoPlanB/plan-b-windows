using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using ManagedShell.Common.Enums;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using ManagedShell.ShellFolders;

namespace CairoDesktop.MenuBar
{
    // These controls belong to one bar window. Command subscriptions live until
    // that window closes, even when a submenu is dismissed and opened again.
    public partial class MenuBar
    {
        private readonly Dictionary<INotifyPropertyChanged, PropertyChangedEventHandler> _commandPropertyChangedHandlers = new Dictionary<INotifyPropertyChanged, PropertyChangedEventHandler>();
        private bool isCairoMenuInitialized;
        private bool isPlacesMenuInitialized;

        private void ClearCommandHandlers()
        {
            foreach (var handler in _commandPropertyChangedHandlers)
            {
                handler.Key.PropertyChanged -= handler.Value;
            }

            _commandPropertyChangedHandlers.Clear();
            isCairoMenuInitialized = false;
        }

        private void CairoMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (isCairoMenuInitialized)
            {
                return;
            }

            CairoMenu.Items.Clear();

            foreach (var identifier in MainMenuLayout.Commands)
            {
                if (string.IsNullOrEmpty(identifier))
                {
                    CairoMenu.Items.Add(new Separator());
                    continue;
                }

                var command = _commandService.Commands.FirstOrDefault(cmd => cmd.Identifier == identifier);
                if (command == null)
                {
                    continue;
                }
                var menuItem = new MenuItem
                {
                    Header = command.Label,
                    Visibility = command.IsAvailable ? Visibility.Visible : Visibility.Collapsed
                };
                menuItem.Click += (_sender, _e) => _commandService.InvokeCommand(command.Identifier);
                if (command is INotifyPropertyChanged notifyPropertyChangedCommand)
                {
                    PropertyChangedEventHandler changeHandler = (_sender, _e) =>
                    {
                        if (_e.PropertyName == nameof(command.Label))
                        {
                            menuItem.Header = command.Label;
                        }
                        if (_e.PropertyName == nameof(command.IsAvailable))
                        {
                            menuItem.Visibility = command.IsAvailable ? Visibility.Visible : Visibility.Collapsed;
                            DeduplicateSeparators();
                        }
                    };
                    notifyPropertyChangedCommand.PropertyChanged += changeHandler;
                    _commandPropertyChangedHandlers.Add(notifyPropertyChangedCommand, changeHandler);
                }
                CairoMenu.Items.Add(menuItem);
            }

            if (_cairoApplication.CairoMenu.Count > 0)
            {
                var insertIndex = MainMenuLayout.ExtensionIndex;
                CairoMenu.Items.Insert(insertIndex, new Separator());
                foreach (var cairoMenuItem in _cairoApplication.CairoMenu)
                {
                    insertIndex += 1;
                    var menuItem = new MenuItem { Header = cairoMenuItem.Header };
                    menuItem.Click += cairoMenuItem.MenuItem_Click;
                    CairoMenu.Items.Insert(insertIndex, menuItem);
                }
            }

            DeduplicateSeparators();

            isCairoMenuInitialized = true;
        }

        private void DeduplicateSeparators()
        {
            bool afterSeparator = false;
            foreach (UIElement item in CairoMenu.Items)
            {
                if (item is Separator)
                {
                    item.Visibility = afterSeparator ? Visibility.Collapsed : Visibility.Visible;
                    afterSeparator = true;
                }
                else if (item.Visibility == Visibility.Visible)
                {
                    afterSeparator = false;
                }
            }
        }

        private void PlacesMenu_Opened(object sender, RoutedEventArgs e)
        {
            if (isPlacesMenuInitialized)
            {
                return;
            }

            PlacesMenu.Items.Clear();

            var placesMenuItems = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments, Environment.SpecialFolderOption.DoNotVerify),
                KnownFolders.GetPath(KnownFolder.Downloads),
                Environment.GetFolderPath(Environment.SpecialFolder.MyMusic, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures, Environment.SpecialFolderOption.DoNotVerify),
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos, Environment.SpecialFolderOption.DoNotVerify),
                "",
                ShellFolderPath.ComputerFolder.Value,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolderOption.DoNotVerify),
                "",
                ShellFolderPath.RecycleBinFolder.Value
            };

            var boldItems = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile, Environment.SpecialFolderOption.DoNotVerify),
                ShellFolderPath.ComputerFolder.Value
            };

            var openInWindowItems = new string[]
            {
                ShellFolderPath.RecycleBinFolder.Value
            };

            foreach (var path in placesMenuItems)
            {
                if (string.IsNullOrEmpty(path))
                {
                    PlacesMenu.Items.Add(new Separator());
                    continue;
                }

                var folder = new ShellFolder(path, IntPtr.Zero, true, false);
                if (!folder.Loaded)
                {
                    continue;
                }

                var menuItem = new MenuItem
                {
                    Header = folder.DisplayName.Replace("_", "__"),
                    FontWeight = boldItems.Contains(path) ? FontWeights.Bold : FontWeights.Normal
                };
                menuItem.Click += (_sender, _e) => _commandService.InvokeCommand(!_settings.FoldersOpenDesktopOverlay || openInWindowItems.Contains(path) ? "OpenLocationInWindow" : "OpenLocation", ("Path", path));
                PlacesMenu.Items.Add(menuItem);
            }

            // Add PlacesMenu MenuItems
            if (_cairoApplication.Places.Count > 0)
            {
                PlacesMenu.Items.Add(new Separator());
                foreach (var placesMenuItem in _cairoApplication.Places)
                {
                    var menuItem = new MenuItem { Header = placesMenuItem.Header };
                    menuItem.Click += placesMenuItem.MenuItem_Click;
                    PlacesMenu.Items.Add(menuItem);
                }
            }

            isPlacesMenuInitialized = true;
        }
    }
}
