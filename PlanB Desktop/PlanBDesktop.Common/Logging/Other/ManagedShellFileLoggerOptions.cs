// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using Microsoft.Extensions.Logging;

namespace PlanBDesktop.Common.Logging.Other
{
    public class ManagedShellFileLoggerOptions
    {
        public ManagedShellFileLoggerOptions()
        {
            DateFormat = "MM-dd-yyyy";
            FileExtension = "log";

            var date = DateTime.Now.ToString(DateFormat);

            LogFileName = $"{date}.{FileExtension}";
            BackupLogFileName = $"{date}-Backup.{FileExtension}";
        }

        public LogLevel LogLevel { get; set; } = LogLevel.Information;

        public string LogsFolderPath { get; set; }

        public string LogFileName { get; set; }

        public string DateFormat { get; set; }

        public string FileExtension { get; set; }

        public string BackupLogFileName { get; set; }
    }
}