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
        private List<HotKey> programsMenuHotKeys = new List<HotKey>();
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
                case nameof(_settings.EnableProgramsMenu):
                case nameof(_settings.EnableWinKey):
                    if (_settings.EnableWinKey && _settings.EnableProgramsMenu)
                    {
                        registerWinKey();
                    }
                    else
                    {
                        unregisterWinKey();
                    }
                    break;
            }
        }

        private void RegisterHotkeys()
        {
            try { registerCairoMenuHotKey(); }
            catch { System.Diagnostics.Trace.TraceWarning("Menu hotkey unavailable at startup."); }
            try { registerWinKey(); }
            catch { System.Diagnostics.Trace.TraceWarning("Programs hotkeys unavailable at startup."); }
        }

        private void registerCairoMenuHotKey()
        {
            OnDispatcher(() =>
            {
                if (!disposed) cairoMenuHotKey = HotKeyManager.Replace(cairoMenuHotKey, _settings.CairoMenuHotKey, OnToggleCairoMenu, _settings.EnableCairoMenuHotKey);
            });
        }

        private void registerWinKey()
        {
            OnDispatcher(() =>
            {
                if (disposed || !EnvironmentHelper.IsAppRunningAsShell || !_settings.EnableWinKey || !_settings.EnableProgramsMenu) return;
                /*if (keyboardListener == null)
                    keyboardListener = new LowLevelKeyboardListener();

                keyboardListener.OnKeyPressed += keyboardListener_OnKeyPressed;
                keyboardListener.HookKeyboard();*/

                var additions = new List<HotKey>();
                try
                {
                    Add(Key.LWin, HotKeyModifier.Win | HotKeyModifier.NoRepeat);
                    Add(Key.RWin, HotKeyModifier.Win | HotKeyModifier.NoRepeat);
                    Add(Key.Escape, HotKeyModifier.Ctrl | HotKeyModifier.NoRepeat);
                    programsMenuHotKeys.AddRange(additions);
                }
                catch
                {
                    foreach (var hotkey in additions)
                        try { hotkey.Unregister(); hotkey.Dispose(); }
                        catch { programsMenuHotKeys.Add(hotkey); } // retain ownership for compensation/retry
                    throw;
                }
                void Add(Key key, HotKeyModifier modifiers)
                {
                    if (programsMenuHotKeys.Exists(h => h.IsRegistered && h.Key == key && h.KeyModifiers == modifiers)) return;
                    additions.Add(HotKeyManager.Replace(null, new HotKey(key, modifiers, OnToggleProgramsMenu, false), true));
                }
            });
        }

        private void unregisterCairoMenuHotKey()
        {
            cairoMenuHotKey?.Unregister();
            cairoMenuHotKey?.Dispose();
            cairoMenuHotKey = null;
        }

        private void unregisterWinKey()
        {
            bool failed = false;
            for (int i = programsMenuHotKeys.Count - 1; i >= 0; i--)
            {
                try { programsMenuHotKeys[i].Unregister(); programsMenuHotKeys[i].Dispose(); programsMenuHotKeys.RemoveAt(i); }
                catch { failed = true; }
            }
            if (failed) throw new System.InvalidOperationException("Programs hotkey cleanup failed.");
        }

        public override void Dispose()
        {
            disposed = true;
            _settings.PropertyChanged -= Settings_PropertyChanged;
            try
            {
                OnDispatcher(() =>
                {
                    try { unregisterCairoMenuHotKey(); }
                    finally { unregisterWinKey(); }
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

        private void OnToggleProgramsMenu(HotKey obj)
        {
            _commandService.InvokeCommand("ToggleProgramsMenu");
        }
    }
}
