// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

namespace PlanBDesktop.Common.Logging
{
    /// <summary>
    /// Enumeration of log severity levels.
    /// </summary>
    public enum LogSeverity
    {
        /// <summary>
        /// Severity level of "Debug"
        /// </summary>
        Debug = 1,
        /// <summary>
        /// Severity level of "Info"
        /// </summary>
        Info = 2,
        /// <summary>
        /// Severity level of "Warning"
        /// </summary>
        Warning = 3,
        /// <summary>
        /// Severity level of "Error"
        /// </summary>
        Error = 4,
        /// <summary>
        /// Severity level of "Fatal"
        /// </summary>
        Fatal = 5
    }
}