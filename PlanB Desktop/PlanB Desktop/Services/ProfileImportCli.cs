// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using PlanBDesktop.Common;
using PlanBDesktop.AppGrabber;
using ApplicationIdentity = PlanBDesktop.Common.ApplicationIdentity;

namespace PlanBDesktop.Services
{
    internal static class ProfileImportCli
    {
        internal static int Run(string[] args, ApplicationProfile profile, TextWriter output, TextWriter error)
        {
            try
            {
                if (args.Length > 256) throw new ArgumentException("Too many profile options.");
                var sources = new Dictionary<string, string>(StringComparer.Ordinal);
                var renames = new Dictionary<string, string>(StringComparer.Ordinal);
                var omitted = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 2; i < args.Length; i++)
                {
                    string key = args[i];
                    if (++i >= args.Length || args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException("Option requires a value.");
                    string value = args[i];
                    if (key == "--rename-setting")
                    {
                        string[] pair = value.Split('=');
                        if (pair.Length != 2 || pair.Any(string.IsNullOrWhiteSpace) || !renames.TryAdd(pair[0], pair[1]))
                            throw new ArgumentException("Use unique source=destination field mappings.");
                    }
                    else if (key == "--omit-setting")
                    {
                        if (string.IsNullOrWhiteSpace(value) || value == "$version" || !omitted.Add(value)) throw new ArgumentException("Invalid omitted setting.");
                    }
                    else if (key is not ("--settings" or "--stacks" or "--programs") || !sources.TryAdd(key, value))
                        throw new ArgumentException("Unknown or duplicate profile option.");
                }
                if (sources.Count == 0 || !sources.ContainsKey("--settings") && (renames.Count != 0 || omitted.Count != 0))
                    throw new ArgumentException("Select source files explicitly. Field mappings require --settings.");
                if (!ApplicationIdentity.TryAcquireInstance(ApplicationIdentity.MutexName, out var mutex))
                { mutex.Dispose(); error.WriteLine("Close Plan-B Windows before importing."); return 4; }
                using (mutex)
                {
                    try
                    {
                        int copied = 0;
                        foreach (var source in sources)
                        {
                            string target = source.Key == "--settings" ? profile.SettingsFile : source.Key == "--stacks" ? profile.StacksFile : profile.AppGrabberFile;
                            byte[] Prepare(byte[] bytes)
                            {
                                if (source.Key == "--settings") return ProfileMigration.Settings(bytes, renames, omitted);
                                if (source.Key == "--stacks") return ProfileMigration.Stacks(bytes);
                                CategoryList.ValidateProfile(bytes);
                                return bytes;
                            }
                            if (ProfileMigration.Import(source.Value, target, Prepare)) copied++;
                        }
                        output.WriteLine("Imported " + copied + " selected profile files; originals and migration backups retained.");
                        return 0;
                    }
                    finally { mutex.ReleaseMutex(); }
                }
            }
            catch (Exception ex) when (ex is ArgumentException || ex is IOException || ex is UnauthorizedAccessException ||
                ex is System.Text.Json.JsonException || ex is System.Xml.XmlException || ex is NotSupportedException || ex is InvalidOperationException)
            { error.WriteLine("Profile import refused: " + ex.Message); return 3; }
        }
    }
}
