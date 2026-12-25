// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Text.Json;

namespace PlanBDesktop.Common
{
    /// <summary>Profile-local restart budget; written while holding the existing application mutex.</summary>
    public sealed class LifecycleRecovery
    {
        public sealed class State
        {
            public DateTime WindowUtc { get; set; }
            public int Attempts { get; set; }
            public bool Recovery { get; set; }
        }
        private readonly string _directory;
        private readonly Func<DateTime> _now;
        private State _state;
        public static LifecycleRecovery Current { get; set; }
        public bool IsRecovery { get; private set; }
        public LifecycleRecovery(string directory, Func<DateTime> now, bool requested = false)
        {
            _directory = directory;
            _now = now;
            Directory.CreateDirectory(directory);
            try { _state = JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath)) ?? new State(); }
            catch (FileNotFoundException) { _state = new State(); }
            catch (JsonException) { _state = new State { Recovery = true }; }
            catch (IOException) { _state = new State { Recovery = true }; }
            catch (UnauthorizedAccessException) { _state = new State { Recovery = true }; }
            IsRecovery = requested || _state.Recovery;
            Record("startup", IsRecovery ? "recovery" : "normal");
        }
        private string StatePath => Path.Combine(_directory, "recovery-state.json");
        private bool Save()
        {
            try
            {
                string temporary = StatePath + ".tmp";
                File.WriteAllText(temporary, JsonSerializer.Serialize(_state));
                File.Move(temporary, StatePath, true);
                return true;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                IsRecovery = true;
                Record("state write failed", ex.GetType().Name);
                return false;
            }
        }
        public void Record(string phase, string detail)
        {
            try {
                string journal = Path.Combine(_directory, "lifecycle.jsonl");
                if (File.Exists(journal) && new FileInfo(journal).Length > 1024 * 1024)
                    File.Move(journal, journal + ".previous", true);
                detail = (detail ?? "").Replace('\r', ' ').Replace('\n', ' ');
                if (detail.Length > 512) detail = detail.Substring(0, 512);
                File.AppendAllText(journal, JsonSerializer.Serialize(new {
                    at = _now(), process = Environment.ProcessId, phase, detail }) + Environment.NewLine);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        public void RequireRecovery(string reason)
        {
            IsRecovery = _state.Recovery = true;
            Record("recovery", reason);
            Save();
        }
        public bool TryRestart(Func<bool, bool> launch)
        {
            if (IsRecovery) { Record("restart-blocked", "recovery mode"); return false; }
            var now = _now();
            if (now < _state.WindowUtc || now - _state.WindowUtc >= TimeSpan.FromMinutes(2))
            {
                _state.WindowUtc = now;
                _state.Attempts = 0;
            }
            _state.Attempts++;
            bool recovery = _state.Attempts >= 3;
            _state.Recovery = recovery;
            if (!Save()) return false; // Never launch without a durable reservation.
            try
            {
                bool launched = launch(recovery);
                Record("launch", launched ? (recovery ? "recovery started" : "normal started") : "failed");
                if (!launched) RequireRecovery("launch failed");
                return launched;
            }
            catch (Exception ex)
            {
                RequireRecovery("launch failed: " + ex.GetType().Name);
                return false;
            }
        }
        public void Healthy(TimeSpan stable)
        {
            if (IsRecovery || stable < TimeSpan.FromSeconds(60)) return;
            _state = new State();
            if (Save())
                Record("healthy", "restart budget reset after 60 seconds");
        }
    }
}
