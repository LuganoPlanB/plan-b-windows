// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Threading;

namespace PlanBDesktop.Infrastructure.Services
{
    /// <summary>One final stop on the owning thread. A process deadline also bounds legacy synchronous callbacks.</summary>
    public sealed class LifecycleShutdown
    {
        private readonly Func<Action, IDisposable> _armDeadline;
        private readonly Action<string> _diagnostic;
        private readonly Action _terminate;
        private int _started;
        private readonly object _deadlineGate = new object();
        private bool _completed;

        public LifecycleShutdown(Func<Action, IDisposable> armDeadline, Action<string> diagnostic, Action terminate)
        {
            _armDeadline = armDeadline;
            _diagnostic = diagnostic;
            _terminate = terminate;
        }

        public void Stop(params (string Name, Action Run)[] stages)
        {
            if (Interlocked.Exchange(ref _started, 1) != 0)
                return;

            using (var deadline = _armDeadline(DeadlineExpired))
            {
                try
                {
                    foreach (var stage in stages)
                    {
                        Report("Shutdown: " + stage.Name);
                        try { stage.Run(); }
                        catch (Exception ex) { Report("Shutdown failure in " + stage.Name + ": " + ex.GetType().Name); }
                    }
                }
                finally
                {
                    lock (_deadlineGate) _completed = true;
                }
            }
        }

        private void DeadlineExpired()
        {
            lock (_deadlineGate)
            {
                if (_completed) return;
                // Termination must not wait on a logger or a failed UI callback.
                try { _terminate(); }
                finally { _completed = true; }
            }
        }

        private void Report(string message)
        {
            try { _diagnostic(message); }
            catch { /* Diagnostics cannot prevent desktop cleanup. */ }
        }
    }
}
