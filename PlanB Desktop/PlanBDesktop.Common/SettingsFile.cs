// SPDX-FileCopyrightText: 2019 Cairo Development Team and community contributors
// SPDX-License-Identifier: Apache-2.0 AND GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
// Modifications are licensed under GPL-3.0-or-later.

using ManagedShell.Common.Helpers;
using ManagedShell.Common.Logging;
using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;

namespace PlanBDesktop.Common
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
        private readonly object _valueGate = new object();
        private SettingsWriter _writer;
        private volatile bool _saveRejected;
        private string _saveError;
        public string LastSaveError => _saveError ?? _writer.LastError;
        public IReadOnlyCollection<string> LoadedProperties { get; private set; }

        private T _settings;
        public T Settings
        {
            get => _settings;
            set
            {
                if (value == null) throw new ArgumentNullException(nameof(value));
                lock (_valueGate)
                {
                    _settings = value;
                    SaveToFile();
                }
                OnPropertyChanged();
            }
        }

        public SettingsFile(string fileName, T defaultSettings) : this(fileName, defaultSettings, null) { }

        public SettingsFile(string fileName, T defaultSettings, Func<T, bool> validate)
        {
            _fileName = fileName;
            _settings = defaultSettings;
            _validate = validate;

            LoadFromFile();
            _writer = new SettingsWriter(json => SettingsAtomicWrite.Commit(_fileName, json, defaultSettings, _validate));
        }

        private void LoadFromFile()
        {
            var store = new SettingsStore<T>(_fileName, _settings, _validate);
            _settings = store.Value;
            LoadedProperties = store.LoadedProperties;
            _canSave = store.CanSave || store.CanRecover;
            ShellLogger.Info($"SettingsFile: {store.Diagnostic}");
        }

        private void SaveToFile()
        {
            if (!_canSave)
            {
                _saveRejected = true;
                _saveError = "Automatic settings saves are protected. Recover originals before restarting.";
                return;
            }
            try
            {
                if (_validate != null && !_validate(Settings)) throw new ArgumentException("Invalid settings.");
                string jsonString = JsonSerializer.Serialize(Settings, options);
                _writer.Enqueue(jsonString);
                _saveRejected = false;
                _saveError = null;
            }
            catch (Exception ex)
            {
                _saveRejected = true;
                _saveError = ex.Message;
                ShellLogger.Error($"SettingsFile: Error saving settings file: {ex.Message}");
            }
        }

        public bool Flush(TimeSpan timeout, CancellationToken cancellation = default)
            => _writer.Flush(timeout, cancellation) && !_saveRejected;

        protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
