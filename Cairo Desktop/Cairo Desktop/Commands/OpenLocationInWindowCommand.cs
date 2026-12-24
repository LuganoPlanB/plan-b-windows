using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using CairoDesktop.Infrastructure.ObjectModel;
using ManagedShell.Common.Helpers;
using ManagedShell.ShellFolders;
using System;
using System.Collections.Generic;
using System.Text;

namespace CairoDesktop.Commands
{
    public class OpenLocationInWindowCommand : ICairoCommand
    {
        public ICairoCommandInfo Info => _info;

        private readonly Settings _settings;
        private readonly OpenLocationInWindowCommandInfo _info = new OpenLocationInWindowCommandInfo();

        public OpenLocationInWindowCommand(Settings settings)
        {
            _settings = settings;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            string path = null;

            foreach (var parameter in parameters)
            {
                switch (parameter.name)
                {
                    case "Path":
                        if (parameter.value is string _path)
                        {
                            path = _path;
                        }
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            var args = Environment.ExpandEnvironmentVariables(path);
            var filename = Environment.ExpandEnvironmentVariables(_settings.FileManager);

            return ShellHelper.StartProcess(filename, QuoteLocation(args));
        }

        // A drive root or UNC folder may end in a backslash. Escape it before
        // the closing quote so the file manager receives exactly one target.
        internal static string QuoteLocation(string path)
        {
            var result = new StringBuilder("\"");
            int backslashes = 0;
            foreach (char character in path)
            {
                if (character == '\\') { backslashes++; continue; }
                result.Append('\\', character == '"' ? backslashes * 2 + 1 : backslashes);
                result.Append(character);
                backslashes = 0;
            }
            result.Append('\\', backslashes * 2);
            return result.Append('"').ToString();
        }
    }

    public class OpenLocationInWindowCommandInfo : IShellFolderCommandInfo
    {
        public string Identifier => "OpenLocationInWindow";

        public string Description => "Opens the specified location in a new window.";

        public string Label => DisplayString.sStacks_OpenInNewWindow;

        public bool IsAvailable => true;

        private List<CairoCommandParameter> _parameters = new List<CairoCommandParameter>()
        {
            new CairoCommandParameter {
                Name = "Path",
                Description = "Path to open",
                IsRequired = true
            }
        };

        public IReadOnlyCollection<CairoCommandParameter> Parameters => _parameters;

        public string LabelForShellFolder(ShellFolder folder)
        {
            return Label;
        }

        public bool IsAvailableForShellFolder(ShellFolder folder)
        {
            return IsAvailable;
        }
    }
}
