using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Xml;
using KK_Plugins.MaterialEditor;
using MaterialEditorAPI;
using UnityEngine;
using ShaderPropertyData = MaterialEditorAPI.MaterialEditorPluginBase.ShaderPropertyData;
using ShaderPropertyType = MaterialEditorAPI.MaterialAPI.ShaderPropertyType;

namespace HSMaterialEditor
{
    /// <summary>
    /// Shader properties a shader's own entry in hs1_shaders.xml doesn't list. Every material is checked against a
    /// catalogue of known property names (RendererEditor's list, every name in hs1_shaders.xml and the user's
    /// UserData\MaterialEditor\extra_properties.xml); the ones its shader really has are shown after the listed
    /// rows. Edits are saved like any other property edit.
    /// </summary>
    internal static class HS1ExtraProperties
    {
        private const string KnownResource = "HSMaterialEditor.Resources.known_properties.xml";
        internal const string UserFileName = "extra_properties.xml";

        // Name (no leading underscore) -> property, for any shader. Keywords can't be detected, so they are only
        // accepted per shader.
        private static readonly Dictionary<string, ShaderPropertyData> Global = new Dictionary<string, ShaderPropertyData>();
        // The user's own global names: also checked on shaders that have their own list (Global is not, see RowsFor).
        private static readonly Dictionary<string, ShaderPropertyData> UserGlobal = new Dictionary<string, ShaderPropertyData>();
        private static readonly Dictionary<string, Dictionary<string, ShaderPropertyData>> PerShader = new Dictionary<string, Dictionary<string, ShaderPropertyData>>();

        internal static string UserFile { get { return Path.Combine(Path.Combine(BepInEx.Paths.GameRootPath, "UserData/MaterialEditor"), UserFileName); } }

        /// <summary>Called once at startup, after hs1_shaders.xml and the shader packs are loaded.</summary>
        public static void Load()
        {
            try
            {
                using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(KnownResource))
                {
                    if (stream != null)
                    {
                        var doc = new XmlDocument();
                        doc.Load(stream);
                        ReadProperties(doc.DocumentElement, Global, false, "known properties");
                        ReadShaders(doc.DocumentElement, "known properties");
                    }
                }
            }
            catch (Exception e) { Log.Write("Extra properties: built-in list failed: " + e.Message); }

            Dictionary<string, ShaderPropertyData> listed;
            if (MaterialEditorPluginBase.XMLShaderProperties.TryGetValue("default", out listed))
                foreach (KeyValuePair<string, ShaderPropertyData> kv in listed)
                    if (kv.Value.Type != ShaderPropertyType.Keyword && !Global.ContainsKey(kv.Key)) Global[kv.Key] = kv.Value;

            LoadUserFile();
            Log.Write("Extra properties: " + Global.Count + " known names (" + UserGlobal.Count + " from " + UserFileName + "), " + PerShader.Count + " shader entries.");
        }

        private static void LoadUserFile()
        {
            string path = UserFile;
            try
            {
                if (!File.Exists(path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllText(path, Template);
                    return;
                }
                var doc = new XmlDocument();
                doc.Load(path);
                ReadProperties(doc.DocumentElement, UserGlobal, false, UserFileName);
                foreach (KeyValuePair<string, ShaderPropertyData> kv in UserGlobal) Global[kv.Key] = kv.Value;
                ReadShaders(doc.DocumentElement, UserFileName);
            }
            catch (Exception e)
            {
                Warn("could not read the file (" + e.Message + ") - it is ignored");
            }
        }

        // Reads the <Shader Name=".."> children: properties checked only on materials using that shader.
        private static void ReadShaders(XmlElement root, string where)
        {
            foreach (XmlNode n in root.ChildNodes)
            {
                XmlElement shader = n as XmlElement;
                if (shader == null || shader.Name != "Shader") continue;
                string shaderName = shader.GetAttribute("Name").Trim();
                if (shaderName.Length == 0) { Warn(where + ": a <Shader> without a Name is skipped"); continue; }
                Dictionary<string, ShaderPropertyData> props;
                if (!PerShader.TryGetValue(shaderName, out props)) PerShader[shaderName] = props = new Dictionary<string, ShaderPropertyData>();
                ReadProperties(shader, props, true, where + " (" + shaderName + ")");
            }
        }

        // Reads the <Property> children of one element. A bad entry is reported and skipped.
        private static void ReadProperties(XmlElement parent, Dictionary<string, ShaderPropertyData> into, bool keywords, string where)
        {
            foreach (XmlNode n in parent.ChildNodes)
            {
                XmlElement p = n as XmlElement;
                if (p == null || p.Name != "Property") continue;
                string name = p.GetAttribute("Name").Trim();
                if (name.StartsWith("_")) name = name.Substring(1);
                if (name.Length == 0) { Warn(where + ": a <Property> without a Name is skipped"); continue; }
                ShaderPropertyType type;
                switch (p.GetAttribute("Type").Trim().ToLowerInvariant())
                {
                    case "float": case "range": type = ShaderPropertyType.Float; break;
                    case "color": case "colour": type = ShaderPropertyType.Color; break;
                    case "texture": type = ShaderPropertyType.Texture; break;
                    case "keyword":
                        if (!keywords) { Warn(where + ": keyword '" + name + "' needs a <Shader> entry (keywords can't be detected) - skipped"); continue; }
                        type = ShaderPropertyType.Keyword; break;
                    default: Warn(where + ": '" + name + "' has an unknown Type '" + p.GetAttribute("Type") + "' - skipped"); continue;
                }
                var data = new ShaderPropertyData(name, type);
                string[] range = p.GetAttribute("Range").Split(',');
                float min, max;
                if (range.Length == 2 && float.TryParse(range[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out min)
                    && float.TryParse(range[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out max))
                {
                    data.MinValue = Math.Min(min, max);
                    data.MaxValue = Math.Max(min, max);
                }
                into[name] = data;
            }
        }

        private static void Warn(string message)
        {
            Log.Write("Extra properties: " + message);
            MaterialEditorPluginBase.Logger.LogWarning("Material Editor: " + UserFileName + ": " + message);
        }

        /// <summary>
        /// The property rows for a material: its shader's listed properties in their usual order, then the extra ones
        /// its shader has (per-shader entries first, then known names), ordered the same way. A shader with its own
        /// list (hs1_shaders.xml, shader packs) lists every property except vectors, which Unity 5.3 can't tell apart
        /// from floats, so only per-shader entries and the user's own names are checked there.
        /// </summary>
        public static List<KeyValuePair<string, ShaderPropertyData>> RowsFor(Material mat, string shaderName, Dictionary<string, ShaderPropertyData> listed)
        {
            bool hasOwnList = shaderName != null && MaterialEditorPluginBase.XMLShaderProperties.ContainsKey(shaderName);
            Dictionary<string, ShaderPropertyData> known = hasOwnList ? UserGlobal : Global;
            var rows = new List<KeyValuePair<string, ShaderPropertyData>>(listed);
            rows.Sort(CompareRows);
            int listedCount = rows.Count;
            var extra = new Dictionary<string, ShaderPropertyData>();
            Dictionary<string, ShaderPropertyData> own;
            if (shaderName != null && PerShader.TryGetValue(shaderName, out own))
                foreach (KeyValuePair<string, ShaderPropertyData> kv in own)
                    if (!listed.ContainsKey(kv.Key) && (kv.Value.Type == ShaderPropertyType.Keyword || mat.HasProperty("_" + kv.Key)))
                        extra[kv.Key] = kv.Value;
            foreach (KeyValuePair<string, ShaderPropertyData> kv in known)
                if (!listed.ContainsKey(kv.Key) && !extra.ContainsKey(kv.Key) && mat.HasProperty("_" + kv.Key))
                    extra[kv.Key] = kv.Value;
            if (extra.Count == 0) return rows;
            rows.AddRange(extra);
            rows.Sort(listedCount, rows.Count - listedCount, Comparer);
            return rows;
        }

        private static readonly RowComparer Comparer = new RowComparer();
        private static int CompareRows(KeyValuePair<string, ShaderPropertyData> a, KeyValuePair<string, ShaderPropertyData> b) { return Comparer.Compare(a, b); }

        // Same order as the original list: by type, then by name (ordinal, like OrderBy's default string order on Mono).
        private sealed class RowComparer : IComparer<KeyValuePair<string, ShaderPropertyData>>
        {
            public int Compare(KeyValuePair<string, ShaderPropertyData> a, KeyValuePair<string, ShaderPropertyData> b)
            {
                int t = ((int)a.Value.Type).CompareTo((int)b.Value.Type);
                return t != 0 ? t : string.Compare(a.Key, b.Key, StringComparison.CurrentCulture);
            }
        }

        private const string Template =
@"<?xml version=""1.0"" encoding=""utf-8""?>
<!--
  Extra shader properties for Material Editor.

  Material Editor shows the properties listed for each shader, plus any property from its list of known
  names that the material's shader really has. Add more names here and restart the game.

  A <Property> directly inside <Properties> is checked on every material; it shows up wherever the shader
  has it. A <Property> inside a <Shader Name=""..""> entry is only checked on materials using that shader.
    Name   the property name, with or without the leading underscore (_Anisotropy or Anisotropy)
    Type   Float, Color, Texture, or Keyword (Keyword only inside a <Shader> entry)
    Range  optional slider range for Float, e.g. 0,1 or 0,180 (use a dot for decimals)

  Examples (remove the comment marks to use them):
  <Property Name=""_MyGlossStrength"" Type=""Float"" Range=""0,2"" />
  <Shader Name=""HSStandard"">
    <Property Name=""_AnisoAngle"" Type=""Float"" Range=""0,180"" />
    <Property Name=""_MY_KEYWORD"" Type=""Keyword"" />
  </Shader>
-->
<Properties>
</Properties>
";
    }
}
