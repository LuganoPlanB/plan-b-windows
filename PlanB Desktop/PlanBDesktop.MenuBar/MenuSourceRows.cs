// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PlanBDesktop.MenuBar
{
    internal sealed record MenuSourceRequest(string Source, string Id = null, MenuFolderToken Folder = null, int Depth = 0, CancellationToken ParentLifetime = default,
        IReadOnlyList<string> Applications = null);
    internal sealed class MenuSourceRow
    {
        internal string Label { get; }
        internal MenuSourceRequest Children { get; }
        internal bool Available { get; }
        private readonly Func<CancellationToken, Task<bool>> activate;
        internal MenuSourceRow(string label, MenuSourceRequest children = null, Func<CancellationToken, Task<bool>> activate = null, bool available = true)
        { Label = label; Children = children; this.activate = activate; Available = available; }
        internal Task<bool> ActivateAsync(CancellationToken token = default) => Available && !token.IsCancellationRequested && activate != null ? activate(token) : Task.FromResult(false);
        internal MenuSourceRow WithLabel(string label) => new(label, Children, activate, Available);
        public override string ToString() => nameof(MenuSourceRow);
    }
    internal sealed class MenuSourceResult : IDisposable
    {
        private readonly CancellationTokenSource lifetime;
        private readonly Action closed;
        private int disposed;
        internal CancellationToken Token { get; }
        internal IReadOnlyList<MenuSourceRow> Rows { get; private set; } = Array.Empty<MenuSourceRow>();
        internal string Status { get; private set; }
        internal MenuSourceResult(CancellationToken token, Action closed = null, CancellationToken parent = default)
        { lifetime = CancellationTokenSource.CreateLinkedTokenSource(token, parent); Token = lifetime.Token; this.closed = closed; }
        internal void Publish(IEnumerable<MenuSourceRow> rows, string status = null)
        { Token.ThrowIfCancellationRequested(); Rows = Array.AsReadOnly(rows.ToArray()); Status = status; }
        public void Dispose()
        { if (Interlocked.Exchange(ref disposed, 1) != 0) return; lifetime.Cancel(); lifetime.Dispose(); closed?.Invoke(); }
    }
}
