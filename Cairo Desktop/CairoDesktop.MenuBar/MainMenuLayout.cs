using System;
using System.Collections.Generic;

namespace CairoDesktop.MenuBar
{
    internal static class MainMenuLayout
    {
        // Identifiers are command registrations, never translated labels.
        // An empty slot separates groups. Hidden commands stay in their slots.
        private static readonly string[] Order =
        {
            "AboutCairo", "CheckForUpdates",
            "",
            "OpenAppGrabber", "OpenCairoSettings", "OpenControlPanel", "OpenWindowsSettings",
            "",
            "ShowRunDialog", "StartTaskManager",
            "",
            "ExitCairo",
            "",
            "Sleep", "Hibernate", "Restart", "ShutDown",
            "",
            "Lock", "LogOff"
        };

        internal static IReadOnlyList<string> Commands { get; } = Array.AsReadOnly(Order);
        internal static int ExtensionIndex => Array.IndexOf(Order, "OpenWindowsSettings") + 1;
    }
}
