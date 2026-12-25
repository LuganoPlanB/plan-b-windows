// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.Common.Logging;
using System;
using System.Windows.Media.Effects;
using System.Windows;
using System.Windows.Media;

namespace PlanBDesktop.Common
{
    // Courtesy of https://stackoverflow.com/a/45096471
    public class InvertEffect : ShaderEffect
    {
        private static readonly PixelShader _shader =
            new PixelShader { UriSource = new Uri("pack://application:,,,/PlanBDesktop.Common;component/Resources/InvertShader/shader_invert.ps") };

        public InvertEffect()
        {
            PixelShader = _shader;
            PixelShader.InvalidPixelShaderEncountered += PixelShader_InvalidPixelShaderEncountered;
            UpdateShaderValue(InputProperty);
        }

        private void PixelShader_InvalidPixelShaderEncountered(object sender, EventArgs e)
        {
            ShellLogger.Error("InvertEffect: The given pixel shader is not valid.");
        }

        public Brush Input
        {
            get { return (Brush)GetValue(InputProperty); }
            set { SetValue(InputProperty, value); }
        }

        public static readonly DependencyProperty InputProperty =
            RegisterPixelShaderSamplerProperty("Input", typeof(InvertEffect), 0);
    }
}
