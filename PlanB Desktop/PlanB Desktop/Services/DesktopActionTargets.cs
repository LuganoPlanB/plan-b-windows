// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using PlanBDesktop.AppGrabber;
using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Infrastructure.Services;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace PlanBDesktop.Services
{
    // Only the trusted catalog adapter creates this target. It is never a
    // serialized argument, label or diagnostic.
    internal sealed record ConfiguredApplicationTarget(string Executable)
    {
        public override string ToString() => nameof(ConfiguredApplicationTarget);
    }

    internal interface IConfiguredApplicationLauncher
    {
        bool Launch(ConfiguredApplicationTarget target);
    }

    internal sealed record WindowActionCandidate(object Identity, string Revision, Func<bool> Activate)
    {
        public override string ToString() => nameof(WindowActionCandidate);
    }

    // Any source collection transition revokes captured window contexts, even
    // when an HWND is removed and re-added between two validation calls.
    internal sealed class WindowActionLifetime : IDisposable
    {
        private INotifyCollectionChanged source;
        private bool disposed;
        internal long Generation { get; private set; }
        internal WindowActionLifetime(INotifyCollectionChanged source)
        {
            this.source = source ?? throw new ArgumentNullException(nameof(source));
            source.CollectionChanged += Changed;
        }
        private void Changed(object sender, NotifyCollectionChangedEventArgs args) => Generation++;
        internal bool IsCurrent(long generation) => !disposed && Generation == generation;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Generation++;
            source.CollectionChanged -= Changed;
            source = null;
        }
    }

    // This policy owns no process/window handles. The native source returns
    // current lifetimes; dispatch always resolves the reference a second time.
    internal class DesktopActionTargets : IConfigurableActionTargets, IWindowActionInventory, IApplicationActionInventory, IDisposable
    {
        private readonly Func<IEnumerable<ApplicationInfo>> catalog;
        private readonly Func<IEnumerable<WindowActionCandidate>> windows;
        private readonly IConfiguredApplicationLauncher launcher;
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);
        private readonly Dictionary<string, WindowActionCandidate> tokens = new Dictionary<string, WindowActionCandidate>(StringComparer.Ordinal);
        private bool disposed;

        internal DesktopActionTargets(Func<IEnumerable<ApplicationInfo>> catalog,
            Func<IEnumerable<WindowActionCandidate>> windows, IConfiguredApplicationLauncher launcher)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.windows = windows ?? throw new ArgumentNullException(nameof(windows));
            this.launcher = launcher ?? throw new ArgumentNullException(nameof(launcher));
        }

        private Dictionary<string, ConfiguredApplicationTarget> CatalogSnapshot()
        {
            var result = new Dictionary<string, ConfiguredApplicationTarget>(StringComparer.Ordinal);
            if (disposed) return result;
            var supplied = catalog().Take(1025).ToArray();
            if (supplied.Length > 1024 || disposed) return result;
            var items = supplied.Where(item => item != null).Distinct<ApplicationInfo>(ReferenceEqualityComparer.Instance);
            var duplicates = new HashSet<string>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                // This new path intentionally excludes shortcuts, script/URI
                // commands and elevation preferences. Internal launch is intact.
                if (item.AlwaysAdmin || item.IsStoreApp || !FileMetadataLookup.TryImagePath(item.Path, out _) ||
                    !string.Equals(item.Path, item.Target, StringComparison.Ordinal) ||
                    HasCommandSuffix(item.Path)) continue;
                string id;
                try { id = "catalog." + Convert.ToHexString(SHA256.HashData(StrictUtf8.GetBytes(item.Path))).ToLowerInvariant(); }
                catch (EncoderFallbackException) { continue; }
                if (!result.TryAdd(id, new ConfiguredApplicationTarget(item.Path))) duplicates.Add(id);
            }
            foreach (var duplicate in duplicates) result.Remove(duplicate);
            return result;
        }

        private static bool HasCommandSuffix(string path)
        {
            for (int end = path.IndexOf(".exe", StringComparison.OrdinalIgnoreCase); end >= 0;
                end = path.IndexOf(".exe", end + 4, StringComparison.OrdinalIgnoreCase))
                if (end + 4 < path.Length && char.IsWhiteSpace(path[end + 4])) return true;
            return false;
        }

        public IReadOnlyCollection<string> CatalogReferences
        {
            get { try { return Array.AsReadOnly(CatalogSnapshot().Keys.OrderBy(id => id, StringComparer.Ordinal).ToArray()); } catch (Exception) { return Array.Empty<string>(); } }
        }
        public string ReferenceFor(object identity)
        {
            try
            {
                if (disposed || identity is not ApplicationInfo item || !catalog().Take(1025).Any(value => ReferenceEquals(value, item))) return null;
                var reference = "catalog." + Convert.ToHexString(SHA256.HashData(StrictUtf8.GetBytes(item.Path))).ToLowerInvariant();
                return CatalogSnapshot().ContainsKey(reference) ? reference : null;
            }
            catch { return null; }
        }

        public bool CanLaunch(string reference)
        {
            try { return reference != null && CatalogSnapshot().ContainsKey(reference) && !disposed; }
            catch (Exception) { return false; }
        }

        public bool Launch(string reference, Func<bool> admission)
        {
            try
            {
                if (reference == null || !CatalogSnapshot().TryGetValue(reference, out var target) || disposed || admission?.Invoke() != true || disposed) return false;
                return launcher.Launch(target);
            }
            catch (Exception) { return false; }
        }

        private WindowActionCandidate[] WindowSnapshot()
        {
            if (disposed) return Array.Empty<WindowActionCandidate>();
            var supplied = windows().Take(257).ToArray();
            var current = supplied.Length > 256 || disposed ? Array.Empty<WindowActionCandidate>() :
                supplied.Where(item => item?.Identity != null && item.Revision != null && item.Activate != null).ToArray();
            foreach (var token in tokens.Keys.ToArray())
            {
                var previous = tokens[token];
                if (current.Count(item => ReferenceEquals(item.Identity, previous.Identity)) != 1 ||
                    !current.Any(item => ReferenceEquals(item.Identity, previous.Identity) && item.Revision == previous.Revision))
                    tokens.Remove(token);
            }
            return current;
        }

        public IReadOnlyCollection<string> WindowReferences
        {
            get
            {
                try
                {
                    var current = WindowSnapshot();
                    if (disposed) return Array.Empty<string>();
                    foreach (var item in current)
                    {
                        if (current.Count(other => ReferenceEquals(other.Identity, item.Identity)) != 1) continue;
                        if (!tokens.Values.Any(previous => ReferenceEquals(previous.Identity, item.Identity) && previous.Revision == item.Revision))
                            tokens.Add("window." + Guid.NewGuid().ToString("N"), item);
                    }
                    return Array.AsReadOnly(tokens.Keys.ToArray());
                }
                catch (Exception) { tokens.Clear(); return Array.Empty<string>(); }
            }
        }

        private bool ResolveWindow(string reference, out WindowActionCandidate target)
        {
            target = null;
            var current = WindowSnapshot();
            if (reference == null || !tokens.TryGetValue(reference, out var old)) return false;
            target = current.SingleOrDefault(item => ReferenceEquals(item.Identity, old.Identity) && item.Revision == old.Revision);
            return target != null && !disposed;
        }

        public IReadOnlyList<WindowActionReference> CaptureWindowReferences()
        {
            // Use the same token admission and revocation as activation. No
            // caption or second independent window identity index is created.
            _ = WindowReferences;
            return tokens.Select(pair => new WindowActionReference(pair.Key, pair.Value.Identity)).ToArray();
        }

        public bool CanActivate(string reference)
        {
            try { return ResolveWindow(reference, out _); }
            catch (Exception) { return false; }
        }

        public bool Activate(string reference, Func<bool> admission)
        {
            try { return ResolveWindow(reference, out var target) && admission?.Invoke() == true && !disposed && target.Activate(); }
            catch (Exception) { return false; }
        }

        public virtual void Dispose()
        {
            disposed = true;
            tokens.Clear();
        }
    }
}
