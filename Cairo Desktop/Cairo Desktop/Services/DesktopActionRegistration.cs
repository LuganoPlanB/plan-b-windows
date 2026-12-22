// SPDX-License-Identifier: GPL-3.0-or-later
using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Commands;
using CairoDesktop.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace CairoDesktop.Services
{
    public static class DesktopActionRegistration
    {
        public static IServiceCollection AddDesktopActions(this IServiceCollection services)
        {
            services.AddSingleton<IConfigurableActionService, ConfigurableActionService>();
            services.AddSingleton<IConfiguredApplicationLauncher, ConfiguredApplicationLauncher>();
            services.AddSingleton<IConfigurableActionTargets, NativeActionTargets>();
            Add<AboutCairoCommand>(services, "shell.about");
            Add<CairoDesktop.MenuBar.Commands.ToggleCairoMenuCommand>(services, "shell.toggle-menu");
            Add<CairoDesktop.MenuBar.Commands.ToggleProgramsMenuCommand>(services, "shell.toggle-programs-menu");
            Add<CairoDesktop.MenuBarExtensions.Commands.ToggleCalendarCommand>(services, "shell.toggle-calendar");
            Add<CairoDesktop.MenuBarExtensions.Commands.ToggleSearchCommand>(services, "shell.toggle-search");
            Add<CairoDesktop.DynamicDesktop.Commands.ToggleDesktopOverlayCommand>(services, "shell.toggle-desktop-overlay");
            Add<OpenCairoSettingsCommand>(services, "shell.open-settings", false,
                new ActionParameterSchema("TabIdentifier", ActionValueKind.Choice, Choices: new[] { "desktop" }));
            // These concrete handlers retain their existing interactive prompts.
            // There is no serialized 'confirmed' or 'force' parameter.
            Add<ShutDownCommand>(services, "shell.shut-down", true);
            Add<RestartCommand>(services, "shell.restart", true);
            Add<LogOffCommand>(services, "shell.log-off", true);
            return services;
        }

        private static void Add<T>(IServiceCollection services, string id, bool confirmation = false,
            params ActionParameterSchema[] parameters) where T : ICairoCommand =>
            services.AddSingleton(new ConfigurableCommandBinding(typeof(T),
                new ActionDescriptor(id, ActionScope.Shell, confirmation, parameters)));
    }
}
