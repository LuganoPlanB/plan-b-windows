using CairoDesktop.Application.Interfaces;

namespace CairoDesktop.Infrastructure.Services
{
    /// <summary>Fork development builds have no distribution channel.</summary>
    public class DisabledApplicationUpdateService : IApplicationUpdateService
    {
        public bool IsAvailable => false;
        public bool AutomaticUpdatesEnabled { get => false; set { } }
        public void CheckForUpdates() { }
    }
}
