// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using ManagedShell.Common.Logging;

namespace PlanBDesktop.Common.Helpers
{
    public static class EventHandlerHelper
    {
        /// <summary>
        /// Calls the specified delegate, using traditional event raising methodologies.
        /// </summary>
        /// <typeparam name="TEventArgs">The EventArgs Type that will be provided to the generic method.</typeparam>
        /// <param name="handler">The delegate to call.</param>
        /// <param name="sender">The sender to the delegate..</param>
        /// <param name="e">The EventArgs to the delegate.</param>
        public static void Raise<TEventArgs>(EventHandler<TEventArgs> handler, object sender, TEventArgs e) where TEventArgs : EventArgs
        {
            try
            {
                handler?.Invoke(sender, e);
            }
            catch (Exception ex)
            {
                ShellLogger.Error("Error raising event.", ex);
            }
        }

        public static void Raise(EventHandler handler, object sender, EventArgs e)
        {
            try
            {
                handler?.Invoke(sender, e);
            }
            catch (Exception ex)
            {
                ShellLogger.Error("Error raising event.", ex);
            }
        }
    }
}