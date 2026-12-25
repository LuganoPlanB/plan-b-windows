// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Infrastructure.ObjectModel;
using ManagedShell.Common.Helpers;
using ManagedShell.Interop;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using PlanBDesktop.Common.Helpers;

namespace PlanBDesktop.MenuBarExtensions
{
    class SearchMenuBarExtension : UserControlMenuBarExtension, IDisposable
    {
        private readonly IPlanBApplication _planBApplication;
        private readonly Settings _settings;
        private readonly List<Search> _searchList = new List<Search>();
        private ObjectDataProvider _odp;
        private DispatcherTimer _searchCheck;
        private int _generation;
        private bool _providerPending;
        private bool _disposed;
        public override PlanBDesktop.Application.Structs.WidgetDescriptor WidgetDescriptor => Describe("search");
        public override bool IsEnabled(IMenuBar host) => !_disposed && _settings.EnableMenuExtraSearch;

        internal SearchMenuBarExtension(IPlanBApplication planBApplication, Settings settings)
        {
            _planBApplication = planBApplication;
            _settings = settings;
        }

        public override UserControl StartControl(IMenuBar host)
        {
            if (!IsEnabled(host))
                return null;

            Search search = new Search(host, _odp);
            _searchList.Add(search);
            try { if (_searchList.Count == 1) SetupSearch(); }
            catch { StopControl(host, search); throw; }
            return search;
        }

        public override void StopControl(IMenuBar host, UserControl control)
        {
            if (control is Search search && _searchList.Contains(search))
            {
                search.Host = null;
                _searchList.Remove(search);
                try { search.Stop(); }
                finally { if (_searchList.Count == 0) StopSearch(); }
            }
        }

        private void SetupSearch()
        {
            if (_disposed || _searchCheck != null || _odp != null || _providerPending) return;
            // Show the search button only if the service is running
            if (WindowsServices.QueryStatus("WSearch") == ServiceStatus.Running)
            {
                SetSearchProvider();
            }
            else
            {
                _searchCheck = new DispatcherTimer(DispatcherPriority.Background, Dispatcher.CurrentDispatcher)
                {
                    Interval = new TimeSpan(0, 0, 5)
                };
                _searchCheck.Tick += searchCheck_Tick;
                _searchCheck.Start();
            }
        }

        private void searchCheck_Tick(object sender, EventArgs e)
        {
            if (WindowsServices.QueryStatus("WSearch") == ServiceStatus.Running)
            {
                SetSearchProvider();
                StopTimer();
            }
        }

        private void SetSearchProvider()
        {
            if (_disposed || _odp != null || _providerPending || _searchList.Count == 0)
            {
                return;
            }
            _providerPending = true;
            int generation = _generation;

            var thread = new Thread(() =>
            {
                // this sometimes takes a while
                Type provider = typeof(SearchHelper);

                try { _planBApplication.Dispatch(() =>
                {
                    if (_disposed || generation != _generation || _searchList.Count == 0) return;
                    _providerPending = false;
                    try
                    {
                        _odp = new ObjectDataProvider { ObjectType = provider };
                        foreach (var search in _searchList) search.SetSearchProvider(_odp);
                    }
                    catch (Exception)
                    {
                        _odp = null;
                        System.Diagnostics.Trace.TraceWarning("Search provider unavailable.");
                    }
                }); }
                catch (InvalidOperationException) { /* Dispatcher shutdown rejects late publication. */ }
                catch (System.Threading.Tasks.TaskCanceledException) { }
            })
            {
                IsBackground = true
            };

            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        private void StopTimer()
        {
            if (_searchCheck == null) return;
            _searchCheck.Stop(); _searchCheck.Tick -= searchCheck_Tick; _searchCheck = null;
        }
        private void StopSearch()
        {
            _generation++; _providerPending = false; StopTimer();
            var provider = _odp; _odp = null;
            if (provider?.Data is IDisposable disposable) disposable.Dispose();
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            var errors = new List<Exception>();
            foreach (var search in _searchList.ToArray())
                try { StopControl(search.Host, search); } catch (Exception error) { errors.Add(error); }
            try { StopSearch(); } catch (Exception error) { errors.Add(error); }
            if (errors.Count != 0) throw new AggregateException(errors);
        }

        internal void OnShowSearch()
        {
            foreach (Search search in _searchList)
            {
                if (_settings.EnableMenuBarMultiMon)
                {
                    if (CursorHelper.IsCursorOnScreen(System.Windows.Forms.Screen.FromHandle(search.Host.GetHandle())))
                    {
                        search.ToggleSearch();
                        return;
                    }

                    continue;
                }

                search.ToggleSearch();
            }
        }
    }
}
