using PlanBDesktop.Application.Interfaces;
using ManagedShell.Common;
using Microsoft.Extensions.Logging;

namespace PlanBDesktop.Infrastructure.Services
{
    // Preserve the public extension-facing type and constructor without loading
    // the upstream updater or accessing its settings, feed or native payload.
    public class WinSparkleApplicationUpdateService : DisposableObject, IApplicationUpdateService
    {
        public WinSparkleApplicationUpdateService(ILogger<WinSparkleApplicationUpdateService> logger, IPlanBApplication app) { }
        public bool IsAvailable => false;
        public bool AutomaticUpdatesEnabled { get => false; set { } }
        public void CheckForUpdates() { }
    }
}
