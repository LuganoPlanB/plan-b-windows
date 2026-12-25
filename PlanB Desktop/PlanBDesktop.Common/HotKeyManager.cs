// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using System;
using System.Collections.Generic;
using System.Windows.Input;
using System.Windows.Interop;
using ManagedShell.Common.Logging;
using static ManagedShell.Interop.NativeMethods;

namespace PlanBDesktop.Common
{
    public static class HotKeyManager
    {
        internal readonly static Dictionary<int, HotKey> HotKeys = new Dictionary<int, HotKey>();
        internal static readonly HotKeyIdPool Ids = new();

        static HotKeyManager()
        {
            ComponentDispatcher.ThreadFilterMessage += new ThreadMessageEventHandler(ComponentDispatcherThreadFilterMessage);
        }

        private static void ComponentDispatcherThreadFilterMessage(ref MSG msg, ref bool handled)
        {
            if (!handled)
            {
                if (msg.message == (int)WM.HOTKEY)
                {
                    HotKey hotKey;
                    lock (HotKeys) HotKeys.TryGetValue((int)msg.wParam, out hotKey);
                    if (hotKey?.IsRegistered == true && HotKeyIdPool.MatchesMessage(KeyInterop.VirtualKeyFromKey(hotKey.Key), (uint)hotKey.KeyModifiers, msg.lParam.ToInt64()))
                    {
                        if (hotKey.Action != null)
                        {
                            ShellLogger.Debug(string.Format("HotKey {0} pressed", hotKey.Key.ToString()));
                            hotKey.Action.Invoke(hotKey);
                        }

                        handled = true;
                    }
                }
            }
        }

        public static HotKey RegisterHotKey(IList<string> keys, Action<HotKey> action)
            => CreateHotKey(keys, action, true);

        internal static HotKey CreateHotKey(IList<string> keys, Action<HotKey> action, bool register)
        {
            if (keys == null || keys.Count < 2 || keys.Count > 3) return null;
            Key key = Key.None;

            Enum.TryParse(keys[0], out HotKeyModifier mod1);
            HotKeyModifier mod2 = HotKeyModifier.None;

            if (keys.Count > 2)
            {
                Enum.TryParse(keys[1], out mod2);
                Enum.TryParse(keys[2], out key);
            }
            else if (keys.Count == 2)
            {
                Enum.TryParse(keys[1], out key);
            }

            HotKey hotkey = null;
            if (mod1 != HotKeyModifier.None && mod2 != HotKeyModifier.None && key != Key.None)
            {
                hotkey = new HotKey(key, mod2 | mod1, action, register);
            }
            else if (mod1 != HotKeyModifier.None && key != Key.None)
            {
                hotkey = new HotKey(key, mod1, action, register);
            }

            return hotkey;
        }

        // Acquire a different chord before releasing the known-good one. Keep
        // the original object/native registration intact when acquisition fails.
        public static HotKey Replace(HotKey current, IList<string> keys, Action<HotKey> action, bool enabled)
        {
            if (!enabled) { current?.Unregister(); current?.Dispose(); return null; }
            var candidate = CreateHotKey(keys, action, false) ?? throw new InvalidOperationException("Invalid hotkey setting.");
            return Replace(current, candidate, true);
        }

        public static HotKey Replace(HotKey current, HotKey candidate, bool enabled)
        {
            if (!enabled) { candidate?.Dispose(); current?.Unregister(); current?.Dispose(); return null; }
            ArgumentNullException.ThrowIfNull(candidate);
            if (current?.IsRegistered == true && current.Key == candidate.Key && current.KeyModifiers == candidate.KeyModifiers)
            { candidate.Dispose(); return current; }
            try
            {
                if (!candidate.Register()) throw new InvalidOperationException("Hotkey is unavailable.");
                current?.Unregister();
                current?.Dispose();
                return candidate;
            }
            catch
            {
                try { candidate.Unregister(); candidate.Dispose(); }
                catch { throw new SettingsRollbackException(); }
                throw;
            }
        }

        public static void UnregisterHotKey(HotKey hotKey)
        {
            hotKey.Unregister();
        }
    }
}
