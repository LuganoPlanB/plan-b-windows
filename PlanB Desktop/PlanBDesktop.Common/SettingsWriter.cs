// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PlanBDesktop.Common
{
    // The gate protects queue metadata only. File I/O never holds it, including
    // during flush, so a stalled disk cannot defeat the caller's timeout.
    internal sealed class SettingsWriter
    {
        private readonly object gate = new object();
        private readonly Action<string> commit;
        private string pending;
        private Task worker = Task.CompletedTask;
        private bool active;
        internal string LastError { get; private set; }

        internal SettingsWriter(Action<string> commit) => this.commit = commit;

        internal void Enqueue(string json)
        {
            lock (gate)
            {
                pending = json;
                Start();
            }
        }

        private void Start()
        {
            if (active) return;
            active = true;
            worker = Task.Run(async () =>
            {
                await Task.Delay(60).ConfigureAwait(false);
                while (true)
                {
                    string json;
                    lock (gate)
                    {
                        json = pending;
                        pending = null;
                        if (json == null) { active = false; return; }
                    }
                    try
                    {
                        commit(json);
                        lock (gate) LastError = null;
                    }
                    catch (Exception ex)
                    {
                        lock (gate)
                        {
                            LastError = ex.Message;
                            if (pending != null) continue;
                            pending = json;
                            active = false;
                        }
                        return;
                    }
                }
            });
        }

        internal bool Flush(TimeSpan timeout, CancellationToken cancellation = default)
        {
            Task current;
            lock (gate)
            {
                if (pending != null) Start();
                current = worker;
            }
            try
            {
                if (!current.Wait(timeout, cancellation)) return false;
            }
            catch (OperationCanceledException) { return false; }
            lock (gate) return !active && pending == null && LastError == null;
        }
    }

    internal static class SettingsAtomicWrite
    {
        internal static void Commit<T>(string path, string json, T defaults, Func<T, bool> validate,
            CancellationToken cancellation = default, Action<string> phase = null, Func<string, T> read = null, Action beforeCommit = null)
        {
            path = Path.GetFullPath(path);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                cancellation.ThrowIfCancellationRequested();
                phase?.Invoke("before-write");
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] bytes = Encoding.UTF8.GetBytes(json);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                phase?.Invoke("before-replace");
                cancellation.ThrowIfCancellationRequested();
                // Refresh protection at the actual commit boundary, including the
                // backup. Never silently replace a future format written meanwhile.
                var store = new SettingsStore<T>(path, defaults, validate, read);
                if (!store.CanSave && !store.CanRecover)
                    throw new IOException("Settings originals require manual recovery.");
                beforeCommit?.Invoke();
                if (store.PrimaryValid)
                    File.Replace(temporary, path, path + ".bak");
                else if (File.Exists(path))
                    File.Replace(temporary, path, path + ".recovered-" + Guid.NewGuid().ToString("N"));
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
