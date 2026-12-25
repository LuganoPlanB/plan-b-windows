using System.Windows;
using System.Windows.Controls;
using PlanBDesktop.Common;
using ManagedShell.Common.Helpers;

namespace PlanBDesktop.MenuBarExtensions
{
    /// <summary>
    /// Interaction logic for MenuExtraSearchResult.xaml
    /// </summary>
    public partial class SearchResult : UserControl
    {
        public SearchResult()
        {
            InitializeComponent();
        }

        private void MenuItem_OnClick(object sender, RoutedEventArgs e)
        {
            if (sender is MenuItem menuItem)
            {
                if (menuItem.CommandParameter is ManagedShell.Common.SupportingClasses.SearchResult searchObj)
                {
                    if (!ShellHelper.StartProcess(searchObj.Path))
                    {
                        PlanBMessage.Show(Common.Localization.DisplayString.sSearch_Error,
                            Common.Localization.DisplayString.sError_OhNo, MessageBoxButton.OK, PlanBMessageImage.Error);
                    }
                }
            }
        }
    }
}
