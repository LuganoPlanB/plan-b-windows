// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using PlanBDesktop.Application.Interfaces;
using PlanBDesktop.Application.Structs;
using PlanBDesktop.Common.Localization;
using System.Collections.Generic;

namespace PlanBDesktop.AppGrabber.Commands
{
    public class OpenAppGrabberCommand : IPlanBCommand
    {
        public IPlanBCommandInfo Info => _info;

        private readonly IAppGrabber _appGrabber;
        private readonly OpenAppGrabberCommandInfo _info = new OpenAppGrabberCommandInfo();

        public OpenAppGrabberCommand(IAppGrabber appGrabber) {
            _appGrabber = appGrabber;
            _info.IsAvailable = _appGrabber != null;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            _appGrabber?.ShowDialog();

            return _appGrabber != null;
        }
    }

    public class OpenAppGrabberCommandInfo : IPlanBCommandInfo
    {
        public string Identifier => "OpenAppGrabber";

        public string Description => "Opens the App Grabber.";

        public string Label => DisplayString.sAppGrabber;

        private bool _isAvailable;
        public bool IsAvailable
        {
            get => _isAvailable;
            internal set
            {
                _isAvailable = value;
            }
        }

        public IReadOnlyCollection<PlanBCommandParameter> Parameters => null;
    }
}
