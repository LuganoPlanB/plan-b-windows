using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.Infrastructure.DependencyInjection;
using ManagedShell.Common.Helpers;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Input;
using System.Windows.Threading;

namespace CairoDesktop.MenuBar.Services
{
    public sealed class MenuBarHotKeyService : CairoBackgroundService
    {
        private HotKey cairoMenuHotKey;
        private bool disposed;
        private readonly Dispatcher dispatcher;

        // private LowLevelKeyboardListener keyboardListener; // temporarily removed due to stuck key issue, commented out to prevent warnings

        private readonly ICommandService _commandService;
        private readonly Settings _settings;

        public MenuBarHotKeyService(ICairoApplication cairoApplication, ICommandService commandService, Settings settings)
        {
            _settings = settings;
            dispatcher = System.Windows.Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
            _settings.PropertyChanged += Settings_PropertyChanged;

            ServiceStartTask = new Task(RegisterHotkeys);
            _commandService = commandService;
        }

        private void Settings_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.PropertyName)) return;

            switch (e.PropertyName)
            {
                case nameof(_settings.CairoMenuHotKey):
                case nameof(_settings.EnableCairoMenuHotKey):
                    registerCairoMenuHotKey();
                    break;
            }
        }

        private void RegisterHotkeys()
        {
            try { registerCairoMenuHotKey(); }
            catch { System.Diagnostics.Trace.TraceWarning("Menu hotkey unavailable at startup."); }
        }

        private void registerCairoMenuHotKey()
        {
            OnDispatcher(() =>
            {
                if (!disposed) cairoMenuHotKey = HotKeyManager.Replace(cairoMenuHotKey, _settings.CairoMenuHotKey, OnToggleCairoMenu, _settings.EnableCairoMenuHotKey);
            });
        }

        private void unregisterCairoMenuHotKey()
        {
            cairoMenuHotKey?.Unregister();
            cairoMenuHotKey?.Dispose();
            cairoMenuHotKey = null;
        }

        public override void Dispose()
        {
            disposed = true;
            _settings.PropertyChanged -= Settings_PropertyChanged;
            try
            {
                OnDispatcher(() =>
                {
                    unregisterCairoMenuHotKey();
                });
            }
            finally { base.Dispose(); }
        }

        private void OnDispatcher(System.Action action)
        {
            if (dispatcher.CheckAccess()) action();
            else dispatcher.Invoke(action);
        }

        private void OnToggleCairoMenu(HotKey obj)
        {
            _commandService.InvokeCommand("ToggleCairoMenu");
        }

    }
}
