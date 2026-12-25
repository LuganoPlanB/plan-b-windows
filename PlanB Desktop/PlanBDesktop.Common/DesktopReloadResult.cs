// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;

namespace PlanBDesktop.Common
{
    public enum DesktopReloadStatus { Applied = 0, Invalid = 3, NoInstance = 5, Denied = 6, TimedOut = 7, Failed = 8, Superseded = 9, Stopped = 10, ProtocolError = 11 }
    public sealed record DesktopReloadResult(DesktopReloadStatus Status, string Revision = null, string Code = null)
    {
        internal static DesktopReloadResult Error(ConfigurationDiagnostic error) => new(
            error.Code == "configuration-deferred" ? DesktopReloadStatus.Superseded :
            error.Code.Contains("failed", StringComparison.Ordinal) || error.Code is "configuration-not-published" or "configuration-not-stable" ? DesktopReloadStatus.Failed : DesktopReloadStatus.Invalid,
            Code: error.Code);
    }
}
