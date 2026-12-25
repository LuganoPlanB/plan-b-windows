// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Globalization;
using System.Windows.Controls;

namespace PlanBDesktop.SupportingClasses
{
    public class DateTimeFormatValidationRule : ValidationRule
    {
        public override ValidationResult Validate(object value, CultureInfo cultureInfo)
        {
            try
            {
                if (value is string @string)
                {
                    var foo = DateTime.Now.ToString(@string);
                    return new ValidationResult(true, null);
                }
                else
                {
                    return new ValidationResult(false, "Unrecognized Value.");
                }
            }
            catch (FormatException formatException)
            {
                return new ValidationResult(false, "Format Invalid: " + formatException.Message);
            }
            catch (ArgumentOutOfRangeException argumentOutOfRangeException)
            {
                return new ValidationResult(false, "Out of Range: " + argumentOutOfRangeException.Message);
            }
        }
    }
}