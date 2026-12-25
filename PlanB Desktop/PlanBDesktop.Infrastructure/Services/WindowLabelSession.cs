// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.ComponentModel;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using PlanBDesktop.Common;

namespace PlanBDesktop.Infrastructure.Services
{
    /// <summary>Presentation state owned by one window lifetime. L3 owners invalidate
    /// it before replacing a window or identity. Publication is atomic with this token.</summary>
    public sealed class ApplicationNameState : INotifyPropertyChanged
    {
        private readonly object gate = new object();
        private long generation, publication;
        private AppNameResult name;
        private AppNameResult notifiedName;
        private AppNameResult placeholder;
        private AppNameInput input;
        private AppNameResolver policy;
        private long resolvedRevision;
        private WindowMetadataCapture identity;
        private long identityRevision;
        public ApplicationNameState(AppNameResolver resolver = null) => notifiedName = name = placeholder = (resolver ?? new AppNameResolver()).Resolve(new AppNameInput());
        public event PropertyChangedEventHandler PropertyChanged;
        public AppNameResult Name { get { lock (gate) return Rendered(); } }
        private AppNameResult Rendered()
        {
            if (input != null && resolvedRevision != policy.AliasRevision)
            { resolvedRevision = policy.AliasRevision; name = policy.Resolve(input); }
            return name;
        }
        internal void AliasesChanged()
        {
            bool changed;
            lock (gate) { changed = notifiedName != Rendered(); notifiedName = name; }
            if (changed) PropertyChanged?.Invoke(this, new(nameof(Name)));
        }
        // Opaque lifetime token: identity metadata never enters a binding or label.
        public long IdentityRevision { get { lock (gate) return identityRevision; } }
        public bool HasIdentity { get { lock (gate) return identity != null; } }
        public bool AumidUnavailable { get { lock (gate) return identity?.AumidUnavailable == true; } }
        // Only verified lookup keys escape for rule matching; never a label or title.
        public AppNameInput IdentityKeys { get { lock (gate) return identity == null || input == null ? null :
            new AppNameInput(ExactAumid: input.ExactAumid, ExecutableLeaf: input.ExecutableLeaf); } }
        public string IdentityImagePath { get { lock (gate) return identity?.ImagePath; } }
        internal long Generation { get { lock (gate) return generation; } }
        public void Invalidate()
        {
            PropertyChangedEventHandler handler;
            bool nameChanged;
            lock (gate)
            {
                generation++; publication++; nameChanged = Rendered() != placeholder || notifiedName != placeholder; notifiedName = name = placeholder;
                identity = null; identityRevision++; handler = PropertyChanged;
                input = null; policy = null;
            }
            handler?.Invoke(this, new PropertyChangedEventArgs(nameof(IdentityRevision)));
            if (nameChanged) handler?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
        internal void SetPlaceholder(long expected, AppNameResult value) { lock (gate) if (generation == expected) placeholder = value; }
        internal long Reserve(long expected) { lock (gate) return generation == expected ? ++publication : -1; }
        internal void Cancel(long ticket) { lock (gate) if (publication == ticket) publication++; }
        internal Action Commit(long expected, long ticket, AppNameResult result, WindowMetadataCapture observedIdentity,
            AppNameInput nameInput = null, AppNameResolver resolver = null)
        {
            lock (gate)
            {
                if (generation != expected || publication != ticket) return null;
                var previous = notifiedName;
                if (nameInput != null && resolver != null) result = resolver.Resolve(nameInput);
                bool nameChanged = previous != result;
                bool identityChanged = identity != observedIdentity;
                notifiedName = name = result;
                input = nameInput; policy = resolver;
                resolvedRevision = resolver?.AliasRevision ?? 0;
                identity = observedIdentity;
                if (!nameChanged && !identityChanged) return null;
                if (identityChanged) identityRevision++;
                var handler = PropertyChanged;
                return handler == null ? null : () =>
                {
                    if (identityChanged) handler(this, new PropertyChangedEventArgs(nameof(IdentityRevision)));
                    if (nameChanged) handler(this, new PropertyChangedEventArgs(nameof(Name)));
                };
            }
        }
    }

    /// <summary>No native work or blocking wait occurs in a UI callback. Pending work
    /// and queued UI posts hold only a weak reference to the presentation target.</summary>
    public sealed class WindowLabelSession : IDisposable
    {
        private readonly object gate = new object();
        private readonly WindowMetadataService service;
        private readonly WeakReference<ApplicationNameState> target;
        private readonly IntPtr window;
        private readonly SynchronizationContext dispatcher;
        private AppNameResolver resolver;
        private AppNameInput metadata;
        private WindowMetadataCapture identity;
        private CancellationTokenSource pending;
        private long epoch, view, aliasRevision, ownerGeneration, ticket;
        private bool disposed;
        private readonly EventHandler aliasesChanged;

        internal WindowLabelSession(WindowMetadataService service, ApplicationNameState target, IntPtr window,
            SynchronizationContext dispatcher, AppNameResolver resolver)
        {
            this.service = service ?? throw new ArgumentNullException(nameof(service));
            ArgumentNullException.ThrowIfNull(target);
            this.target = new WeakReference<ApplicationNameState>(target); this.window = window;
            ownerGeneration = target.Generation;
            this.dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher)); this.resolver = resolver;
            var weak = new WeakReference<WindowLabelSession>(this);
            EventHandler handler = null;
            handler = (sender, args) =>
            {
                if (weak.TryGetTarget(out var session)) session.AliasesChanged(sender, args);
                else ApplicationAliases.Changed -= handler;
            };
            ApplicationAliases.Changed += aliasesChanged = handler;
        }
        private void AliasesChanged(object sender, EventArgs args)
        {
            // Alias publication runs on the owning UI thread. Cached input is
            // resolved lazily from the one snapshot, including during revalidation.
            // Do not touch request epochs, identities, pending I/O or metadata.
            if (!disposed && !service.IsStopping && target.TryGetTarget(out var state) && state.Generation == ownerGeneration)
                state.AliasesChanged();
        }
        public Task RefreshAsync(CultureInfo culture, bool resetPlaceholder = true)
        {
            SendOrPostCallback post;
            long request, generation;
            CancellationToken token;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (!target.TryGetTarget(out var state)) return Task.CompletedTask;
                pending?.Cancel(); pending?.Dispose(); pending = new CancellationTokenSource();
                request = ++epoch; generation = state.Generation;
                ownerGeneration = generation;
                metadata = null; ++view;
                if (resetPlaceholder) identity = null;
                post = resetPlaceholder ? Prepare(request, view, generation, resolver.Resolve(new AppNameInput())) : null;
                token = pending.Token;
            }
            Dispatch(post);
            return Read(request, generation, culture, token);
        }
        public void UpdateAliases(AppNameResolver aliases, long revision)
        {
            ArgumentNullException.ThrowIfNull(aliases);
            SendOrPostCallback post;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (revision <= aliasRevision) return;
                resolver = aliases; aliasRevision = revision; ++view;
                if (target.TryGetTarget(out var state)) state.SetPlaceholder(ownerGeneration, resolver.Resolve(new AppNameInput()));
                post = Prepare(epoch, view, ownerGeneration, resolver.Resolve(metadata ?? new AppNameInput()));
            }
            Dispatch(post);
        }
        private async Task Read(long request, long generation, CultureInfo culture, CancellationToken token)
        {
            WindowMetadataService.WindowNameObservation observation;
            try { observation = await service.ReadObservationAsync(window, culture, token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            catch (Exception) { observation = null; } // optional metadata failure, never an exception message label
            SendOrPostCallback post;
            lock (gate)
            {
                if (disposed || request != epoch || token.IsCancellationRequested || service.IsStopping) return;
                metadata = observation?.Name; identity = observation?.Identity;
                post = Prepare(request, ++view, generation, resolver.Resolve(metadata ?? new AppNameInput()));
            }
            Dispatch(post);
        }
        private SendOrPostCallback Prepare(long request, long version, long generation, AppNameResult name)
        {
            var observedIdentity = identity;
            var observedInput = metadata;
            var observedResolver = resolver;
            if (!target.TryGetTarget(out var state)) return null;
            long reserved = ticket = state.Reserve(generation);
            if (reserved < 0) return null;
            var weak = new WeakReference<WindowLabelSession>(this);
            return _ =>
            {
                if (!weak.TryGetTarget(out var session)) return;
                ApplicationNameState current;
                lock (session.gate)
                {
                    if (session.disposed || session.epoch != request || session.view != version || session.service.IsStopping) return;
                    if (!session.target.TryGetTarget(out current)) return;
                }
                session.service.Publish(current, generation, reserved, name, observedIdentity, observedInput, observedResolver);
            };
        }
        private void Dispatch(SendOrPostCallback post)
        {
            if (post == null) return;
            try { dispatcher.Post(post, null); }
            catch (Exception ex) when (ex is InvalidOperationException || ex is OperationCanceledException)
            { /* a dispatcher already shutting down cannot receive another label */ }
        }
        public void Dispose()
        {
            lock (gate)
            {
                if (disposed) return; disposed = true; ++epoch; ++view;
                ApplicationAliases.Changed -= aliasesChanged;
                pending?.Cancel(); pending?.Dispose(); pending = null; metadata = null; resolver = null;
                if (target.TryGetTarget(out var state)) state.Cancel(ticket);
            }
        }
    }
}
