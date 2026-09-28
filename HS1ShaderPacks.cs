using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using MaterialEditorAPI;
using UnityEngine;
using static MaterialEditorAPI.MaterialAPI;

namespace HSMaterialEditor
{
    /// <summary>
    /// Shader packs from UserData\MaterialEditor\ShaderPacks. Their shaders are registered in ME's own tables at startup
    /// (like the built-in hs1_shaders.xml entries) and loaded from the pack bundle on first use. Scenes keep saving only
    /// the shader name, so a scene opened without the pack behaves like any other missing shader.
    /// </summary>
    internal static class HS1ShaderPacks
    {
        internal const string BundleMarker = "pack:";

        private static readonly Dictionary<string, ShaderPack> _byShader = new Dictionary<string, ShaderPack>();
        private static readonly Dictionary<string, ShaderPack> _byId = new Dictionary<string, ShaderPack>();
        private static readonly Dictionary<string, AssetBundle> _bundles = new Dictionary<string, AssetBundle>();
        private static readonly HashSet<string> _failedBundles = new HashSet<string>();
        private static string _startupProblem;

        internal static string Root { get { return Path.Combine(BepInEx.Paths.GameRootPath, "UserData/MaterialEditor/ShaderPacks"); } }

        internal static void LoadAll()
        {
            var errors = new List<string>();
            List<ShaderPack> packs = ShaderPackReader.ReadAll(Root, errors);
            int registered = 0;
            foreach (ShaderPack pack in packs)
            {
                _byId[pack.Id] = pack;
                foreach (PackShader s in pack.Shaders)
                {
                    if (MaterialEditorPluginBase.LoadedShaders.ContainsKey(s.Name))
                    {
                        errors.Add(pack.Id + ": shader '" + s.Name + "' already exists in HS1 or an earlier pack - skipped.");
                        continue;
                    }
                    MaterialEditorPluginBase.LoadedShaders[s.Name] = new MaterialEditorPluginBase.ShaderData(null, s.Name, s.RenderQueue);
                    var props = new Dictionary<string, MaterialEditorPluginBase.ShaderPropertyData>();
                    foreach (PackProperty p in s.Properties)
                    {
                        var type = (ShaderPropertyType)Enum.Parse(typeof(ShaderPropertyType), p.Type);
                        // upstream parses floats with the current culture; colors stay invariant (SetShader's HS1 block reads them)
                        CultureInfo culture = CultureInfo.CurrentCulture;
                        string min = null, max = null;
                        if (p.Range != null) { string[] r = p.Range.Split(','); min = ShaderPackRules.InvariantToCulture(r[0], culture); max = ShaderPackRules.InvariantToCulture(r[1], culture); }
                        string def = type == ShaderPropertyType.Float ? ShaderPackRules.InvariantToCulture(p.DefaultValue, culture) : p.DefaultValue;
                        string bundle = type == ShaderPropertyType.Texture && p.DefaultValue != null ? BundleMarker + pack.Id : null;
                        props[p.Name] = new MaterialEditorPluginBase.ShaderPropertyData(p.Name, type, def, bundle, min, max);
                    }
                    MaterialEditorPluginBase.XMLShaderProperties[s.Name] = props;
                    _byShader[s.Name] = pack;
                    registered++;
                }
            }
            foreach (string e in errors) Log.Write("Shader packs: " + e);
            Log.Write("Shader packs: " + packs.Count + " pack(s), " + registered + " shader(s) from " + Root);
            if (errors.Count > 0) _startupProblem = errors.Count + " problem(s) with shader packs - see Plugins\\Logs\\HSPlugins.debug.log.";
        }

        internal static bool IsPackShader(string shaderName) { return _byShader.ContainsKey(shaderName); }

        /// <summary>A pack color default ("r,g,b[,a]", invariant); false if malformed.</summary>
        internal static bool TryPackColor(string text, out Color color)
        {
            float[] f = ShaderPackRules.ParseInvariantFloats(text);
            color = Color.white;
            if (f == null || f.Length < 3) return false;
            color = new Color(f[0], f[1], f[2], f.Length > 3 ? f[3] : 1f);
            return true;
        }

        /// <summary>
        /// Called before a pack shader replaces the material's shader: the pack defaults this material must NOT receive
        /// because it already has that property - its own tint, its own texture - so an item keeps its look and only
        /// what the old shader lacked (a matcap, a ramp) gets the pack's default. Keywords always apply. Null = no limit.
        /// </summary>
        internal static HashSet<string> PropertiesToKeep(Material material, string shaderName, IEnumerable<MaterialEditorPluginBase.ShaderPropertyData> properties)
        {
            if (material == null || !IsPackShader(shaderName)) return null;
            var keep = new HashSet<string>();
            foreach (MaterialEditorPluginBase.ShaderPropertyData p in properties)
            {
                if (p.Type == ShaderPropertyType.Keyword) continue;
                string unityName = "_" + p.Name;
                if (!material.HasProperty(unityName)) continue;
                if (p.Type == ShaderPropertyType.Texture && material.GetTexture(unityName) == null) continue;
                keep.Add(p.Name);
            }
            return keep;
        }

        internal static Shader LoadShader(string shaderName)
        {
            ShaderPack pack;
            if (!_byShader.TryGetValue(shaderName, out pack)) return null;
            AssetBundle bundle = Open(pack);
            if (bundle == null) return null;
            foreach (Shader s in bundle.LoadAllAssets<Shader>())
                if (s != null && s.name == shaderName) return s;
            Log.Write("Shader packs: '" + shaderName + "' is listed in " + pack.Id + "'s pack.xml but not in its bundle.");
            return null;
        }

        internal static Texture2D LoadDefaultTexture(string marker, string textureName)
        {
            if (marker == null || !marker.StartsWith(BundleMarker) || textureName == null) return null;
            ShaderPack pack;
            if (!_byId.TryGetValue(marker.Substring(BundleMarker.Length), out pack)) return null;
            AssetBundle bundle = Open(pack);
            if (bundle == null) return null;
            foreach (Texture2D t in bundle.LoadAllAssets<Texture2D>())
                if (t != null && t.name == textureName) return t;
            Log.Write("Shader packs: default texture '" + textureName + "' not found in " + pack.Id + ".");
            return null;
        }

        // Unity refuses to open one bundle file twice: each pack is opened once and kept for the session
        // (shaders in use must not disappear). A bundle that fails is not retried.
        private static AssetBundle Open(ShaderPack pack)
        {
            AssetBundle bundle;
            if (_bundles.TryGetValue(pack.Id, out bundle)) return bundle;
            if (_failedBundles.Contains(pack.Id)) return null;
            string path = Path.Combine(pack.Directory, pack.BundleFile);
            bundle = AssetBundle.LoadFromFile(path);
            if (bundle == null)
            {
                _failedBundles.Add(pack.Id);
                Log.Write("Shader packs: couldn't open " + path + " (built with a Unity version other than 5.3, or not a Windows bundle).");
                return null;
            }
            _bundles[pack.Id] = bundle;
            Log.Write("Shader packs: opened " + pack.Id + " (" + pack.BundleFile + ").");
            return bundle;
        }

        private static readonly List<string> _missing = new List<string>();
        private static float _flushAt = -1f;

        // A scene can hit the same missing shader on dozens of materials: collect names and show one toast once
        // loading has gone quiet for a moment.
        internal static void ReportMissing(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName)) return;
            if (!_missing.Contains(shaderName)) _missing.Add(shaderName);
            _flushAt = Time.realtimeSinceStartup + 1.5f;
        }

        internal static void Tick()
        {
            if (_startupProblem != null && Time.frameCount > 60)
            {
                KitUIBridge.Toast("Shader packs", _startupProblem);
                _startupProblem = null;
            }
            if (_flushAt < 0f || Time.realtimeSinceStartup < _flushAt) return;
            _flushAt = -1f;
            string names = string.Join(", ", _missing.GetRange(0, Math.Min(5, _missing.Count)).ToArray()) + (_missing.Count > 5 ? ", ..." : "");
            Log.Write("Shader packs: shader(s) not found (from a shader pack or mod that isn't installed): " + string.Join(", ", _missing.ToArray()));
            KitUIBridge.Toast("Shader not found", _missing.Count + " shader(s) not found - a shader pack or mod is missing: " + names);
            _missing.Clear();
        }
    }
}
