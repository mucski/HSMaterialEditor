using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Xml;
using BepInEx.Configuration;
using MaterialEditorAPI;
using UnityEngine;
using static MaterialEditorAPI.MaterialAPI;

namespace KK_Plugins.MaterialEditor
{
    // HS1 stand-in for upstream's Core MaterialEditorPlugin (Core.MaterialEditor.cs, KK_Plugins
    // v241 / Material Editor 3.1.24): the constants, hotkeys and shader XML loading the Studio
    // layer relies on, plus the character-side registration from upstream's Main(). No maker UI.
    public partial class MaterialEditorPlugin : MaterialEditorPluginBase
    {
        public const string PluginGUID = "com.deathweasel.bepinex.materialeditor";
        public const string PluginName = "Material Editor";
        public const string PluginVersion = "3.1.24";

        internal static ConfigEntry<KeyboardShortcut> DisableShadowCastingHotkey { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> EnableShadowCastingHotkey { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> ResetShadowCastingHotkey { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> DisableReceiveShadows { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> EnableReceiveShadows { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> ResetReceiveShadows { get; private set; }
        internal static ConfigEntry<KeyboardShortcut> PasteEditsHotkey { get; private set; }

        private const string ShaderXmlResource = "HSMaterialEditor.Resources.hs1_shaders.xml";

        public override void Awake()
        {
            base.Awake();

            // Same defaults as upstream.
            DisableShadowCastingHotkey = Config.Bind("Keyboard Shortcuts", "Disable ShadowCasting", new KeyboardShortcut(KeyCode.M, KeyCode.LeftControl), "Disable ShadowCasting for all selected items and their child items in Studio");
            EnableShadowCastingHotkey = Config.Bind("Keyboard Shortcuts", "Enable ShadowCasting", new KeyboardShortcut(KeyCode.M, KeyCode.LeftAlt), "Enable ShadowCasting for all selected items and their child items in Studio");
            ResetShadowCastingHotkey = Config.Bind("Keyboard Shortcuts", "Reset ShadowCasting", new KeyboardShortcut(KeyCode.M, KeyCode.LeftControl, KeyCode.LeftAlt), "Reset ShadowCasting for all selected items and their child items in Studio");
            DisableReceiveShadows = Config.Bind("Keyboard Shortcuts", "Disable ReceiveShadows", new KeyboardShortcut(KeyCode.N, KeyCode.LeftControl), "Disable ReceiveShadows for all selected items and their child items in Studio");
            EnableReceiveShadows = Config.Bind("Keyboard Shortcuts", "Enable ReceiveShadows", new KeyboardShortcut(KeyCode.N, KeyCode.LeftAlt), "Enable ReceiveShadows for all selected items and their child items in Studio");
            ResetReceiveShadows = Config.Bind("Keyboard Shortcuts", "Reset ReceiveShadows", new KeyboardShortcut(KeyCode.N, KeyCode.LeftControl, KeyCode.LeftAlt), "Reset ReceiveShadows for all selected items and their child items in Studio");
            PasteEditsHotkey = Config.Bind("Keyboard Shortcuts", "Paste Edits", new KeyboardShortcut(KeyCode.N), "Paste any copied edits for all selected items and their child items in Studio");

            // Upstream disables this for PlayHome too; it relies on XUnity's asset hook anyway.
            ShaderOptimization.Value = false;

            LoadHS1ShaderXML();
            HSMaterialEditor.HS1ShaderPacks.LoadAll();
            HSMaterialEditor.HS1ExtraProperties.Load();
        }

        // Port of upstream Core's LoadXML(XmlElement) minus the per-game shader AssetBundles:
        // HS1's properties come from Tools/extract_shader_xml.py, which reads them out of HS1's
        // own compiled shaders, along with the game bundle each shader can be loaded from
        // (Source/SourceKind). Shaders themselves are resolved on first use (ResolveShader).
        private static void LoadHS1ShaderXML()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ShaderXmlResource))
            {
                if (stream == null)
                {
                    Logger.LogError("Shader XML resource missing: " + ShaderXmlResource);
                    return;
                }
                var doc = new XmlDocument();
                doc.Load(stream);
                int shaders = 0;
                foreach (XmlElement shaderElement in doc.DocumentElement.GetElementsByTagName("Shader"))
                {
                    string shaderName = shaderElement.GetAttribute("Name");
                    LoadedShaders[shaderName] = new ShaderData(null, shaderName, shaderElement.GetAttribute("RenderQueue"), shaderElement.GetAttribute("ShaderOptimization"));
                    if (shaderElement.GetAttribute("SourceKind") == "bundle")
                        ShaderBundleSources[shaderName] = shaderElement.GetAttribute("Source").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries);
                    XMLShaderProperties[shaderName] = new Dictionary<string, ShaderPropertyData>();
                    foreach (XmlElement p in shaderElement.GetElementsByTagName("Property"))
                    {
                        string propertyName = p.GetAttribute("Name");
                        ShaderPropertyType type = (ShaderPropertyType)Enum.Parse(typeof(ShaderPropertyType), p.GetAttribute("Type"));
                        string min = null, max = null;
                        string[] range = p.GetAttribute("Range").Split(',');
                        if (range.Length == 2) { min = range[0]; max = range[1]; }
                        var data = new ShaderPropertyData(propertyName, type, p.GetAttribute("DefaultValue"), p.GetAttribute("DefaultValueAssetBundle"), min, max);
                        XMLShaderProperties["default"][propertyName] = data;
                        XMLShaderProperties[shaderName][propertyName] = data;
                    }
                    shaders++;
                }
                HSMaterialEditor.Log.Write("Loaded shader XML: " + shaders + " shaders, " + XMLShaderProperties["default"].Count + " distinct properties.");
            }
        }

        // Shader name -> candidate AssetBundles (paths relative to the game folder, ';'-separated in
        // the XML) that contain it; the first one present on this install is used.
        private static readonly Dictionary<string, string[]> ShaderBundleSources = new Dictionary<string, string[]>();
        private static readonly Dictionary<string, bool> AvailabilityCache = new Dictionary<string, bool>();

        // HS1 only loads a shader as part of the item/map/character bundle that uses it, so a shader
        // from the XML is often not in memory. Upstream avoids this by shipping its own shader
        // bundles; here the shader comes from the game's own bundle that contains it:
        //   1. already in memory (loaded by something in the scene, a Unity built-in, etc.)
        //   2. from that bundle if the game currently has it open (AssetBundleManager)
        //   3. by opening that bundle ourselves, taking the shader, and closing it again
        public static void ResolveShader(string shaderName)
        {
            ShaderData data;
            if (!LoadedShaders.TryGetValue(shaderName, out data))
            {
                if (HSMaterialEditor.ShaderPackRules.ShouldReportMissing(false, FindLoadedShader(shaderName) != null, false))
                    HSMaterialEditor.HS1ShaderPacks.ReportMissing(shaderName);
                return;
            }
            if (data.Shader != null) return;
            Shader shader = FindLoadedShader(shaderName);
            if (shader == null) shader = LoadShaderFromBundle(shaderName);
            if (shader == null) shader = HSMaterialEditor.HS1ShaderPacks.LoadShader(shaderName);
            data.Shader = shader;
            if (shader == null)
            {
                HSMaterialEditor.Log.Write("ResolveShader: couldn't load '" + shaderName + "'.");
                if (HSMaterialEditor.ShaderPackRules.ShouldReportMissing(true, false, HSMaterialEditor.HS1ShaderPacks.IsPackShader(shaderName)))
                    HSMaterialEditor.HS1ShaderPacks.ReportMissing(shaderName);
            }
        }

        // Reset only: the original shader may be one ME has no entry for (a mod that swaps shaders, e.g. skin shader
        // replacements). If it is loaded, register it so SetShader can switch back to it. Loading scenes and cards does
        // not go through here, so unknown shader names there keep being ignored as before.
        public static void PrepareShaderReset(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName)) return;
            bool registered = LoadedShaders.ContainsKey(shaderName);
            Shader inMemory = registered ? null : FindLoadedShader(shaderName);
            if (!HSMaterialEditor.ShaderPackRules.ShouldRegisterForReset(registered, inMemory != null))
            {
                if (!registered) HSMaterialEditor.Log.Write("Reset: original shader '" + shaderName + "' is unknown and not loaded - can't switch back.");
                return;
            }
            LoadedShaders[shaderName] = new ShaderData(inMemory, shaderName);
            HSMaterialEditor.Log.Write("Reset: registered loaded shader '" + shaderName + "' to switch back to it.");
        }

        // One scan of every loaded shader per frame, shared by all lookups in that frame: the
        // shader dropdown checks ~150 names in a row, and a full FindObjectsOfTypeAll per name
        // made that noticeably slow.
        private static readonly Dictionary<string, Shader> ShadersInMemory = new Dictionary<string, Shader>();
        private static int ShadersInMemoryFrame = -1;

        private static Shader FindLoadedShader(string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            if (shader != null) return shader;
            if (ShadersInMemoryFrame != Time.frameCount)
            {
                ShadersInMemoryFrame = Time.frameCount;
                ShadersInMemory.Clear();
                foreach (Shader s in Resources.FindObjectsOfTypeAll<Shader>())
                    if (s != null && !ShadersInMemory.ContainsKey(s.name)) ShadersInMemory[s.name] = s;
            }
            ShadersInMemory.TryGetValue(shaderName, out shader);
            return shader;
        }

        private static Shader LoadShaderFromBundle(string shaderName)
        {
            string[] sources;
            if (!ShaderBundleSources.TryGetValue(shaderName, out sources)) return null;
            foreach (string source in sources)
            {
                Shader shader = LoadShaderFromBundle(shaderName, source);
                if (shader != null) return shader;
            }
            return null;
        }

        private static Shader LoadShaderFromBundle(string shaderName, string source)
        {
            // Unity refuses to open a bundle twice, so use the game's handle if it has one open.
            const string abdata = "abdata/";
            if (source.StartsWith(abdata))
            {
                string error;
                LoadedAssetBundle open = AssetBundleManager.GetLoadedAssetBundle(source.Substring(abdata.Length), out error);
                if (open != null && open.m_AssetBundle != null)
                    return PickShader(open.m_AssetBundle, shaderName);
            }

            string path = Path.Combine(BepInEx.Paths.GameRootPath, source);
            if (!File.Exists(path)) return null;
            AssetBundle bundle = AssetBundle.LoadFromFile(path);
            if (bundle == null)
            {
                HSMaterialEditor.Log.Write("LoadShaderFromBundle: couldn't open '" + source + "' (another plugin may have it open).");
                return null;
            }
            Shader shader = PickShader(bundle, shaderName);
            // false = keep the loaded shader alive, just release the bundle file.
            bundle.Unload(false);
            HSMaterialEditor.Log.Write("LoadShaderFromBundle: '" + shaderName + "' from '" + source + "' -> " + (shader != null));
            return shader;
        }

        // A bundle's shaders are usually only dependencies of its materials, not named assets, so
        // LoadAllAssets<Shader>() often returns nothing. Look through everything the bundle lists:
        // shaders themselves, materials, and the materials of prefab renderers.
        private static Shader PickShader(AssetBundle bundle, string shaderName)
        {
            foreach (UnityEngine.Object asset in bundle.LoadAllAssets())
            {
                Shader s = asset as Shader;
                if (s != null && s.name == shaderName) return s;

                Material m = asset as Material;
                if (m != null && m.shader != null && m.shader.name == shaderName) return m.shader;

                GameObject go = asset as GameObject;
                if (go == null) continue;
                foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
                    foreach (Material rm in r.sharedMaterials)
                        if (rm != null && rm.shader != null && rm.shader.name == shaderName) return rm.shader;
            }
            return null;
        }

        // For the shader dropdown: offer a shader only if it can actually be applied - its bundle
        // exists, or it's in memory right now (built-ins, shaders of the Studio scene itself).
        public static bool IsShaderAvailable(string shaderName)
        {
            bool available;
            if (AvailabilityCache.TryGetValue(shaderName, out available)) return available;
            if (HSMaterialEditor.HS1ShaderPacks.IsPackShader(shaderName)) { AvailabilityCache[shaderName] = true; return true; }
            string[] sources;
            if (ShaderBundleSources.TryGetValue(shaderName, out sources))
                available = Array.Exists(sources, src => File.Exists(Path.Combine(BepInEx.Paths.GameRootPath, src)));
            else
                available = FindLoadedShader(shaderName) != null;
            AvailabilityCache[shaderName] = available;
            return available;
        }

        // ---- Characters (upstream Core.MaterialEditor.cs) ---------------------------------------

        // Upstream's PH lists (PlayHome's character assets descend from HS1's). The HS1 build
        // picks body renderers structurally (Hooks.HS1GetBodyRendererList); these remain for
        // upstream code paths that still consult them.
        public static HashSet<string> BodyParts = new HashSet<string> {
            "cf_O_eyekage1", "cf_O_ha", "cf_O_head", "cf_O_matuge", "cf_O_mayuge", "cf_O_sita", "cf_O_eyehikari_L", "cf_O_eyewhite_L", "cf_O_eyehikari_R", "cf_O_eyewhite_R",
            "cf_O_namida01", "cf_O_namida02", "cf_O_namida03", "cf_O_body_00", "cf_O_mnpk", "cf_O_mnpk_00_00", "cf_O_mnpk_00_01", "cf_O_mnpk_00_02", "cf_O_mnpk_00_03",
            "cf_O_mnpk_00_04", "cf_O_mnpk_00_05", "cf_O_nail", "cf_O_tang", "cf_O_tikubiL_00", "cf_O_tikubiR_00","cm_O_eye_L", "cm_O_eye_R", "cm_O_ha", "cm_O_head", "cm_O_mayuge",
            "cm_O_sita", "cm_O_eyeHi_R", "cm_O_eyeHi_L", "O_hige00", "O_body", "O_mnpk", "cm_O_dan00", "cm_O_dan_f", "cm_O_tang" };
        public static HashSet<string> ClothesParts = new HashSet<string> { "Wears" };

        internal void Start()
        {
            // Upstream's Main(): register the per-character controller and apply its hooks.
            KKAPI.Chara.CharacterApi.RegisterExtraBehaviour<MaterialEditorCharaController>(PluginGUID);
            HSMaterialEditor.HarmonyCompat.PatchMethodAttributes(Harmony.HarmonyInstance.Create(PluginGUID), typeof(Hooks));
        }

        public static MaterialEditorCharaController GetCharaController(CharInfo chaControl)
        {
            return KKAPI.Chara.CharacterApi.GetController<MaterialEditorCharaController>(chaControl);
        }
    }
}
