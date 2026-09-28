using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;

namespace HSMaterialEditor
{
    internal sealed class PackProperty
    {
        public string Name, Type, DefaultValue, Range;
    }

    internal sealed class PackShader
    {
        public string Name, RenderQueue;
        public readonly List<PackProperty> Properties = new List<PackProperty>();
    }

    internal sealed class ShaderPack
    {
        public string Id, Name, Author, Version, BundleFile, Directory;
        public readonly List<PackShader> Shaders = new List<PackShader>();
    }

    /// <summary>
    /// Reads shader pack folders (UserData\MaterialEditor\ShaderPacks\&lt;PackId&gt;\pack.xml + bundle). No Unity types, so it
    /// is unit-tested outside the game. Anything unusable is reported in <c>errors</c> and skipped; a bad pack never stops
    /// the others from loading.
    /// </summary>
    internal static class ShaderPackReader
    {
        public const string FileName = "pack.xml";
        private static readonly Regex IdPattern = new Regex("^[A-Za-z0-9_]+$");
        private static readonly string[] Types = { "Texture", "Color", "Float", "Keyword" };

        public static List<ShaderPack> ReadAll(string root, List<string> errors)
        {
            var packs = new List<ShaderPack>();
            if (!System.IO.Directory.Exists(root)) return packs;
            var taken = new Dictionary<string, string>(); // shader name -> pack id
            string[] dirs = System.IO.Directory.GetDirectories(root);
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                string file = Path.Combine(dir, FileName);
                if (!File.Exists(file)) { errors.Add(dir + ": no " + FileName + " - not a shader pack."); continue; }
                ShaderPack pack;
                try { pack = Read(File.ReadAllText(file), dir, errors); }
                catch (Exception e) { errors.Add(file + ": " + e.Message); continue; }
                if (pack == null) continue;
                if (!File.Exists(Path.Combine(dir, pack.BundleFile))) { errors.Add(pack.Id + ": bundle file '" + pack.BundleFile + "' is missing."); continue; }
                pack.Shaders.RemoveAll(s =>
                {
                    string other;
                    if (!taken.TryGetValue(s.Name, out other)) return false;
                    errors.Add(pack.Id + ": shader '" + s.Name + "' is already provided by pack " + other + " - skipped.");
                    return true;
                });
                if (pack.Shaders.Count == 0) continue;
                foreach (PackShader s in pack.Shaders) taken[s.Name] = pack.Id;
                packs.Add(pack);
            }
            return packs;
        }

        public static ShaderPack Read(string xml, string directory, List<string> errors)
        {
            var doc = new XmlDocument();
            try { doc.LoadXml(xml); }
            catch (XmlException e) { errors.Add(directory + ": " + FileName + " is not valid XML (" + e.Message + ")."); return null; }
            XmlElement root = doc.DocumentElement;
            if (root.Name != "ShaderPack") { errors.Add(directory + ": root element must be <ShaderPack>."); return null; }

            var pack = new ShaderPack
            {
                Id = root.GetAttribute("Id"),
                Name = root.GetAttribute("Name"),
                Author = root.GetAttribute("Author"),
                Version = root.GetAttribute("Version"),
                BundleFile = root.GetAttribute("Bundle"),
                Directory = directory,
            };
            if (!IdPattern.IsMatch(pack.Id)) { errors.Add(directory + ": Id '" + pack.Id + "' must be letters, digits or _."); return null; }
            if (pack.BundleFile.Length == 0 || pack.BundleFile.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { errors.Add(pack.Id + ": missing or invalid Bundle attribute."); return null; }
            if (pack.Name.Length == 0) pack.Name = pack.Id;

            string prefix = "Custom/" + pack.Id + "/";
            var names = new HashSet<string>();
            foreach (XmlElement se in root.GetElementsByTagName("Shader"))
            {
                string name = se.GetAttribute("Name");
                if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length == prefix.Length) { errors.Add(pack.Id + ": shader '" + name + "' must be named " + prefix + "<name> - skipped."); continue; }
                if (!names.Add(name)) { errors.Add(pack.Id + ": shader '" + name + "' listed twice - second skipped."); continue; }
                var shader = new PackShader { Name = name, RenderQueue = se.GetAttribute("RenderQueue") };
                foreach (XmlElement pe in se.GetElementsByTagName("Property"))
                {
                    PackProperty p = ReadProperty(pe, pack.Id + " / " + name, errors);
                    if (p != null) shader.Properties.Add(p);
                }
                pack.Shaders.Add(shader);
            }
            if (pack.Shaders.Count == 0) { errors.Add(pack.Id + ": no usable shaders - pack skipped."); return null; }
            return pack;
        }

        private static PackProperty ReadProperty(XmlElement pe, string where, List<string> errors)
        {
            var p = new PackProperty
            {
                Name = pe.GetAttribute("Name"),
                Type = pe.GetAttribute("Type"),
                DefaultValue = NullIfEmpty(pe.GetAttribute("DefaultValue")),
                Range = NullIfEmpty(pe.GetAttribute("Range")),
            };
            if (p.Name.Length == 0 || p.Name.StartsWith("_")) { errors.Add(where + ": property '" + p.Name + "' - names are written without the leading underscore - skipped."); return null; }
            if (Array.IndexOf(Types, p.Type) < 0) { errors.Add(where + ": property '" + p.Name + "' has unsupported type '" + p.Type + "' - skipped."); return null; }

            if (p.DefaultValue != null)
            {
                bool ok = true;
                if (p.Type == "Float") ok = Floats(p.DefaultValue, 1);
                else if (p.Type == "Color") ok = Floats(p.DefaultValue, 3) || Floats(p.DefaultValue, 4);
                else if (p.Type == "Keyword") ok = p.DefaultValue == "True" || p.DefaultValue == "False";
                if (!ok) { errors.Add(where + ": property '" + p.Name + "' has a bad default '" + p.DefaultValue + "' - default ignored."); p.DefaultValue = null; }
            }
            if (p.Range != null && (p.Type != "Float" || !Floats(p.Range, 2)))
            {
                errors.Add(where + ": property '" + p.Name + "' has a bad range '" + p.Range + "' - range ignored.");
                p.Range = null;
            }
            return p;
        }

        private static bool Floats(string text, int count)
        {
            string[] parts = text.Split(',');
            if (parts.Length != count) return false;
            foreach (string part in parts)
            {
                float f;
                if (!float.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return false;
            }
            return true;
        }

        private static string NullIfEmpty(string s) { return string.IsNullOrEmpty(s) ? null : s; }
    }

    /// <summary>Unity-free decisions used by HS1ShaderPacks, kept here so they are unit-tested.</summary>
    internal static class ShaderPackRules
    {
        /// <summary>
        /// pack.xml numbers are invariant ("0.72"); upstream ME parses defaults and slider ranges with the current culture,
        /// so they are handed over in that culture's format.
        /// </summary>
        public static string InvariantToCulture(string invariant, CultureInfo culture)
        {
            float f;
            if (invariant == null || !float.TryParse(invariant, NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return invariant;
            return f.ToString("R", culture);
        }

        /// <summary>"r,g,b[,a]" in invariant format; null if malformed.</summary>
        public static float[] ParseInvariantFloats(string text)
        {
            if (text == null) return null;
            string[] parts = text.Split(',');
            var values = new float[parts.Length];
            for (int i = 0; i < parts.Length; i++)
                if (!float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out values[i])) return null;
            return values;
        }

        /// <summary>
        /// "Shader not found" is shown only when the shader is truly unavailable: nothing registered under that name and
        /// nothing in memory (a pack or mod that isn't installed), or a pack shader whose bundle failed. A built-in that
        /// fails to load, or a mod shader that is in memory but not registered, is only logged.
        /// </summary>
        public static bool ShouldReportMissing(bool registered, bool inMemory, bool isPackShader)
        {
            if (!registered) return !inMemory;
            return isPackShader;
        }

        /// <summary>
        /// Reset returns a material to its original shader by name. When that original is not in ME's shader table (a
        /// mod that swaps shaders) but is loaded, it is registered so the reset can apply. Only the reset path does this:
        /// scene and card loading keep ignoring unknown shader names, so old scenes look exactly as before.
        /// </summary>
        public static bool ShouldRegisterForReset(bool registered, bool inMemory)
        {
            return !registered && inMemory;
        }
    }
}
