// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace PlanBDesktop.Infrastructure.DependencyInjection
{
    public class DependencyRegistrar : IDependencyRegistrar
    {
        private readonly IServiceCollection _serviceCollection;

        public DependencyRegistrar(IServiceCollection serviceCollection)
        {
            _serviceCollection = serviceCollection;
        }

        void IDependencyRegistrar.AddScoped<TService>()
        {
            _serviceCollection.AddScoped<TService>();
        }

        void IDependencyRegistrar.AddScoped<TService, TImplementation>()
        {
            _serviceCollection.AddScoped<TService, TImplementation>();
        }

        void IDependencyRegistrar.AddSingleton<TService>()
        {
            _serviceCollection.AddSingleton<TService>();
        }

        void IDependencyRegistrar.AddSingleton<TService, TImplementation>()
        {
            _serviceCollection.AddSingleton<TService, TImplementation>();
        }

        void IDependencyRegistrar.AddTransient<TService>()
        {
            _serviceCollection.AddTransient<TService>();
        }

        void IDependencyRegistrar.AddTransient<TService, TImplementation>()
        {
            _serviceCollection.AddTransient<TService, TImplementation>();
        }
    }
}