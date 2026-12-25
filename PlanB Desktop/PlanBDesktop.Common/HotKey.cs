// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Windows.Input;
using System.Runtime.InteropServices;
using ManagedShell.Common;

namespace PlanBDesktop.Common
{
    // thanks to https://stackoverflow.com/a/9330358
    public class HotKey : DisposableObject
    {
        public Key Key { get; private set; }

        public HotKeyModifier KeyModifiers { get; private set; }

        public Action<HotKey> Action { get; set; }

        private int id;
        private readonly object identityGate = new();
        public int Id
        {
            get { lock (identityGate) return id; }
            set
            {
                lock (identityGate)
                {
                    if (_registered && value != id) throw new InvalidOperationException("An active hotkey ID cannot change.");
                    id = value;
                }
            }
        }
        internal int LastNativeError { get; private set; }
        internal int LastAttemptId { get; private set; }
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "RegisterHotKey")]
        private static extern bool NativeRegister(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "UnregisterHotKey")]
        private static extern bool NativeUnregister(IntPtr window, int id);

        private bool _registered;
        public bool IsRegistered => _registered;

        public HotKey(Key k, HotKeyModifier keyModifiers, Action<HotKey> action, bool register = true)
        {
            Key = k;
            KeyModifiers = keyModifiers;
            Action = action;

            if (register)
            {
                Register();
            }
        }

        public bool Register()
        {
            if (_registered) return true;

            lock (HotKeyManager.HotKeys)
            lock (identityGate)
            {
                if (_registered) return true;
                LastNativeError = 0; LastAttemptId = 0;
                int virtualKeyCode = KeyInterop.VirtualKeyFromKey(Key);
                _registered = HotKeyManager.Ids.TryAcquire(this, virtualKeyCode, (uint)KeyModifiers, id =>
                {
                    LastAttemptId = id;
                    bool result = NativeRegister(IntPtr.Zero, id, (uint)KeyModifiers, (uint)virtualKeyCode);
                    if (!result) LastNativeError = Marshal.GetLastWin32Error();
                    return result;
                }, out int assigned);
                if (_registered) { id = assigned; HotKeyManager.HotKeys.Add(Id, this); }
                return _registered;
            }
        }

        public void Unregister()
        {
            if (!_registered) return;
            lock (HotKeyManager.HotKeys)
            lock (identityGate)
            {
                if (_registered)
                {
                    if (!HotKeyManager.HotKeys.TryGetValue(Id, out HotKey hotKey) || !ReferenceEquals(hotKey, this) ||
                        !HotKeyManager.Ids.Release(this, Id, id => NativeUnregister(IntPtr.Zero, id)))
                        throw new InvalidOperationException("Hotkey removal failed.");
                    HotKeyManager.HotKeys.Remove(Id);
                    _registered = false;
                }
            }
        }

        protected override void DisposeOfUnManagedResources()
        {
            // Owners explicitly call Unregister to observe failure. The base
            // class can also reach this path from finalization on another thread.
            try { Unregister(); }
            catch { /* Finalization must never terminate the process. */ }
        }
    }
}
