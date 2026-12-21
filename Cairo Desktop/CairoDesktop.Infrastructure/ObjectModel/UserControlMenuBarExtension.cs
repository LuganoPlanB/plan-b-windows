using CairoDesktop.Application.Interfaces;
using System.Windows.Controls;
using CairoDesktop.Application.Structs;

namespace CairoDesktop.Infrastructure.ObjectModel
{
    public abstract class UserControlMenuBarExtension : IMenuBarExtension<UserControl>
    {
        // Null preserves legacy registration-order placement through the compatibility slot.
        public virtual WidgetDescriptor WidgetDescriptor => null;
        protected static WidgetDescriptor Describe(string id) => new(id, new[] { WidgetLocation.MenuBar },
            WidgetMultiplicity.PerMonitor, requiredServices: new[] { typeof(IMenuBar) }, minimumWidth: 16, minimumHeight: 23);
        public virtual bool IsEnabled(IMenuBar host) => true;
        public abstract UserControl StartControl(IMenuBar host);

        // Optional as some controls may not need to do anything to stop
        public virtual void StopControl(IMenuBar host, UserControl control) { }
    }
}
