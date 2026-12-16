using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace CairoDesktop.Common
{
    public class SettingsFile<T> : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private static JsonSerializerOptions options = new JsonSerializerOptions()
        {
            IgnoreReadOnlyProperties = true,
            WriteIndented = true,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        private string _fileName;
        private bool _canSave;
        private readonly Func<T, bool> _validate;

        private T _settings;
        public T Settings
        {
            get => _settings;
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                _settings = value;
                OnPropertyChanged();
                SaveToFile();
            }
        }

        public SettingsFile(string fileName, T defaultSettings) : this(fileName, defaultSettings, null) { }

        public SettingsFile(string fileName, T defaultSettings, Func<T, bool> validate)
        {
            _fileName = fileName;
            _settings = defaultSettings;
            _validate = validate;

            LoadFromFile();
        }

        private void LoadFromFile()
        {
            var store = new SettingsStore<T>(_fileName, _settings, _validate);
            _settings = store.Value;
            _canSave = store.CanSave;
            ShellLogger.Info($"SettingsFile: {store.Diagnostic}");
        }

        private void SaveToFile()
        {
            if (!_canSave) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_fileName));

                string jsonString = JsonSerializer.Serialize(Settings, options);
                File.WriteAllText(_fileName, jsonString);
            }
            catch (Exception ex)
            {
                ShellLogger.Error($"SettingsFile: Error saving settings file: {ex.Message}");
            }
        }

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
