// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

namespace PlanBDesktop.Application.Structs
{
    public struct MenuBarDimensions
    {
        /// <summary>
        /// ABE_LEFT = 0,
        /// ABE_TOP = 1,
        /// ABE_RIGHT = 2,
        /// ABE_BOTTOM = 3
        /// </summary>
        public int ScreenEdge;

        public double DpiScale;
        public double Height;
        public double Width;
        public double Left;
        public double Top;
    }
}