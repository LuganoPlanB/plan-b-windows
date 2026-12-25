// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Helpers;
using PlanBDesktop.Infrastructure.ObjectModel;
using System;
using System.Collections.Generic;
using System.Windows.Controls;

namespace PlanBDesktop.MenuBarExtensions
{
    class SearchMenuBarExtension : UserControlMenuBarExtension, IDisposable
    {
        private readonly Settings _settings;
        private readonly List<Search> _searchList = new List<Search>();
        private DesktopSearchIndex _index;
        private bool _disposed;
        public override PlanBDesktop.Application.Structs.WidgetDescriptor WidgetDescriptor => Describe("search");
        public override bool IsEnabled(IMenuBar host) => !_disposed && _settings.EnableMenuExtraSearch;

        internal SearchMenuBarExtension(Settings settings)
        {
            _settings = settings;
        }

        public override UserControl StartControl(IMenuBar host)
        {
            if (!IsEnabled(host))
                return null;

            _index ??= new DesktopSearchIndex();
            var search = new Search(host, _index);
            _searchList.Add(search);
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

        private void StopSearch()
        {
            _index?.Dispose();
            _index = null;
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
