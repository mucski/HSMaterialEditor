using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using HSMaterialEditor;

internal static class Program
{
    private static int _failed, _passed;

    private static void Check(bool condition, string name)
    {
        if (condition) { _passed++; return; }
        _failed++;
        Console.WriteLine("FAIL: " + name);
    }

    private const string Good =
        "<ShaderPack Id=\"HS1Example\" Name=\"HS1 Example Shaders\" Author=\"a\" Version=\"1.0\" Bundle=\"hs1example.unity3d\">" +
        "<Shader Name=\"Custom/HS1Example/Matcap Rim\" RenderQueue=\"\">" +
        "<Property Name=\"Color\" Type=\"Color\" DefaultValue=\"1,0.5,0.25,1\" />" +
        "<Property Name=\"MatCap\" Type=\"Texture\" DefaultValue=\"MatcapDefault\" />" +
        "<Property Name=\"RimPower\" Type=\"Float\" DefaultValue=\"3.5\" Range=\"0.5,8\" />" +
        "<Property Name=\"RIM_ON\" Type=\"Keyword\" DefaultValue=\"True\" />" +
        "</Shader></ShaderPack>";

    private static void TestGoodPack()
    {
        var errors = new List<string>();
        ShaderPack p = ShaderPackReader.Read(Good, "dir", errors);
        Check(p != null, "good pack reads");
        Check(errors.Count == 0, "good pack has no errors");
        Check(p.Id == "HS1Example" && p.Name == "HS1 Example Shaders" && p.BundleFile == "hs1example.unity3d" && p.Directory == "dir", "pack attributes");
        Check(p.Shaders.Count == 1 && p.Shaders[0].Properties.Count == 4, "one shader, four properties");
        PackProperty f = p.Shaders[0].Properties[2];
        Check(f.Type == "Float" && f.DefaultValue == "3.5" && f.Range == "0.5,8", "float default + range kept");
        Check(p.Shaders[0].Properties[3].DefaultValue == "True", "keyword default");
    }

    private static void TestNameDefaultsToId()
    {
        var errors = new List<string>();
        string xml = Good.Replace("Name=\"HS1 Example Shaders\" ", "");
        ShaderPack p = ShaderPackReader.Read(xml, "dir", errors);
        Check(p != null && p.Name == "HS1Example", "Name defaults to Id");
    }

    private static void TestBadRootAndIds()
    {
        var errors = new List<string>();
        Check(ShaderPackReader.Read("<nope/>", "d", errors) == null && errors.Count == 1, "wrong root element rejected");
        errors.Clear();
        Check(ShaderPackReader.Read("not xml", "d", errors) == null && errors.Count == 1, "broken xml rejected");
        errors.Clear();
        Check(ShaderPackReader.Read(Good.Replace("Id=\"HS1Example\"", "Id=\"bad id!\""), "d", errors) == null, "invalid Id rejected");
        errors.Clear();
        Check(ShaderPackReader.Read(Good.Replace(" Bundle=\"hs1example.unity3d\"", ""), "d", errors) == null, "missing Bundle rejected");
    }

    private static void TestShaderRules()
    {
        var errors = new List<string>();
        string wrongPrefix = Good.Replace("Custom/HS1Example/Matcap Rim", "Custom/Other/Matcap Rim");
        Check(ShaderPackReader.Read(wrongPrefix, "d", errors) == null && errors.Count >= 2, "shader outside Custom/<Id>/ skipped, empty pack rejected");
        errors.Clear();
        string dup = Good.Replace("</ShaderPack>", "<Shader Name=\"Custom/HS1Example/Matcap Rim\" /></ShaderPack>");
        ShaderPack p = ShaderPackReader.Read(dup, "d", errors);
        Check(p != null && p.Shaders.Count == 1 && errors.Count == 1, "duplicate shader in one pack skipped");
    }

    private static void TestPropertyRules()
    {
        var errors = new List<string>();
        string xml = Good
            .Replace("Type=\"Color\" DefaultValue=\"1,0.5,0.25,1\"", "Type=\"Color\" DefaultValue=\"red\"")
            .Replace("Range=\"0.5,8\"", "Range=\"a,b\"")
            .Replace("<Property Name=\"RIM_ON\"", "<Property Name=\"Vec\" Type=\"Vector\" /><Property Name=\"RIM_ON\"")
            .Replace("<Property Name=\"MatCap\"", "<Property Name=\"_MatCap2\" Type=\"Texture\" /><Property Name=\"MatCap\"");
        ShaderPack p = ShaderPackReader.Read(xml, "d", errors);
        List<PackProperty> props = p.Shaders[0].Properties;
        Check(props[0].DefaultValue == null, "bad color default dropped");
        Check(props.Find(x => x.Name == "RimPower").Range == null, "bad range dropped");
        Check(props.Find(x => x.Name == "Vec") == null, "unknown type skipped");
        Check(props.Find(x => x.Name == "_MatCap2") == null, "name with leading underscore skipped");
        Check(errors.Count == 4, "four property errors reported (got " + errors.Count + ")");
    }

    private static void TestCommaLocale()
    {
        CultureInfo old = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
        try
        {
            var errors = new List<string>();
            ShaderPack p = ShaderPackReader.Read(Good, "d", errors);
            Check(p != null && errors.Count == 0 && p.Shaders[0].Properties[2].DefaultValue == "3.5", "invariant parsing under de-DE");
        }
        finally { Thread.CurrentThread.CurrentCulture = old; }
    }

    // pack.xml numbers are invariant, but Material Editor parses defaults and ranges with the current culture.
    private static void TestCultureConversion()
    {
        CultureInfo de = new CultureInfo("de-DE");
        Check(ShaderPackRules.InvariantToCulture("0.72", de) == "0,72", "0.72 -> 0,72 for de-DE");
        Check(ShaderPackRules.InvariantToCulture("3", de) == "3", "integer unchanged");
        Check(ShaderPackRules.InvariantToCulture(null, de) == null, "null stays null");
        CultureInfo old = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = de;
        try
        {
            float[] c = ShaderPackRules.ParseInvariantFloats("0.72,0.68,0.8,1");
            Check(c != null && c.Length == 4 && Math.Abs(c[0] - 0.72f) < 1e-6f && c[3] == 1f, "color parsed invariant under de-DE");
            Check(ShaderPackRules.ParseInvariantFloats("red") == null, "bad color -> null");
        }
        finally { Thread.CurrentThread.CurrentCulture = old; }
    }

    // Only a shader nobody has (not registered, not in memory) or a pack shader that failed counts as "missing".
    private static void TestShouldReportMissing()
    {
        Check(ShaderPackRules.ShouldReportMissing(false, false, false), "unknown + not in memory -> report (pack/mod missing)");
        Check(!ShaderPackRules.ShouldReportMissing(false, true, false), "unknown but in memory (mod original on Reset) -> no report");
        Check(!ShaderPackRules.ShouldReportMissing(true, false, false), "built-in that failed to load -> log only");
        Check(ShaderPackRules.ShouldReportMissing(true, false, true), "pack shader that failed to load -> report");
    }

    // Reset to an original shader ME has no entry for (e.g. a mod's shader swap): register it only if it is in memory.
    private static void TestRegisterForReset()
    {
        Check(ShaderPackRules.ShouldRegisterForReset(false, true), "unregistered + in memory -> register for the reset");
        Check(!ShaderPackRules.ShouldRegisterForReset(false, false), "unregistered + not in memory -> nothing to register");
        Check(!ShaderPackRules.ShouldRegisterForReset(true, true), "already registered -> leave as is");
    }

    // A character edit saved under one entry (e.g. the top's body copy) must be found from another entry that shows the
    // same material instance (the Body entry) - and only then.
    private sealed class Edit { public int Type, Slot; public string Material, Property; }

    private static bool ResolveOwner(List<Edit> edits, int type, int slot, string material, string property, Func<int, int, bool> usesMaterial, out int rType, out int rSlot)
    {
        return HS1EditOwner.Resolve(edits, e => e.Material == material && e.Property == property, e => e.Type, e => e.Slot, type, slot, usesMaterial, out rType, out rSlot);
    }

    private static void TestEditOwner()
    {
        const int Clothing = 0, Character = 5, Accessory = 3;
        var edits = new List<Edit>
        {
            new Edit { Type = Clothing, Slot = 0, Material = "cf_m_body", Property = "shader" },
            new Edit { Type = Accessory, Slot = 2, Material = "default", Property = "shader" },
        };
        int t, s;
        Check(ResolveOwner(edits, Character, 0, "cf_m_body", "shader", (ot, os) => ot == Clothing && os == 0, out t, out s) && t == Clothing && s == 0,
            "Body entry finds the edit saved under the top (same material instance)");
        Check(!ResolveOwner(edits, Accessory, 5, "default", "shader", (ot, os) => false, out t, out s) && t == Accessory && s == 5,
            "accessory 'default' does not match another accessory's 'default' (different instance)");
        Check(!ResolveOwner(edits, Character, 0, "cf_m_body", "Color", (ot, os) => true, out t, out s) && t == Character && s == 0,
            "a different property is not redirected");
        edits.Add(new Edit { Type = Character, Slot = 0, Material = "cf_m_body", Property = "shader" });
        Check(!ResolveOwner(edits, Character, 0, "cf_m_body", "shader", (ot, os) => true, out t, out s) && t == Character && s == 0,
            "an entry's own edit always wins");
    }

    private static void TestReadAll()
    {
        string root = Path.Combine(Path.GetTempPath(), "hsme_packs_test");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        var errors = new List<string>();
        Check(ShaderPackReader.ReadAll(root, errors).Count == 0 && errors.Count == 0, "missing root: nothing, no error");

        Directory.CreateDirectory(Path.Combine(root, "A"));
        File.WriteAllText(Path.Combine(root, "A/pack.xml"), Good);
        File.WriteAllText(Path.Combine(root, "A/hs1example.unity3d"), "x");
        Directory.CreateDirectory(Path.Combine(root, "B"));
        File.WriteAllText(Path.Combine(root, "B/pack.xml"), Good.Replace("hs1example.unity3d", "other.unity3d"));
        File.WriteAllText(Path.Combine(root, "B/other.unity3d"), "x");
        Directory.CreateDirectory(Path.Combine(root, "C"));
        File.WriteAllText(Path.Combine(root, "C/pack.xml"), Good.Replace("hs1example.unity3d", "gone.unity3d"));
        Directory.CreateDirectory(Path.Combine(root, "Stray"));

        List<ShaderPack> packs = ShaderPackReader.ReadAll(root, errors);
        Check(packs.Count == 1 && packs[0].Directory.EndsWith("A"), "only A survives (B duplicates A's shader, C lacks its bundle, Stray has no pack.xml)");
        Check(errors.Count == 3, "three errors: duplicate, missing bundle, stray folder (got " + errors.Count + ")");
        Directory.Delete(root, true);
    }

    private static int Main()
    {
        TestGoodPack();
        TestNameDefaultsToId();
        TestBadRootAndIds();
        TestShaderRules();
        TestPropertyRules();
        TestCommaLocale();
        TestReadAll();
        TestCultureConversion();
        TestShouldReportMissing();
        TestRegisterForReset();
        TestEditOwner();
        string built = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\ShaderPackKit\Built");
        if (Directory.Exists(built))
        {
            var errs = new List<string>();
            List<ShaderPack> packs = ShaderPackReader.ReadAll(built, errs);
            foreach (string e in errs) Console.WriteLine("  built pack: " + e);
            Check(packs.Count == 1 && packs[0].Shaders.Count == 2 && errs.Count == 0, "exported example pack reads cleanly");
            PackShader matcap = packs.Count == 1 ? packs[0].Shaders.Find(s => s.Name == "Custom/HS1Example/Matcap Rim") : null;
            Check(matcap != null && matcap.Properties.Exists(p => p.Name == "MatCap" && p.DefaultValue == "MatcapDefault"), "matcap default texture exported");
            Check(matcap != null && matcap.Properties.Exists(p => p.Name == "RIM_ON" && p.Type == "Keyword" && p.DefaultValue == "True"), "rim keyword exported");
        }
        else Check(false, "exported example pack missing at " + built);
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }
}
