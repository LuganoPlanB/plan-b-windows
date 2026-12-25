// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;

namespace PlanBDesktop.Application.Interfaces
{
    public interface IInitializationService
    {
        void WriteApplicationDebugInfoToConsole(Version productVersion);

        void LoadCommands();

        void LoadExtensions();

        void SetTheme();

        void SetupWindowServices();
    }
}