using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common.Localization;
using System.Collections.Generic;

namespace CairoDesktop.Commands
{
    public class OpenCairoSettingsCommand : ICairoCommand
    {
        public ICairoCommandInfo Info => _info;

        private readonly ISettingsUIService _settingsUIService;
        private readonly OpenCairoSettingsCommandInfo _info = new OpenCairoSettingsCommandInfo();

        public OpenCairoSettingsCommand(ISettingsUIService settingsUIService)
        {
            _settingsUIService = settingsUIService;
            _info.IsAvailable = _settingsUIService != null;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            if (parameters.Length != 0) return false;
            _settingsUIService?.Show();

            return _settingsUIService != null;
        }
    }

    public class OpenCairoSettingsCommandInfo : ICairoCommandInfo
    {
        public string Identifier => "OpenCairoSettings";

        public string Description => "Opens the Plan-B Windows settings window.";

        public string Label => DisplayString.sCairoMenu_CairoSettings;

        private bool _isAvailable;
        public bool IsAvailable
        {
            get => _isAvailable;
            internal set
            {
                _isAvailable = value;
            }
        }

        public IReadOnlyCollection<CairoCommandParameter> Parameters => null;
    }
}
