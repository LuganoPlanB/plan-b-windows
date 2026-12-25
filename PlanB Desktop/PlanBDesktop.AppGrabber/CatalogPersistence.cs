// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation
using System;
using System.IO;
using System.Security.Cryptography;
using PlanBDesktop.Common;
using PlanBDesktop.Common.Localization;

namespace PlanBDesktop.AppGrabber
{
    public enum CatalogSaveStatus { Saved, Unchanged, Protected, Conflict, Failed }

    public sealed class CatalogSaveResult : EventArgs
    {
        public CatalogSaveStatus Status { get; }
        public bool Succeeded => Status == CatalogSaveStatus.Saved || Status == CatalogSaveStatus.Unchanged;
        public string Message => Succeeded ? "" : Status == CatalogSaveStatus.Conflict ?
            DisplayString.sProgramsMenu_SaveConflict : DisplayString.sProgramsMenu_SaveFailed;
        public CatalogSaveResult(CatalogSaveStatus status) => Status = status;
    }

    // Owns the on-disk revision. No exception, path or application metadata is a UI message.
    internal sealed class CatalogPersistence
    {
        private readonly string path;
        private string revision;
        internal CategoryList Value { get; }
        internal string Diagnostic { get; }
        internal bool IsNew { get; }
        internal Action<string> Phase { get; set; }

        internal CatalogPersistence(string path)
        {
            this.path = path;
            string before = Fingerprint();
            var store = new SettingsStore<CategoryList>(path, new CategoryList(true), read: CategoryList.ReadXml);
            Value = store.Value;
            Diagnostic = store.PrimaryValid ? "Loaded primary settings." : store.CanRecover ? "Recovered backup." : "Using defaults.";
            IsNew = store.CanSave && !store.PrimaryValid;
            string after = Fingerprint();
            revision = before == after ? after : null;
        }

        private string Fingerprint()
        {
            try { return Hash(path) + ":" + Hash(path + ".bak"); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return null; }
        }

        private static string Hash(string file)
        {
            try { return Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))); }
            catch (FileNotFoundException) { return "missing"; }
            catch (DirectoryNotFoundException) { return "missing"; }
        }

        internal CatalogSaveResult Save(CategoryList categories)
        {
            try
            {
                if (revision == null || Fingerprint() != revision) return new CatalogSaveResult(CatalogSaveStatus.Conflict);
                var store = new SettingsStore<CategoryList>(path, new CategoryList(true), read: CategoryList.ReadXml);
                if (!store.CanSave && !store.CanRecover) return new CatalogSaveResult(CatalogSaveStatus.Protected);
                string xml = categories.ToXml();
                CategoryList.ParseXml(xml);
                SettingsAtomicWrite.Commit(path, xml, new CategoryList(true), null, read: CategoryList.ReadXml,
                    phase: phase => Phase?.Invoke(phase), beforeCommit: () => {
                        if (Fingerprint() != revision) throw new CatalogConflictException();
                    });
                revision = Fingerprint();
                return new CatalogSaveResult(CatalogSaveStatus.Saved);
            }
            catch (CatalogConflictException) { return new CatalogSaveResult(CatalogSaveStatus.Conflict); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is System.Xml.XmlException ||
                ex is NotSupportedException || ex is ArgumentException || ex is InvalidOperationException)
            { return new CatalogSaveResult(CatalogSaveStatus.Failed); }
        }

        private sealed class CatalogConflictException : IOException { }
    }
}
