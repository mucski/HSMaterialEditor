using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml;
using UnityEditor;
using UnityEngine;

/// <summary>
/// HS1 > Export Shader Pack: builds a Material Editor shader pack (bundle + pack.xml) from a folder of shaders, the
/// textures they use as defaults and optional sample materials (a material using a shader supplies its defaults).
/// Unity 5.3.5f1 only - HS1 cannot load bundles from newer Unity versions.
/// </summary>
public class HS1ShaderPackExporter : EditorWindow
{
    private string _source = "Assets/MyShaderPack";
    private string _id = "MyPack";
    private string _name = "My Shader Pack";
    private string _author = "";
    private string _version = "1.0";
    private string _out = "";

    [MenuItem("HS1/Export Shader Pack")]
    private static void Open() { GetWindow<HS1ShaderPackExporter>(false, "HS1 Shader Pack"); }

    private void OnGUI()
    {
        _source = EditorGUILayout.TextField("Source folder", _source);
        _id = EditorGUILayout.TextField("Pack id", _id);
        _name = EditorGUILayout.TextField("Pack name", _name);
        _author = EditorGUILayout.TextField("Author", _author);
        _version = EditorGUILayout.TextField("Version", _version);
        EditorGUILayout.BeginHorizontal();
        _out = EditorGUILayout.TextField("Output folder", _out);
        if (GUILayout.Button("...", GUILayout.Width(30)))
        {
            string p = EditorUtility.SaveFolderPanel("Output folder", _out, "");
            if (p.Length > 0) _out = p;
        }
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.HelpBox("Shader names must be Custom/" + _id + "/<name>. Properties and keywords must start with '_'. " +
            "Use multi_compile (not shader_feature) for keywords. Player Settings > Other Settings: the Windows graphics " +
            "API list must contain Direct3D11 (and Direct3D9 for players who use it).", MessageType.Info);
        if (GUILayout.Button("Export"))
        {
            var errors = new List<string>();
            string dir = Export(_source, _id, _name, _author, _version, _out, errors);
            if (dir == null) EditorUtility.DisplayDialog("Export failed", string.Join("\n", errors.ToArray()), "OK");
            else EditorUtility.DisplayDialog("Shader pack exported", dir + (errors.Count > 0 ? "\n\nWarnings:\n" + string.Join("\n", errors.ToArray()) : ""), "OK");
        }
    }

    public static string Export(string source, string id, string name, string author, string version, string outRoot, List<string> errors)
    {
        source = source.TrimEnd('/');
        if (!Regex.IsMatch(id, "^[A-Za-z0-9_]+$")) { errors.Add("Pack id must be letters, digits or _."); return null; }
        if (!AssetDatabase.IsValidFolder(source)) { errors.Add("Source folder '" + source + "' does not exist in the project."); return null; }
        if (string.IsNullOrEmpty(outRoot)) { errors.Add("Choose an output folder."); return null; }

        string prefix = "Custom/" + id + "/";
        var builtins = new HashSet<string>(HS1BuiltinShaderNames.All);
        var shaders = new List<Shader>();
        var seen = new HashSet<string>();
        bool fatal = false;
        foreach (string guid in AssetDatabase.FindAssets("t:Shader", new[] { source }))
        {
            Shader s = AssetDatabase.LoadAssetAtPath<Shader>(AssetDatabase.GUIDToAssetPath(guid));
            if (s == null) continue;
            if (!s.name.StartsWith(prefix)) { errors.Add("'" + s.name + "' must be named " + prefix + "<name>."); fatal = true; continue; }
            if (builtins.Contains(s.name)) { errors.Add("'" + s.name + "' is an HS1 shader name."); fatal = true; continue; }
            if (!seen.Add(s.name)) { errors.Add("'" + s.name + "' exists twice."); fatal = true; continue; }
            if (HasCompileErrors(s)) { errors.Add("'" + s.name + "' has compile errors - see the Console."); fatal = true; continue; }
            shaders.Add(s);
        }
        if (fatal) return null;
        if (shaders.Count == 0) { errors.Add("No shaders found under " + source + "."); return null; }

        var samples = new Dictionary<string, Material>();
        foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { source }))
        {
            Material m = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            if (m != null && m.shader != null && !samples.ContainsKey(m.shader.name)) samples.Add(m.shader.name, m);
        }

        var assets = new List<string>();
        string bundleFile = id.ToLowerInvariant() + ".unity3d";
        var settings = new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true };
        var xml = new StringWriter(CultureInfo.InvariantCulture);
        using (XmlWriter w = XmlWriter.Create(xml, settings))
        {
            w.WriteStartElement("ShaderPack");
            w.WriteAttributeString("Id", id);
            w.WriteAttributeString("Name", string.IsNullOrEmpty(name) ? id : name);
            w.WriteAttributeString("Author", author);
            w.WriteAttributeString("Version", version);
            w.WriteAttributeString("Bundle", bundleFile);
            foreach (Shader s in shaders)
            {
                assets.Add(AssetDatabase.GetAssetPath(s));
                Material sample;
                samples.TryGetValue(s.name, out sample);
                if (sample != null) assets.Add(AssetDatabase.GetAssetPath(sample)); // keeps its keyword variants in the bundle
                Material probe = sample != null ? sample : new Material(s);
                w.WriteStartElement("Shader");
                w.WriteAttributeString("Name", s.name);
                w.WriteAttributeString("RenderQueue", "");
                WriteProperties(w, s, probe, source, assets, errors);
                WriteKeywords(w, s, sample, errors);
                w.WriteEndElement();
                if (sample == null) DestroyImmediate(probe);
            }
            w.WriteEndElement();
        }

        string tmp = Path.Combine(Path.GetTempPath(), "HS1ShaderPack_" + id);
        if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
        Directory.CreateDirectory(tmp);
        var build = new AssetBundleBuild();
        build.assetBundleName = bundleFile;
        build.assetNames = assets.ToArray();
        AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(tmp, new[] { build }, BuildAssetBundleOptions.None, BuildTarget.StandaloneWindows);
        string built = Path.Combine(tmp, bundleFile);
        if (manifest == null || !File.Exists(built)) { errors.Add("Bundle build failed - see the Console for shader compile errors."); return null; }

        string packDir = Path.Combine(outRoot, id);
        Directory.CreateDirectory(packDir);
        File.Copy(built, Path.Combine(packDir, bundleFile), true);
        File.WriteAllText(Path.Combine(packDir, "pack.xml"), xml.ToString());
        Debug.Log("HS1 shader pack exported: " + packDir + " (" + shaders.Count + " shader(s), " + new FileInfo(Path.Combine(packDir, bundleFile)).Length + " bytes)");
        return packDir;
    }

    private static void WriteProperties(XmlWriter w, Shader s, Material probe, string source, List<string> assets, List<string> errors)
    {
        int count = ShaderUtil.GetPropertyCount(s);
        for (int i = 0; i < count; i++)
        {
            string prop = ShaderUtil.GetPropertyName(s, i);
            if (!prop.StartsWith("_")) { errors.Add(s.name + ": property " + prop + " does not start with '_' - Material Editor can't reach it, left out."); continue; }
            string meName = prop.Substring(1);
            ShaderUtil.ShaderPropertyType type = ShaderUtil.GetPropertyType(s, i);
            if (type == ShaderUtil.ShaderPropertyType.Color)
                Property(w, meName, "Color", Color4(probe.GetColor(prop)), null);
            else if (type == ShaderUtil.ShaderPropertyType.Float)
                Property(w, meName, "Float", F(probe.GetFloat(prop)), null);
            else if (type == ShaderUtil.ShaderPropertyType.Range)
                Property(w, meName, "Float", F(probe.GetFloat(prop)), F(ShaderUtil.GetRangeLimits(s, i, 1)) + "," + F(ShaderUtil.GetRangeLimits(s, i, 2)));
            else if (type == ShaderUtil.ShaderPropertyType.TexEnv)
            {
                Texture t = probe.GetTexture(prop);
                string path = t != null ? AssetDatabase.GetAssetPath(t) : "";
                string def = null;
                if (path.StartsWith(source + "/"))
                {
                    if (!assets.Contains(path)) assets.Add(path);
                    def = t.name;
                }
                else if (t != null) errors.Add(s.name + ": default texture of " + prop + " is outside the source folder - no default written.");
                Property(w, meName, "Texture", def, null);
            }
            else errors.Add(s.name + ": " + prop + " is a Vector - Material Editor has no vector fields, left out.");
        }
    }

    private static void WriteKeywords(XmlWriter w, Shader s, Material sample, List<string> errors)
    {
        string path = AssetDatabase.GetAssetPath(s);
        if (!File.Exists(path)) return;
        var keywords = new List<string>();
        foreach (string line in File.ReadAllLines(path))
        {
            Match m = Regex.Match(line, @"#pragma\s+(multi_compile|shader_feature)\s+(.+)$");
            if (!m.Success) continue;
            if (m.Groups[1].Value == "shader_feature") errors.Add(s.name + ": shader_feature keywords are stripped from bundles unless a sample material enables them - prefer multi_compile.");
            foreach (string k in m.Groups[2].Value.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (k.Trim('_').Length == 0 || keywords.Contains(k)) continue;
                if (!k.StartsWith("_")) { errors.Add(s.name + ": keyword " + k + " does not start with '_' - Material Editor can't toggle it, left out."); continue; }
                keywords.Add(k);
            }
        }
        foreach (string k in keywords)
        {
            bool on = sample != null && Array.IndexOf(sample.shaderKeywords, k) >= 0;
            Property(w, k.Substring(1), "Keyword", on ? "True" : "False", null);
        }
    }

    // A shader with compile errors still ends up in a successful bundle build (and Shader.isSupported stays true), so
    // check it first. Unity 5.3 keeps the error list behind internal ShaderUtil methods: FetchCachedErrors loads it,
    // GetShaderErrors returns ShaderError entries whose "warning" field is 0 for real errors.
    private static bool HasCompileErrors(Shader s)
    {
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var fetch = typeof(ShaderUtil).GetMethod("FetchCachedErrors", flags);
        if (fetch != null) fetch.Invoke(null, new object[] { s });
        var getErrors = typeof(ShaderUtil).GetMethod("GetShaderErrors", flags);
        if (getErrors != null)
        {
            var list = (Array)getErrors.Invoke(null, new object[] { s });
            foreach (object e in list)
            {
                var warning = e.GetType().GetField("warning");
                if (warning == null || Convert.ToInt32(warning.GetValue(e)) == 0) return true;
            }
            return false;
        }
        var count = typeof(ShaderUtil).GetMethod("GetShaderErrorCount", flags);
        if (count != null) return (int)count.Invoke(null, new object[] { s }) > 0;
        return !s.isSupported;
    }

    private static void Property(XmlWriter w, string name, string type, string def, string range)
    {
        w.WriteStartElement("Property");
        w.WriteAttributeString("Name", name);
        w.WriteAttributeString("Type", type);
        if (def != null) w.WriteAttributeString("DefaultValue", def);
        if (range != null) w.WriteAttributeString("Range", range);
        w.WriteEndElement();
    }

    private static string F(float f) { return f.ToString("0.#####", CultureInfo.InvariantCulture); }
    private static string Color4(Color c) { return F(c.r) + "," + F(c.g) + "," + F(c.b) + "," + F(c.a); }
}
