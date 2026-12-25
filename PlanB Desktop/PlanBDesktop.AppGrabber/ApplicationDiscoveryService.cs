// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.Services;
using ManagedShell.WindowsTasks;

namespace PlanBDesktop.AppGrabber
{
    // Raw targets are input-only. Neither their diagnostic representation nor
    // the discovery report discloses a private launch target or shortcut name.
    public sealed record ApplicationDiscoveryTarget(bool Packaged, string Target)
    {
        public override string ToString() => nameof(ApplicationDiscoveryTarget);
    }

    // Consumer-owned snapshot callbacks permit desktop, editor and CLI callers
    // to use the same operation without starting the shell or loading a catalog.
    public sealed class ApplicationDiscoveryInputs
    {
        internal Func<CancellationToken, Task<IReadOnlyList<ApplicationDiscoveryTarget>>> Catalog { get; }
        internal Func<CancellationToken, Task<IReadOnlyList<string>>> Registered { get; }
        internal Func<CancellationToken, Task<IReadOnlyList<IntPtr>>> Active { get; }
        public ApplicationDiscoveryInputs(
            Func<CancellationToken, Task<IReadOnlyList<ApplicationDiscoveryTarget>>> catalog = null,
            Func<CancellationToken, Task<IReadOnlyList<string>>> registered = null,
            Func<CancellationToken, Task<IReadOnlyList<IntPtr>>> active = null)
        {
            Catalog = catalog ?? (_ => Task.FromResult<IReadOnlyList<ApplicationDiscoveryTarget>>(Array.Empty<ApplicationDiscoveryTarget>()));
            Registered = registered ?? (_ => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>()));
            Active = active ?? (_ => Task.FromResult<IReadOnlyList<IntPtr>>(Array.Empty<IntPtr>()));
        }
    }

    // Inert until DiscoverAsync. All native readers retain their call-local
    // ownership; no inventory, file handles, callbacks or profile writer survive.
    public sealed class ApplicationDiscoveryService
    {
        private readonly ApplicationDiscoveryInputs inputs;
        private readonly Func<string, CancellationToken, Task<ImageMetadata>> readImage;
        private readonly Func<string, CancellationToken, Task<AppNameInput>> readPackage;
        private readonly Func<IntPtr, CancellationToken, Task<WindowIdentitySnapshot>> readWindow;

        public ApplicationDiscoveryService(ApplicationDiscoveryInputs inputs, FileMetadataLookup images = null, WindowIdentityLookup windows = null)
        {
            this.inputs = inputs ?? throw new ArgumentNullException(nameof(inputs));
            readImage = (images ?? new FileMetadataLookup()).ReadAsync;
            var lookup = windows ?? new WindowIdentityLookup();
            readPackage = lookup.ReadPackageAsync; readWindow = lookup.ReadAsync;
        }
        internal ApplicationDiscoveryService(ApplicationDiscoveryInputs inputs,
            Func<string, CancellationToken, Task<ImageMetadata>> image,
            Func<string, CancellationToken, Task<AppNameInput>> package,
            Func<IntPtr, CancellationToken, Task<WindowIdentitySnapshot>> window)
        { this.inputs = inputs; readImage = image; readPackage = package; readWindow = window; }

        public static ApplicationDiscoveryService ForDesktop(IAppGrabber catalog, ShellManagerService shell,
            FileMetadataLookup images, WindowIdentityLookup windows, Dispatcher dispatcher)
        {
            ArgumentNullException.ThrowIfNull(catalog); ArgumentNullException.ThrowIfNull(shell); ArgumentNullException.ThrowIfNull(dispatcher);
            return new(DesktopInputs(catalog, () => AppGrabberService.RegisteredApplicationIds(),
                () => shell.ShellManager.Tasks.GroupedWindows.OfType<ApplicationWindow>().Select(w => w.Handle).Distinct()
                    .Take(ApplicationDiscovery.MaximumSourceItems + 1).ToArray(), dispatcher), images, windows);
        }
        internal static ApplicationDiscoveryInputs DesktopInputs(IAppGrabber catalog,
            Func<IReadOnlyList<string>> registered, Func<IReadOnlyList<IntPtr>> active, Dispatcher dispatcher) =>
            new(
                token => OnDispatcher(() => CatalogTargets(catalog), dispatcher, token),
                token => Task.Run(registered, token),
                token => OnDispatcher(active, dispatcher, token));
        private static Task<T> OnDispatcher<T>(Func<T> snapshot, Dispatcher dispatcher, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return dispatcher.CheckAccess() ? Task.FromResult(snapshot()) : dispatcher.InvokeAsync(snapshot, DispatcherPriority.Background, token).Task;
        }
        internal static IReadOnlyList<ApplicationDiscoveryTarget> CatalogTargets(IAppGrabber catalog) =>
            catalog.CategoryList.Where(c => c.Type != AppCategoryType.All).SelectMany(c => c).Where(ApplicationTargetSyntax.IsApplication)
                .Take(ApplicationDiscovery.MaximumSourceItems + 1).Select(a => new ApplicationDiscoveryTarget(a.IsStoreApp, a.Target)).ToArray();

        public async Task<ApplicationDiscoveryReport> DiscoverAsync(CancellationToken cancellationToken = default, AppNameAliases knownAliases = null, bool includeKnown = false)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var known = knownAliases ?? ApplicationAliases.Current;
            using var readers = new SemaphoreSlim(8);
            var sources = await Task.WhenAll(
                ReadSource(ApplicationInventorySources.Catalog, inputs.Catalog, ReadCatalog),
                ReadSource(ApplicationInventorySources.RegisteredPackage, inputs.Registered, ReadPackage),
                ReadSource(ApplicationInventorySources.ActiveWindow, inputs.Active, ReadWindow)).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return ApplicationDiscovery.Compile(sources.SelectMany(s => s.Items), known, sources.Sum(s => s.Failed), sources.Sum(s => s.Truncated), includeKnown);

            async Task<(IReadOnlyList<ApplicationDiscoveryObservation> Items, int Failed, int Truncated)> ReadSource<T>(ApplicationInventorySources source,
                Func<CancellationToken, Task<IReadOnlyList<T>>> snapshot, Func<T, ApplicationInventorySources, CancellationToken, Task<ApplicationDiscoveryObservation>> read)
            {
                T[] bounded;
                try
                {
                    var inventory = await snapshot(cancellationToken).ConfigureAwait(false) ?? throw new InvalidOperationException();
                    bounded = inventory.Take(ApplicationDiscovery.MaximumSourceItems + 1).ToArray();
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch { return (Array.Empty<ApplicationDiscoveryObservation>(), 1, 0); }
                var work = bounded.Take(ApplicationDiscovery.MaximumSourceItems).Select(async item =>
                {
                    await readers.WaitAsync(cancellationToken).ConfigureAwait(false);
                    try
                    {
                        try { return await read(item, source, cancellationToken).ConfigureAwait(false); }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                        catch { return new ApplicationDiscoveryObservation(null, null, source, false); }
                    }
                    finally { readers.Release(); }
                }).ToArray();
                return (await Task.WhenAll(work).ConfigureAwait(false), 0, bounded.Length > ApplicationDiscovery.MaximumSourceItems ? 1 : 0);
            }
        }

        private Task<ApplicationDiscoveryObservation> ReadCatalog(ApplicationDiscoveryTarget target, ApplicationInventorySources source, CancellationToken token)
        {
            if (target?.Packaged == true) return ReadPackage(target.Target, source, token);
            return ReadImage(target?.Target, source, token);
        }
        private async Task<ApplicationDiscoveryObservation> ReadImage(string path, ApplicationInventorySources source, CancellationToken token)
        {
            if (!ApplicationTargetSyntax.TryExecutableTarget(path, out var leaf) || !FileMetadataLookup.TryImagePath(path, out _)) return new(null, null, source, false);
            var identity = Token("exe", path.ToUpperInvariant());
            var input = new AppNameInput(ExecutableLeaf: leaf);
            ImageMetadata image;
            try { image = await readImage(path, token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch { image = null; }
            bool available = image?.Revision != null && string.Equals(image.ExecutableLeaf, leaf, StringComparison.OrdinalIgnoreCase);
            return new(identity, available ? image.ApplyTo(input) : input, source, available);
        }
        private async Task<ApplicationDiscoveryObservation> ReadPackage(string id, ApplicationInventorySources source, CancellationToken token)
        {
            if (!AppNameText.TryKey(id, false, out var exact)) return new(null, null, source, false);
            AppNameInput input;
            try { input = await readPackage(exact, token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch { input = null; }
            bool available = input?.ExactAumid == exact;
            return new(Token("aumid", exact), available ? input : new AppNameInput(ExactAumid: exact), source, available);
        }
        private async Task<ApplicationDiscoveryObservation> ReadWindow(IntPtr handle, ApplicationInventorySources source, CancellationToken token)
        {
            if (handle == IntPtr.Zero) return new(null, null, source, false);
            var window = await readWindow(handle, token).ConfigureAwait(false);
            if (window?.Name == null || window.ProcessId == 0) return new(null, null, source, false);
            if (!string.IsNullOrEmpty(window.Name.ExactAumid))
                return AppNameText.TryKey(window.Name.ExactAumid, false, out var exact)
                    ? new(Token("aumid", exact), window.Name, source) : new(null, null, source, false);
            return FileMetadataLookup.TryImagePath(window.ImagePath, out var leaf) && string.Equals(leaf, window.Name.ExecutableLeaf, StringComparison.OrdinalIgnoreCase)
                ? new(Token("exe", window.ImagePath.ToUpperInvariant()), window.Name, source) : new(null, null, source, false);
        }
        private static string Token(string kind, string identity) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\0" + identity)));
    }
}
