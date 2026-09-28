using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>Builds the "HS1 Example Shaders" pack in batch mode: -executeMethod HS1ExamplePackBuild.Build -packOut &lt;folder&gt;.</summary>
public static class HS1ExamplePackBuild
{
    private const string Folder = "Assets/ShaderPackKit/Example";

    public static void Build()
    {
        string outRoot = Arg("-packOut");
        Texture("MatcapDefault.png", TextureWrapMode.Clamp);
        Texture("ToonRampDefault.png", TextureWrapMode.Clamp);
        Sample("Matcap Rim", "Custom/HS1Example/Matcap Rim", "_MatCap", "MatcapDefault.png", "_RIM_ON");
        Sample("Toon Ramp", "Custom/HS1Example/Toon Ramp", "_Ramp", "ToonRampDefault.png", null);
        AssetDatabase.SaveAssets();

        var errors = new List<string>();
        string dir = HS1ShaderPackExporter.Export(Folder, "HS1Example", "HS1 Example Shaders", "HSMaterialEditor", "1.0", outRoot, errors);
        foreach (string e in errors) Debug.LogWarning("HS1ExamplePackBuild: " + e);
        if (dir == null) { Debug.LogError("HS1ExamplePackBuild: FAILED"); EditorApplication.Exit(1); return; }
        Debug.Log("HS1ExamplePackBuild: OK " + dir);
        EditorApplication.Exit(0);
    }

    private static void Texture(string file, TextureWrapMode wrap)
    {
        string path = Folder + "/" + file;
        AssetDatabase.ImportAsset(path);
        var ti = (TextureImporter)AssetImporter.GetAtPath(path);
        ti.wrapMode = wrap;
        ti.mipmapEnabled = false;
        ti.textureFormat = TextureImporterFormat.AutomaticTruecolor;
        ti.SaveAndReimport();
    }

    private static void Sample(string matName, string shaderName, string texProp, string texFile, string keyword)
    {
        string path = Folder + "/" + matName + ".mat";
        Material m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null) { m = new Material(Shader.Find(shaderName)); AssetDatabase.CreateAsset(m, path); }
        m.shader = Shader.Find(shaderName);
        m.SetTexture(texProp, AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + "/" + texFile));
        if (keyword != null) m.EnableKeyword(keyword);
        EditorUtility.SetDirty(m);
    }

    private static string Arg(string name)
    {
        string[] args = System.Environment.GetCommandLineArgs();
        for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
        return "";
    }
}
