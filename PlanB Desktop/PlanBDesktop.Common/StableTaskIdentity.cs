// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace PlanBDesktop.Common
{
    internal static class StableTaskIdentity
    {
        internal static RuleIdentity Keys(string image, string aumid)
        {
            string leaf = image?.Replace('\\', '/').Split('/')[^1];
            return new(AppNameText.TryKey(leaf, true, out var exe) ? exe : null,
                AppNameText.TryKey(aumid, false, out var exact) ? exact : null);
        }
        // Full launch target equality is deliberate: a shared basename/alias is
        // never enough to inherit a catalog association or a user-directed pin.
        internal static bool Matches(string target, string image, string aumid)
        {
            if (string.IsNullOrEmpty(target)) return false;
            var keys = Keys(image, aumid);
            if (keys.ExactAumid != null && target == keys.ExactAumid) return true;
            if (keys.ExecutableLeaf == null || AppNameResolver.IsSharedHost(keys.ExecutableLeaf)) return false;
            return !string.IsNullOrEmpty(image) && image.Contains('\\') && target.Equals(image, StringComparison.OrdinalIgnoreCase);
        }
        internal static string Group(string image, string aumid, string fallback)
        {
            var keys = Keys(image, aumid);
            string key = keys.ExactAumid ?? (keys.ExecutableLeaf != null && !AppNameResolver.IsSharedHost(keys.ExecutableLeaf) ? image.ToUpperInvariant() : null);
            return key == null ? fallback : "app:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        }
    }
}
