using CairoDesktop.Application.Interfaces;
using ManagedShell.Common;
using Microsoft.Extensions.Logging;

namespace CairoDesktop.Infrastructure.Services
{
    // Preserve the public extension-facing type and constructor without loading
    // the upstream updater or accessing its settings, feed or native payload.
    public class WinSparkleApplicationUpdateService : DisposableObject, IApplicationUpdateService
    {
        public WinSparkleApplicationUpdateService(ILogger<WinSparkleApplicationUpdateService> logger, ICairoApplication app) { }
        public bool IsAvailable => false;
        public bool AutomaticUpdatesEnabled { get => false; set { } }
        public void CheckForUpdates() { }
    }
}
