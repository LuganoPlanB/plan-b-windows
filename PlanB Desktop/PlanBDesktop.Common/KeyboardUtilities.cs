// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.Interop;

namespace PlanBDesktop.Common
{
    /// <summary>
    /// Provides methods for working with the keyboard.
    /// </summary>
    /// <remarks>This class is a part of the Carbon Framework.</remarks>
    [System.Diagnostics.DebuggerStepThrough()]
    public static class KeyboardUtilities
    {
        /// <summary>
        /// Determines if a particular key is depressed on the keyboard
        /// </summary>
        /// <param name="key">The key whose state will be determined to be down or not</param>
        /// <returns></returns>
        public static bool IsKeyDown(System.Windows.Forms.Keys key)
        {
            if (NativeMethods.GetAsyncKeyState((int)key) < 0)
                return true;

            return false;
        }
    }
}