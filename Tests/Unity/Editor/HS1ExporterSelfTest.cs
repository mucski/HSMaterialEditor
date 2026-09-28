using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Test-only (not shipped): the exporter must refuse a pack whose shader has compile errors.
public static class HS1ExporterSelfTest
{
    public static void RefusesBrokenShader()
    {
        string outRoot = Path.Combine(Path.GetTempPath(), "HS1ExporterSelfTest");
        var errors = new List<string>();
        string dir = HS1ShaderPackExporter.Export("Assets/ShaderPackKitTest/Broken", "BrokenTest", "Broken", "", "1", outRoot, errors);
        foreach (string e in errors) Debug.Log("SELFTEST error: " + e);
        if (dir == null) { Debug.Log("SELFTEST PASS: refused"); EditorApplication.Exit(0); }
        else { Debug.Log("SELFTEST FAIL: exported " + dir); EditorApplication.Exit(1); }
    }
}
