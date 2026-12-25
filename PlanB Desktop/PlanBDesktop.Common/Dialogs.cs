// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System.Windows.Forms;

namespace PlanBDesktop.SupportingClasses
{
    public static class DialogExtensionMethods
    {
        static DialogExtensionMethods() { }
        
        public static DialogResult SafeShowDialog(this OpenFileDialog openFileDialog)
        {
            DialogResult result;

            try
            {
                result = openFileDialog.ShowDialog();
            }
            catch
            {
                // show retro dialog if the better one fails to load
                openFileDialog.AutoUpgradeEnabled = false;
                result = openFileDialog.ShowDialog();
            }

            return result;
        }
    }
}