using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Xml;
using MaterialEditorAPI;
using Studio;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace HSMaterialEditor
{
    // Timeline keyframing for Material Editor values, modelled on upstream master's
    // TimelineCompatibilityHelper (Material Editor 3.1.24 had none): click a property's label in the
    // Material Editor window to select it (it turns cyan), then add the matching "Material Editor"
    // interpolable in Timeline. Keyframes store the object path under the Studio object, renderer,
    // material and property.
    //
    // Deliberately uses Timeline's own object-typed API (Timeline.Timeline.AddInterpolableModelDynamic
    // with InterpolableDelegate) through reflection instead of upstream's generic wrapper: generic BCL
    // delegates closed over Unity value types (e.g. Func<Color>) can make HS1's old Mono fail to load
    // the assembly, and referencing Timeline.dll directly clashes with its own UILib namespace.
    // Reflection also keeps Timeline optional.
    internal static class HS1Timeline
    {
        private const string Owner = "Material Editor";

        // ---- selection (set by clicking a row label) -------------------------------------------

        private class Selection
        {
            public GameObject GameObject;
            public ItemInfo.RowItemType Type;
            public string RendererName, MaterialName, PropertyName;
        }

        private static Selection _selected;
        private static readonly Color SelectedColor = new Color(0.2f, 0.85f, 1f);
        private static readonly Dictionary<Text, Color> OriginalLabelColors = new Dictionary<Text, Color>();

        // Property rows don't know their renderer/material; the list is built in order (renderer
        // header, its settings, material header, shader, properties), so fill them in by walking it.
        public static void AnnotateItems(List<ItemInfo> items, GameObject go)
        {
            string renderer = null, material = null, lastTexture = null;
            foreach (ItemInfo item in items)
            {
                if (item.ItemType == ItemInfo.RowItemType.Renderer) renderer = item.RendererName;
                if (item.ItemType == ItemInfo.RowItemType.Material) material = item.MaterialName;
                if (item.ItemType == ItemInfo.RowItemType.TextureProperty) lastTexture = item.LabelText;
                item.HS1GameObject = go;
                item.HS1RendererName = renderer;
                item.HS1MaterialName = material;
                item.HS1PropertyName = item.ItemType == ItemInfo.RowItemType.TextureOffsetScale ? lastTexture : item.LabelText;
            }
        }

        // Called for every row bound in the window: makes its label clickable and shows the
        // current selection.
        public static void BindLabel(Text label, ItemInfo item)
        {
            if (label == null || item == null || !Supported(item.ItemType)) { Tint(label, false); return; }

            Button button = label.GetComponent<Button>();
            if (button == null)
            {
                button = label.gameObject.AddComponent<Button>();
                button.transition = Selectable.Transition.None;
                label.raycastTarget = true;
            }
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => Select(item));
            Tint(label, IsSelected(item));
        }

        private static void Tint(Text label, bool selected)
        {
            if (label == null) return;
            Color original;
            if (!OriginalLabelColors.TryGetValue(label, out original))
                OriginalLabelColors[label] = original = label.color;
            label.color = selected ? SelectedColor : original;
        }

        private static bool Supported(ItemInfo.RowItemType type)
        {
            switch (type)
            {
                case ItemInfo.RowItemType.RendererEnabled:
                case ItemInfo.RowItemType.RendererShadowCastingMode:
                case ItemInfo.RowItemType.RendererReceiveShadows:
                case ItemInfo.RowItemType.Shader:
                case ItemInfo.RowItemType.ShaderRenderQueue:
                case ItemInfo.RowItemType.TextureOffsetScale:
                case ItemInfo.RowItemType.ColorProperty:
                case ItemInfo.RowItemType.FloatProperty:
                    return true;
            }
            return false;
        }

        // Used by the HSUIKit window (HS1Kit), which draws its own labels.
        internal static bool KitSupported(ItemInfo.RowItemType type) { return Supported(type); }
        internal static bool KitIsSelected(ItemInfo item) { return item != null && IsSelected(item); }
        internal static void KitSelect(ItemInfo item) { if (item != null && Supported(item.ItemType)) Select(item); }

        private static bool IsSelected(ItemInfo item)
        {
            return _selected != null && _selected.GameObject == item.HS1GameObject && _selected.Type == item.ItemType
                && _selected.RendererName == item.HS1RendererName && _selected.MaterialName == item.HS1MaterialName
                && _selected.PropertyName == item.HS1PropertyName;
        }

        // Clicking the selected label again clears the selection (Timeline then offers no
        // Material Editor interpolable until something is selected again).
        private static void Select(ItemInfo item)
        {
            if (IsSelected(item))
            {
                _selected = null;
                Log.Write("Timeline selection cleared.");
                if (MaterialEditorUI.Visible && KK_Plugins.MaterialEditor.MEStudio.Instance != null) KK_Plugins.MaterialEditor.MEStudio.Instance.HS1Refresh();
                RefreshInterpolablesList();
                return;
            }
            _selected = new Selection
            {
                GameObject = item.HS1GameObject,
                Type = item.ItemType,
                RendererName = item.HS1RendererName,
                MaterialName = item.HS1MaterialName,
                PropertyName = item.HS1PropertyName,
            };
            Log.Write("Timeline selection: " + item.ItemType + " " + item.HS1RendererName + "/" + item.HS1MaterialName + "/" + item.HS1PropertyName);
            if (MaterialEditorUI.Visible && KK_Plugins.MaterialEditor.MEStudio.Instance != null) KK_Plugins.MaterialEditor.MEStudio.Instance.HS1Refresh();
            RefreshInterpolablesList();
        }

        // ---- keyframe parameter ----------------------------------------------------------------

        private class Target
        {
            public string Path, RendererName, MaterialName, PropertyName;

            // Timeline identifies an interpolable by its parameter's hash (as upstream's MaterialInfo
            // does), so equal targets must hash equally.
            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = 17;
                    hash = hash * 31 + (Path ?? "").GetHashCode();
                    hash = hash * 31 + (RendererName ?? "").GetHashCode();
                    hash = hash * 31 + (MaterialName ?? "").GetHashCode();
                    return hash * 31 + (PropertyName ?? "").GetHashCode();
                }
            }

            public override bool Equals(object obj)
            {
                var o = obj as Target;
                return o != null && o.Path == Path && o.RendererName == RendererName && o.MaterialName == MaterialName && o.PropertyName == PropertyName;
            }

            public GameObject Resolve(ObjectCtrlInfo oci)
            {
                GameObject root = RootOf(oci);
                if (root == null) return null;
                if (string.IsNullOrEmpty(Path)) return root;
                Transform t = root.transform.Find(Path);
                return t != null ? t.gameObject : null;
            }

            public Material GetMaterial(ObjectCtrlInfo oci)
            {
                GameObject go = Resolve(oci);
                if (go == null) return null;
                foreach (Renderer r in MaterialAPI.GetRendererList(go))
                    foreach (Material m in MaterialAPI.GetMaterials(go, r))
                        if (m.NameFormatted() == MaterialName) return m;
                return null;
            }

            public Renderer GetRenderer(ObjectCtrlInfo oci)
            {
                GameObject go = Resolve(oci);
                if (go == null) return null;
                foreach (Renderer r in MaterialAPI.GetRendererList(go))
                    if (r.NameFormatted() == RendererName) return r;
                return null;
            }
        }

        private static GameObject RootOf(ObjectCtrlInfo oci)
        {
            OCIItem item = oci as OCIItem;
            if (item != null) return item.objectItem;
            OCIChar chara = oci as OCIChar;
            if (chara != null && chara.charInfo != null) return chara.charInfo.gameObject;
            return null;
        }

        private static string PathFrom(Transform root, Transform t)
        {
            var parts = new List<string>();
            for (; t != null && t != root; t = t.parent) parts.Insert(0, t.name);
            return t == root ? string.Join("/", parts.ToArray()) : null;
        }

        private static bool SelectionBelongsTo(ObjectCtrlInfo oci)
        {
            if (_selected == null || _selected.GameObject == null) return false;
            GameObject root = RootOf(oci);
            return root != null && PathFrom(root.transform, _selected.GameObject.transform) != null;
        }

        private static object GetParameter(ObjectCtrlInfo oci)
        {
            return new Target
            {
                Path = PathFrom(RootOf(oci).transform, _selected.GameObject.transform),
                RendererName = _selected.RendererName,
                MaterialName = _selected.MaterialName,
                PropertyName = _selected.PropertyName,
            };
        }

        private static void WriteParameter(ObjectCtrlInfo oci, XmlTextWriter writer, object parameter)
        {
            var p = (Target)parameter;
            writer.WriteAttributeString("path", p.Path ?? "");
            writer.WriteAttributeString("renderer", p.RendererName ?? "");
            writer.WriteAttributeString("material", p.MaterialName ?? "");
            writer.WriteAttributeString("property", p.PropertyName ?? "");
        }

        private static object ReadParameter(ObjectCtrlInfo oci, XmlNode node)
        {
            return new Target
            {
                Path = Attr(node, "path"),
                RendererName = Attr(node, "renderer"),
                MaterialName = Attr(node, "material"),
                PropertyName = Attr(node, "property"),
            };
        }

        private static string Attr(XmlNode node, string name)
        {
            return node.Attributes != null && node.Attributes[name] != null ? node.Attributes[name].Value : "";
        }

        // ---- value kinds -------------------------------------------------------------------------

        private abstract class Kind
        {
            public string Id, Name;
            public ItemInfo.RowItemType Row;
            public bool UsesRenderer;

            public abstract object Get(ObjectCtrlInfo oci, Target p);
            public abstract void Set(ObjectCtrlInfo oci, Target p, object left, object right, float factor);
            public abstract object Read(XmlNode node);
            public abstract void Write(XmlTextWriter writer, object value);

            // InterpolableDelegate target (signature must match Timeline.InterpolableDelegate).
            public void Interpolate(ObjectCtrlInfo oci, object parameter, object left, object right, float factor)
            {
                try { Set(oci, (Target)parameter, left, right, factor); }
                catch (Exception e) { Log.Write("Timeline " + Id + " interpolate EXCEPTION: " + e); }
            }

            public string Label(Target p)
            {
                return UsesRenderer ? p.RendererName : p.MaterialName + (string.IsNullOrEmpty(p.PropertyName) || Row == ItemInfo.RowItemType.Shader || Row == ItemInfo.RowItemType.ShaderRenderQueue ? "" : "." + p.PropertyName);
            }
        }

        private static float ReadFloat(XmlNode node, string attr) { return float.Parse(Attr(node, attr), CultureInfo.InvariantCulture); }
        private static string F(float v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        private class FloatKind : Kind
        {
            public override object Get(ObjectCtrlInfo oci, Target p) { return p.GetMaterial(oci).GetFloat("_" + p.PropertyName); }
            public override void Set(ObjectCtrlInfo oci, Target p, object l, object r, float f) { MaterialAPI.SetFloat(p.Resolve(oci), p.MaterialName, p.PropertyName, Mathf.LerpUnclamped((float)l, (float)r, f)); }
            public override object Read(XmlNode n) { return ReadFloat(n, "value"); }
            public override void Write(XmlTextWriter w, object v) { w.WriteAttributeString("value", F((float)v)); }
        }

        private class ColorKind : Kind
        {
            public override object Get(ObjectCtrlInfo oci, Target p) { return p.GetMaterial(oci).GetColor("_" + p.PropertyName); }
            public override void Set(ObjectCtrlInfo oci, Target p, object l, object r, float f) { MaterialAPI.SetColor(p.Resolve(oci), p.MaterialName, p.PropertyName, Color.LerpUnclamped((Color)l, (Color)r, f)); }
            public override object Read(XmlNode n) { return new Color(ReadFloat(n, "r"), ReadFloat(n, "g"), ReadFloat(n, "b"), ReadFloat(n, "a")); }
            public override void Write(XmlTextWriter w, object v)
            {
                var c = (Color)v;
                w.WriteAttributeString("r", F(c.r)); w.WriteAttributeString("g", F(c.g));
                w.WriteAttributeString("b", F(c.b)); w.WriteAttributeString("a", F(c.a));
            }
        }

        private class Vector2Kind : Kind
        {
            public bool Scale;
            public override object Get(ObjectCtrlInfo oci, Target p)
            {
                Material m = p.GetMaterial(oci);
                return Scale ? m.GetTextureScale("_" + p.PropertyName) : m.GetTextureOffset("_" + p.PropertyName);
            }
            public override void Set(ObjectCtrlInfo oci, Target p, object l, object r, float f)
            {
                Vector2 v = Vector2.LerpUnclamped((Vector2)l, (Vector2)r, f);
                if (Scale) MaterialAPI.SetTextureScale(p.Resolve(oci), p.MaterialName, p.PropertyName, v);
                else MaterialAPI.SetTextureOffset(p.Resolve(oci), p.MaterialName, p.PropertyName, v);
            }
            public override object Read(XmlNode n) { return new Vector2(ReadFloat(n, "x"), ReadFloat(n, "y")); }
            public override void Write(XmlTextWriter w, object v) { var x = (Vector2)v; w.WriteAttributeString("x", F(x.x)); w.WriteAttributeString("y", F(x.y)); }
        }

        private class ShaderKind : Kind
        {
            public override object Get(ObjectCtrlInfo oci, Target p) { return p.GetMaterial(oci).shader.NameFormatted(); }
            public override void Set(ObjectCtrlInfo oci, Target p, object l, object r, float f)
            {
                Material m = p.GetMaterial(oci);
                if (m != null && m.shader.NameFormatted() != (string)l) MaterialAPI.SetShader(p.Resolve(oci), p.MaterialName, (string)l);
            }
            public override object Read(XmlNode n) { return Attr(n, "value"); }
            public override void Write(XmlTextWriter w, object v) { w.WriteAttributeString("value", (string)v); }
        }

        private class RenderQueueKind : Kind
        {
            public override object Get(ObjectCtrlInfo oci, Target p) { return p.GetMaterial(oci).renderQueue; }
            public override void Set(ObjectCtrlInfo oci, Target p, object l, object r, float f) { MaterialAPI.SetRenderQueue(p.Resolve(oci), p.MaterialName, (int)Mathf.LerpUnclamped((int)l, (int)r, f)); }
            public override object Read(XmlNode n) { return int.Parse(Attr(n, "value"), CultureInfo.InvariantCulture); }
            public override void Write(XmlTextWriter w, object v) { w.WriteAttributeString("value", ((int)v).ToString(CultureInfo.InvariantCulture)); }
        }

        private class RendererKind : Kind
        {
            public int Which; // 0 enabled, 1 shadow casting mode, 2 receive shadows
            public override object Get(ObjectCtrlInfo oci, Target p)
            {
                Renderer r = p.GetRenderer(oci);
                return Which == 0 ? (r.enabled ? 1 : 0) : Which == 1 ? (int)r.shadowCastingMode : (r.receiveShadows ? 1 : 0);
            }
            public override void Set(ObjectCtrlInfo oci, Target p, object l, object r, float f)
            {
                int v = (int)l; // discrete: hold the left keyframe's value
                GameObject go = p.Resolve(oci);
                if (Which == 0) MaterialAPI.SetRendererEnabled(go, p.RendererName, v == 1);
                else if (Which == 1) MaterialAPI.SetRendererShadowCastingMode(go, p.RendererName, (ShadowCastingMode)v);
                else MaterialAPI.SetRendererReceiveShadows(go, p.RendererName, v == 1);
            }
            public override object Read(XmlNode n) { return int.Parse(Attr(n, "value"), CultureInfo.InvariantCulture); }
            public override void Write(XmlTextWriter w, object v) { w.WriteAttributeString("value", ((int)v).ToString(CultureInfo.InvariantCulture)); }
        }

        // ---- registration --------------------------------------------------------------------------

        private static MethodInfo _refresh;

        public static void Register()
        {
            Type timeline = Type.GetType("Timeline.Timeline, Timeline");
            Type delegateType = Type.GetType("Timeline.InterpolableDelegate, Timeline");
            if (timeline == null || delegateType == null)
            {
                Log.Write("HS1Timeline: Timeline not installed - keyframing disabled.");
                return;
            }
            MethodInfo add = null;
            foreach (MethodInfo m in timeline.GetMethods(BindingFlags.Public | BindingFlags.Static))
                if (m.Name == "AddInterpolableModelDynamic" && m.GetParameters()[3].ParameterType == delegateType) add = m;
            _refresh = timeline.GetMethod("RefreshInterpolablesList", BindingFlags.Public | BindingFlags.Static);
            if (add == null)
            {
                Log.Write("HS1Timeline: AddInterpolableModelDynamic(InterpolableDelegate...) not found - keyframing disabled.");
                return;
            }

            var kinds = new Kind[]
            {
                new FloatKind { Id = "floatProperty", Name = "Float Property", Row = ItemInfo.RowItemType.FloatProperty },
                new ColorKind { Id = "colorProperty", Name = "Color Property", Row = ItemInfo.RowItemType.ColorProperty },
                new Vector2Kind { Id = "textureOffset", Name = "Texture Offset", Row = ItemInfo.RowItemType.TextureOffsetScale },
                new Vector2Kind { Id = "textureScale", Name = "Texture Scale", Row = ItemInfo.RowItemType.TextureOffsetScale, Scale = true },
                new ShaderKind { Id = "shader", Name = "Shader", Row = ItemInfo.RowItemType.Shader },
                new RenderQueueKind { Id = "renderQueue", Name = "Render Queue", Row = ItemInfo.RowItemType.ShaderRenderQueue },
                new RendererKind { Id = "rendererEnabled", Name = "Renderer Enabled", Row = ItemInfo.RowItemType.RendererEnabled, UsesRenderer = true, Which = 0 },
                new RendererKind { Id = "shadowCastingMode", Name = "Shadow Casting Mode", Row = ItemInfo.RowItemType.RendererShadowCastingMode, UsesRenderer = true, Which = 1 },
                new RendererKind { Id = "receiveShadows", Name = "Receive Shadows", Row = ItemInfo.RowItemType.RendererReceiveShadows, UsesRenderer = true, Which = 2 },
            };

            foreach (Kind kind in kinds)
            {
                Kind k = kind;
                Delegate interpolate = Delegate.CreateDelegate(delegateType, k, typeof(Kind).GetMethod("Interpolate"));
                Func<ObjectCtrlInfo, bool> isCompatible = oci => _selected != null && _selected.Type == k.Row && SelectionBelongsTo(oci);
                Func<ObjectCtrlInfo, object, object> getValue = (oci, p) => k.Get(oci, (Target)p);
                Func<object, XmlNode, object> readValue = (p, node) => k.Read(node);
                Action<object, XmlTextWriter, object> writeValue = (p, w, v) => k.Write(w, v);
                Func<ObjectCtrlInfo, object> getParameter = GetParameter;
                Func<ObjectCtrlInfo, XmlNode, object> readParameter = ReadParameter;
                Action<ObjectCtrlInfo, XmlTextWriter, object> writeParameter = WriteParameter;
                Func<ObjectCtrlInfo, object, object, object, bool> checkIntegrity = (oci, p, l, r) =>
                {
                    var t = (Target)p;
                    return k.UsesRenderer ? t.GetRenderer(oci) != null : t.GetMaterial(oci) != null;
                };
                Func<string, ObjectCtrlInfo, object, string> finalName = (name, oci, p) => name + ": " + k.Label((Target)p);

                add.Invoke(null, new object[]
                {
                    Owner, k.Id, k.Name, interpolate, null, isCompatible, getValue, readValue, writeValue, getParameter,
                    readParameter, writeParameter, checkIntegrity, true, finalName, null
                });
            }
            Log.Write("HS1Timeline: registered " + kinds.Length + " interpolables.");
        }

        private static void RefreshInterpolablesList()
        {
            if (_refresh == null) return;
            try { _refresh.Invoke(null, null); }
            catch (Exception e) { Log.Write("HS1Timeline: refresh EXCEPTION: " + e); }
        }
    }
}
