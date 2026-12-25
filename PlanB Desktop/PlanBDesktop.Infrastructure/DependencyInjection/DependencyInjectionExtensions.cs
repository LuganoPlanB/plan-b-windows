// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common.Logging.Other;
using PlanBDesktop.Infrastructure.ObjectModel;
using PlanBDesktop.Infrastructure.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using System;

namespace PlanBDesktop.Infrastructure.DependencyInjection
{
    public static class DependencyInjectionExtensions
    {
        public static IServiceCollection AddInfrastructureServices(this IServiceCollection services, IConfiguration configuration)
        {
            services.AddSingleton<IExtensionService, ExtensionService>();
            services.AddSingleton<IApplicationUpdateService, DisabledApplicationUpdateService>();
            services.AddSingleton<AppBarEventService>();
            services.AddSingleton<ShellManagerService>();
            services.AddSingleton<ICommandService, CommandService>();
            services.AddSingleton<IWindowManager, WindowManager>();
            services.AddSingleton<WindowIdentityLookup>();
            services.AddSingleton<FileMetadataLookup>();
            services.AddSingleton<WindowMetadataService>();

            return services;
        }

        public static IServiceCollection AddDependencyLoadingServices(this IServiceCollection services, IConfiguration configuration, string path, string pattern = null)
        {
            services.LoadDependencies(path, pattern);

            return services;
        }

        public static IServiceCollection AddDependencyLoadingServices(this IServiceCollection services, IConfiguration configuration, string[] paths, string pattern = null)
        {
            foreach (string path in paths)
            {
                services.AddDependencyLoadingServices(configuration, path, pattern);
            }

            return services;
        }

        public static ILoggingBuilder AddManagedShellLogging(this ILoggingBuilder builder, Action<ManagedShellFileLoggerOptions> configure = null)
        {
            builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, ManagedShellLoggerProvider>());
            builder.Services.Configure(configure);

            return builder;
        }
    }
}
