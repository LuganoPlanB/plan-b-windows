// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;
using ManagedShell.Common.Helpers;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace PlanBDesktop.Commands
{
    public class HibernateCommand : IPlanBCommand, IDisposable
    {
        public IPlanBCommandInfo Info => _info;

        private readonly Settings _settings;
        private readonly HibernateCommandInfo _info = new HibernateCommandInfo();

        public HibernateCommand(Settings settings)
        {
            _settings = settings;
            _settings.PropertyChanged += Settings_PropertyChanged;
            SetAvailable();
        }

        private void SetAvailable()
        {
            _info.IsAvailable = _settings.ShowHibernate && PowerHelper.CanHibernate();
        }

        private void Settings_PropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "ShowHibernate")
            {
                SetAvailable();
            }
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            PowerHelper.Hibernate();

            return true;
        }

        public void Dispose()
        {
            _settings.PropertyChanged -= Settings_PropertyChanged;
        }
    }

    public class HibernateCommandInfo : IPlanBCommandInfo, INotifyPropertyChanged
    {
        public string Identifier => "Hibernate";

        public string Description => "Hibernates the system.";

        public string Label => DisplayString.sPlanBMenu_Hibernate;

        private bool _isAvailable;
        public bool IsAvailable
        {
            get => _isAvailable;
            internal set
            {
                if (value == _isAvailable) return;
                _isAvailable = value;
                OnPropertyChanged();
            }
        }

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;

        public event PropertyChangedEventHandler PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
