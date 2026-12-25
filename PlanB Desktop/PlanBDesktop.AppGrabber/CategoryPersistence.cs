using System;
using System.Xml;
using System.Linq;

namespace PlanBDesktop.AppGrabber
{
    public partial class CategoryList
    {
        public static void ValidateProfile(byte[] bytes) => ReadProfile(bytes, out _);

        public static bool IsMigrationCandidate(byte[] bytes)
        {
            try
            {
                var list = ReadProfile(bytes, out var document);
                var sourceCategories = document.DocumentElement.SelectNodes("Category").Cast<XmlElement>().ToArray();
                if (!sourceCategories.Any(c => c.GetAttribute("Type") == "2") ||
                    !sourceCategories.Any(c => c.GetAttribute("Type") == "3")) return false;
                var categories = list.Where(c => c.Type != AppCategoryType.All).ToArray();
                var apps = categories.SelectMany(c => c).ToArray();
                return (apps.Length > 0 || categories.Any(c => c.Type == AppCategoryType.Standard)) &&
                    apps.All(app => app.IsStoreApp ? PlanBDesktop.Common.AppNameText.TryKey(app.Target, false, out _) :
                        System.IO.Path.IsPathFullyQualified(app.Path) && ApplicationTargetSyntax.IsApplication(app));
            }
            catch (Exception ex) when (ex is XmlException || ex is NotSupportedException || ex is ArgumentException) { return false; }
        }

        private static CategoryList ReadProfile(byte[] bytes, out XmlDocument document)
        {
            using var stream = new System.IO.MemoryStream(bytes, false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            document = new XmlDocument { XmlResolver = null };
            document.Load(reader);
            return ParseXml(document.OuterXml);
        }

        public void Serialize(string ConfigFile) {
            string xml = ToXml();
            ParseXml(xml);
            PlanBDesktop.Common.SettingsAtomicWrite.Commit(ConfigFile, xml, new CategoryList(true), null, read: ReadXml);
        }

        internal string ToXml() {
            XmlDocument doc = new XmlDocument();
            XmlElement root = doc.CreateElement("CategoryList");
            doc.AppendChild(root);
            foreach (Category cat in this) {
                if (cat.Type != AppCategoryType.All)
                {
                    XmlElement catElement = doc.CreateElement("Category");
                    XmlAttribute catNameAttribute = doc.CreateAttribute("Name");
                    catNameAttribute.Value = cat.Name;
                    catElement.Attributes.Append(catNameAttribute);

                    XmlAttribute catShowInMenuAttribute = doc.CreateAttribute("ShowInMenu");
                    catShowInMenuAttribute.Value = cat.ShowInMenu.ToString();
                    catElement.Attributes.Append(catShowInMenuAttribute);

                    XmlAttribute catTypeAttribute = doc.CreateAttribute("Type");
                    catTypeAttribute.Value = ((int)cat.Type).ToString();
                    catElement.Attributes.Append(catTypeAttribute);

                    root.AppendChild(catElement);
                    foreach (ApplicationInfo app in cat)
                    {
                        XmlElement appElement = doc.CreateElement("Application");
                        catElement.AppendChild(appElement);

                        XmlAttribute appAskAlwaysAdminAttribute = doc.CreateAttribute("AskAlwaysAdmin");
                        appAskAlwaysAdminAttribute.Value = app.AskAlwaysAdmin.ToString();
                        appElement.Attributes.Append(appAskAlwaysAdminAttribute);

                        XmlAttribute appAlwaysAdminAttribute = doc.CreateAttribute("AlwaysAdmin");
                        appAlwaysAdminAttribute.Value = app.AlwaysAdmin.ToString();
                        appElement.Attributes.Append(appAlwaysAdminAttribute);

                        XmlAttribute appAllowRunAsAdminAttribute = doc.CreateAttribute("AllowRunAsAdmin");
                        appAllowRunAsAdminAttribute.Value = app.AllowRunAsAdmin.ToString();
                        appElement.Attributes.Append(appAllowRunAsAdminAttribute);

                        XmlElement appNameElement = doc.CreateElement("Name");
                        appNameElement.InnerText = app.Name;
                        appElement.AppendChild(appNameElement);

                        XmlElement pathElement = doc.CreateElement("Path");
                        pathElement.InnerText = app.Path;
                        appElement.AppendChild(pathElement);

                        XmlElement targetElement = doc.CreateElement("Target");
                        targetElement.InnerText = app.Target;
                        appElement.AppendChild(targetElement);
                    }
                }
            }
            return doc.OuterXml;
        }

        public static CategoryList Deserialize(string ConfigFile)
            => Deserialize(ConfigFile, AppGrabberService.ReadStoreEntryPoint);

        internal static CategoryList Deserialize(string ConfigFile, Func<string, string> readStoreEntryPoint)
        {
            var selected = new PlanBDesktop.Common.SettingsStore<CategoryList>(ConfigFile, new CategoryList(true), read: ReadXml).Value;
            LegacyCatalogMetadata.Apply(selected, readStoreEntryPoint);
            return selected;
        }

        internal static CategoryList ReadXml(string path)
        {
            var document = new XmlDocument { XmlResolver = null };
            using (var stream = System.IO.File.OpenRead(path))
            using (var reader = XmlReader.Create(stream,
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                document.Load(reader);
            return ParseXml(document.OuterXml);
        }

        // Parse the complete document before publishing any categories. Disk availability
        // is not part of validity: disconnected shortcuts and pins must survive saves.
        internal static CategoryList ParseXml(string xml)
        {
            var doc = new XmlDocument { XmlResolver = null };
            using (var reader = XmlReader.Create(new System.IO.StringReader(xml),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
                doc.Load(reader);
            var root = doc.DocumentElement;
            if (root == null || root.Name != "CategoryList")
                throw new XmlException("Expected CategoryList.");
            CheckAttributes(root);
            var list = new CategoryList();
            var special = new System.Collections.Generic.HashSet<AppCategoryType>();
            foreach (XmlNode node in root.ChildNodes)
            {
                if (node is XmlComment || node is XmlWhitespace) continue;
                if (!(node is XmlElement element) || element.Name != "Category")
                    throw new System.NotSupportedException("Unknown category structure; preserve original.");
                CheckAttributes(element, "Name", "Type", "ShowInMenu");
                string name = Required(element, "Name");
                var type = name == "Uncategorized" ? AppCategoryType.Uncategorized :
                    name == "Quick Launch" ? AppCategoryType.QuickLaunch : AppCategoryType.Standard;
                if (element.HasAttribute("Type"))
                {
                    if (!int.TryParse(element.GetAttribute("Type"), out int number) ||
                        !Enum.IsDefined(typeof(AppCategoryType), number))
                        throw new System.NotSupportedException("Unknown category type; preserve original.");
                    type = (AppCategoryType)number;
                }
                if (type == AppCategoryType.All || (type != AppCategoryType.Standard && !special.Add(type)))
                    throw new XmlException("Duplicate or persisted All category.");
                var category = new Category(name, ReadBool(element, "ShowInMenu", type == AppCategoryType.Standard), type);
                list.Add(category);
                foreach (XmlNode appNode in element.ChildNodes)
                {
                    if (appNode is XmlComment || appNode is XmlWhitespace) continue;
                    if (!(appNode is XmlElement appElement) || appElement.Name != "Application")
                        throw new System.NotSupportedException("Unknown application structure; preserve original.");
                    CheckAttributes(appElement, "AskAlwaysAdmin", "AlwaysAdmin", "AllowRunAsAdmin");
                    var fields = new System.Collections.Generic.Dictionary<string, string>();
                    foreach (XmlNode fieldNode in appElement.ChildNodes)
                    {
                        if (fieldNode is XmlComment || fieldNode is XmlWhitespace) continue;
                        if (!(fieldNode is XmlElement field) ||
                            (field.Name != "Name" && field.Name != "Path" && field.Name != "Target"))
                            throw new System.NotSupportedException("Unknown application field; preserve original.");
                        CheckAttributes(field);
                        if (!fields.TryAdd(field.Name, field.InnerText)) throw new XmlException("Duplicate application field.");
                        foreach (XmlNode child in field.ChildNodes)
                            if (child is XmlElement) throw new XmlException("Nested application field.");
                    }
                    if (!fields.ContainsKey("Name") || !fields.ContainsKey("Path") || string.IsNullOrWhiteSpace(fields["Path"]))
                        throw new XmlException("Application Name and Path are required.");
                    var app = new ApplicationInfo {
                        Name = fields["Name"], Path = fields["Path"],
                        Target = fields.TryGetValue("Target", out string target) ? target : null,
                        AskAlwaysAdmin = ReadBool(appElement, "AskAlwaysAdmin", false),
                        AlwaysAdmin = ReadBool(appElement, "AlwaysAdmin", false)
                    };
                    if (app.IsStoreApp && string.IsNullOrWhiteSpace(app.Target))
                        throw new XmlException("Store application target is required.");
                    if (appElement.HasAttribute("AllowRunAsAdmin"))
                        app.AllowRunAsAdmin = ReadBool(appElement, "AllowRunAsAdmin", false);
                    else if (app.IsStoreApp)
                    {
                        app.AllowRunAsAdmin = false;
                        list.LegacyAdminCandidates.Add(app);
                    }
                    else app.AllowRunAsAdmin = true;
                    category.Add(app);
                }
            }
            list.GetSpecialCategory(AppCategoryType.Uncategorized);
            list.GetSpecialCategory(AppCategoryType.QuickLaunch);
            return list;
        }

        private static string Required(XmlElement element, string name)
        {
            if (!element.HasAttribute(name))
                throw new XmlException("Missing " + name);
            return element.GetAttribute(name);
        }

        private static bool ReadBool(XmlElement element, string name, bool fallback)
        {
            if (!element.HasAttribute(name)) return fallback;
            if (!bool.TryParse(element.GetAttribute(name), out bool value)) throw new XmlException("Invalid " + name);
            return value;
        }

        private static void CheckAttributes(XmlElement element, params string[] allowed)
        {
            foreach (XmlAttribute attribute in element.Attributes)
                if (Array.IndexOf(allowed, attribute.Name) < 0)
                    throw new System.NotSupportedException("Unknown XML attribute; preserve original.");
        }

    }
}
