// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using ManagedShell.ShellFolders;

namespace PlanBDesktop.Infrastructure.ObjectModel
{
    public interface IShellItemCommandInfo : IPlanBCommandInfo
    {
        /// <summary>
        /// Short label which will be the primary visual identification of the command.
        /// <param name="item">ShellItem to generate a command label for</param>
        /// <returns>Command label for the given ShellItem</returns>
        /// </summary>
        string LabelForShellItem(ShellItem item);

        /// <summary>
        /// Returns whether or not the command is available to be invoked.
        /// <param name="item">ShellItem to determine command availability for</param>
        /// <returns>Command availability for the given ShellItem</returns>
        /// </summary>
        bool IsAvailableForShellItem(ShellItem item);
    }
}