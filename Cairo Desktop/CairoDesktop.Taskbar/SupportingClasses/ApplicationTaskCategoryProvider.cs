using ManagedShell.WindowsTasks;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;

namespace CairoDesktop.Taskbar.SupportingClasses
{
    public class ApplicationTaskCategoryProvider : ITaskCategoryProvider
    {
        private TaskCategoryChangeDelegate categoryChangeDelegate;
        private readonly System.Func<ApplicationWindow, string> resolve;

        public ApplicationTaskCategoryProvider()
        {
        }
        internal ApplicationTaskCategoryProvider(System.Func<ApplicationWindow, string> resolve) => this.resolve = resolve;

        public void Dispose()
        {
        }

        public string GetCategory(ApplicationWindow window)
        {
            if (resolve != null) return resolve(window);
            return RuleConfigurationState.Current.Resolve(StableTaskIdentity.Keys(window.WinFileName, window.AppUserModelID), null,
                StableTaskIdentity.Group(window.WinFileName, window.AppUserModelID, DisplayString.sAppGrabber_Uncategorized), true).Group.Value;
        }

        public void SetCategoryChangeDelegate(TaskCategoryChangeDelegate changeDelegate)
        {
            if (changeDelegate == null)
            {
                return;
            }

            categoryChangeDelegate = changeDelegate;

            // request new categories in case of preference change
            categoryChangeDelegate?.Invoke();
        }
    }
}
