// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System.Windows.Controls;

namespace PlanBDesktop.Common.MessageControls
{
    /// <summary>
    /// Interaction logic for Input.xaml
    /// </summary>
    public partial class Input : UserControl
    {
        public string Text => InputField.Text;

        public Input()
        {
            InitializeComponent();
        }

        public void Initialize(string initialText)
        {
            InputField.Text = initialText;
            InputField.SelectAll();
            InputField.Focus();
        }
    }
}
