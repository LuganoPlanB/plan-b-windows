// SPDX-License-Identifier: GPL-3.0-or-later
using System.Windows;
using System.Windows.Controls;
using PlanBDesktop.AppGrabber;

namespace PlanBDesktop
{
    public partial class ApplicationAliasesPanel : UserControl
    {
        public ApplicationAliasEditor Editor { get; private set; }

        public ApplicationAliasesPanel() => InitializeComponent();
        public void Bind(ApplicationAliasEditor editor)
        {
            Editor = editor;
            DataContext = editor;
        }

        private async void Discover_Click(object sender, RoutedEventArgs args)
        {
            if (Editor != null)
                await Editor.DiscoverAsync();
        }

        private async void Apply_Click(object sender, RoutedEventArgs args)
        {
            if (Editor != null)
                await Editor.SaveSelectedAsync();
        }

        private async void Export_Click(object sender, RoutedEventArgs args)
        {
            if (Editor != null)
                await Editor.SaveSelectedAsync(export: true);
        }

        private void Reset_Click(object sender, RoutedEventArgs args) => Editor?.ResetSelected();
        private void Undo_Click(object sender, RoutedEventArgs args) => Editor?.Undo();
    }
}
