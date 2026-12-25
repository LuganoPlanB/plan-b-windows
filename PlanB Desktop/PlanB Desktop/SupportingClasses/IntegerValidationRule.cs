// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Globalization;
using System.Windows.Controls;

namespace PlanBDesktop.SupportingClasses
{
    public class IntegerValidationRule : ValidationRule
    {
        public override ValidationResult Validate(object value, CultureInfo cultureInfo)
        {
            try
            {
                if (value is string @string)
                {
                    if (!int.TryParse(@string, out int result))
                    {
                        return new ValidationResult(false, "Unrecognized value.");
                    }

                    if (result < 0)
                    {
                        return new ValidationResult(false, "Negative value.");
                    }

                    return new ValidationResult(true, null);
                }
                else
                {
                    return new ValidationResult(false, "Unrecognized value.");
                }
            }
            catch (Exception e)
            {
                return new ValidationResult(false, "Error: " + e.Message);
            }
        }
    }
}