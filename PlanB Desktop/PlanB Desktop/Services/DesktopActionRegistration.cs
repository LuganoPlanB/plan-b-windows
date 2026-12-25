// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Commands;
using PlanBDesktop.Infrastructure.Services;
using Microsoft.Extensions.DependencyInjection;
using System;

namespace PlanBDesktop.Services
{
    public static class DesktopActionRegistration
    {
        public static IServiceCollection AddDesktopActions(this IServiceCollection services)
        {
            services.AddSingleton<IConfigurableActionService, ConfigurableActionService>();
            services.AddSingleton<IConfiguredApplicationLauncher, ConfiguredApplicationLauncher>();
            services.AddSingleton<IConfigurableActionTargets, NativeActionTargets>();
            Add<AboutPlanBCommand>(services, "shell.about");
            Add<PlanBDesktop.MenuBar.Commands.TogglePlanBMenuCommand>(services, "shell.toggle-menu");
            Add<PlanBDesktop.MenuBar.Commands.ToggleProgramsMenuCommand>(services, "shell.toggle-programs-menu");
            Add<PlanBDesktop.MenuBarExtensions.Commands.ToggleCalendarCommand>(services, "shell.toggle-calendar");
            Add<PlanBDesktop.MenuBarExtensions.Commands.ToggleSearchCommand>(services, "shell.toggle-search");
            Add<OpenPlanBSettingsCommand>(services, "shell.open-settings");
            // These concrete handlers retain their existing interactive prompts.
            // There is no serialized 'confirmed' or 'force' parameter.
            Add<ShutDownCommand>(services, "shell.shut-down", true);
            Add<RestartCommand>(services, "shell.restart", true);
            Add<LogOffCommand>(services, "shell.log-off", true);
            return services;
        }

        private static void Add<T>(IServiceCollection services, string id, bool confirmation = false,
            params ActionParameterSchema[] parameters) where T : IPlanBCommand =>
            services.AddSingleton(new ConfigurableCommandBinding(typeof(T),
                new ActionDescriptor(id, ActionScope.Shell, confirmation, parameters)));
    }
}
