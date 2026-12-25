// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026-2027 Denis Roio, Plan B foundation

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace PlanBDesktop.Common
{
    // Persisted intent is independent of the currently navigable shell folders.
    internal sealed class StacksPersistence
    {
        private readonly string file;
        internal List<string> Paths { get; private set; }
        internal StacksPersistence(string file, IEnumerable<string> defaults) : this(file, () => defaults) { }
        internal StacksPersistence(string file, Func<IEnumerable<string>> defaults)
        {
            this.file = file;
            var store = new SettingsStore<List<string>>(file, new List<string>(), read: Read);
            Paths = store.Value;
            if (store.CanSave && !store.PrimaryValid)
                Paths = Distinct(defaults());
        }

        private static string Key(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return path;
            try { if (Path.IsPathFullyQualified(path)) path = Path.GetFullPath(path); }
            catch (ArgumentException) { }
            return path.TrimEnd('\\', '/');
        }
        internal static bool Same(string a, string b) => StringComparer.OrdinalIgnoreCase.Equals(Key(a), Key(b));
        internal static bool IsFileSystemLocation(string path)
            => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);
        // Rebuild registrations from current survivors after either removal outcome;
        // the prior notification dictionary may describe handles closed at QUERYREMOVE.
        internal static List<string> RegistrationPaths(IEnumerable<string> pinned, IEnumerable<string> automatic)
            => Distinct(pinned.Concat(automatic).Where(IsFileSystemLocation));
        private static List<string> Distinct(IEnumerable<string> paths)
            => paths.Where(p => !string.IsNullOrWhiteSpace(p)).GroupBy(Key, StringComparer.OrdinalIgnoreCase).Select(group => group.First()).ToList();
        internal bool Contains(string path) => Paths.Any(p => Same(p, path));
        internal bool Add(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || Contains(path)) return false;
            Paths.Add(path);
            return true;
        }
        internal void Remove(string path) => Paths.RemoveAll(p => Same(p, path));

        // Replace visible slots only; disconnected entries retain their positions.
        internal void Order(IEnumerable<string> visible)
        {
            var ordered = Distinct(visible);
            int index = 0;
            for (int i = 0; i < Paths.Count; i++)
                if (ordered.Any(p => Same(p, Paths[i]))) Paths[i] = ordered[index++];
        }
        internal void Save()
        {
            var document = new XmlDocument();
            var root = document.CreateElement("ArrayOfString");
            document.AppendChild(root);
            foreach (string path in Paths)
            {
                var element = document.CreateElement("string");
                element.InnerText = path;
                root.AppendChild(element);
            }
            SettingsAtomicWrite.Commit(file, document.OuterXml, new List<string>(), null, read: Read);
        }
        internal static List<string> Read(string path)
        {
            var document = new XmlDocument { XmlResolver = null };
            using (var stream = File.OpenRead(path))
            using (var reader = XmlReader.Create(stream,
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                document.Load(reader);
            return ParseDocument(document);
        }

        internal static List<string> Parse(byte[] xml)
        {
            var document = new XmlDocument { XmlResolver = null };
            using var reader = XmlReader.Create(new MemoryStream(xml, false),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document.Load(reader);
            return ParseDocument(document);
        }

        private static List<string> ParseDocument(XmlDocument document)
        {
            var root = document.DocumentElement;
            if (root == null || root.Name != "ArrayOfString" || root.NamespaceURI != "")
                throw new XmlException("Expected ArrayOfString.");
            // These declarations are emitted by the legacy XmlSerializer.
            foreach (XmlAttribute attribute in root.Attributes)
                if (!(attribute.Name == "xmlns:xsi" && attribute.Value == "http://www.w3.org/2001/XMLSchema-instance") &&
                    !(attribute.Name == "xmlns:xsd" && attribute.Value == "http://www.w3.org/2001/XMLSchema"))
                    throw new NotSupportedException("Unknown stacks attribute; preserve original.");
            var paths = new List<string>();
            foreach (XmlNode node in root.ChildNodes)
            {
                if (node is XmlComment || node is XmlWhitespace) continue;
                if (!(node is XmlElement element) || element.Name != "string" || element.NamespaceURI != "" || element.Attributes.Count != 0)
                    throw new NotSupportedException("Unknown stack structure; preserve original.");
                if (element.ChildNodes.Cast<XmlNode>().Any(n => n is XmlElement))
                    throw new XmlException("Nested stack path.");
                if (string.IsNullOrWhiteSpace(element.InnerText)) throw new XmlException("Empty stack path.");
                paths.Add(element.InnerText);
            }
            return Distinct(paths);
        }
    }
}
