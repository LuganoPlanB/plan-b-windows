// SPDX-License-Identifier: GPL-3.0-or-later
// Compiled only into a disposable Debug source copy by DesktopWatchScenario.
using System;
using System.Collections.Generic;
namespace CairoDesktop.Testing
{
    internal static class ProgramsRecoveryScenario
    {
        internal sealed class CaptureFailure : InvalidOperationException
        {
            internal string CheckId { get; }
            internal Dictionary<string,object> Metrics { get; }
            internal CaptureFailure(string id,Dictionary<string,object> metrics){CheckId=id;Metrics=metrics;}
            internal static object PublicEvidence(Exception error)=>error is CaptureFailure capture?new {checkId=capture.CheckId,metrics=CapturePrivacyPolicy.SanitizeMetrics(capture.Metrics)}:null;
        }
    }
}
