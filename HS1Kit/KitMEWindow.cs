using System.Collections.Generic;
using HSUIKit;
using MaterialEditorAPI;
using UnityEngine;
using UnityEngine.UI;

namespace HSMaterialEditor
{
    // The HSUIKit Material Editor window: header (filter, part selector, expand/collapse) and a
    // virtualized list. Upstream's PopulateList still builds the flat ItemInfo list (all renderers,
    // then all materials); this window regroups it: each renderer is a collapsible group holding its
    // settings and the materials it uses, each material again collapsible. A material used by
    // several listed renderers appears under each of them (same ItemInfo objects, so the copies stay
    // in sync). Materials no listed renderer uses (possible with a filter) are listed on their own.
    // Only rows inside the viewport exist; they are pooled per row type.
    internal class KitMEWindow : MonoBehaviour
    {
        private const float HeaderRowH = 42f, SubHeaderRowH = 38f, GroupGap = 10f, PropertyRowH = 34f, TextureRowH = 64f;
        private const float RowGap = 2f, ListPad = 6f, Indent = 18f, CullMargin = 160f;
        private const int CollapseRenderersAbove = 3;

        private static KitMEWindow _instance;

        internal sealed class Entry
        {
            public ItemInfo Item;
            public int Depth;
            public string Key;   // group key for headers
            public int Shared;   // >1: material used by this many listed renderers
        }

        private sealed class Group
        {
            public ItemInfo Header;
            public string Name;
            public readonly List<ItemInfo> Rows = new List<ItemInfo>();
            public readonly List<Group> Materials = new List<Group>();
            public string Key;
        }

        private KitWindow _window;
        private KitInput _filter;
        private KitDropdown _itemType;
        private Dropdown _stockItemType;
        private KitScroll _scroll;
        private RectTransform _content;
        private KitText _empty;
        private bool _settingFilter;

        private readonly List<ItemInfo> _items = new List<ItemInfo>();
        private readonly List<Group> _rendererGroups = new List<Group>();
        private readonly List<Group> _orphanMaterials = new List<Group>();
        private readonly Dictionary<string, int> _materialUsage = new Dictionary<string, int>();
        private readonly Dictionary<string, Material> _materialsByName = new Dictionary<string, Material>();
        private readonly HashSet<string> _collapsed = new HashSet<string>();

        private readonly List<Entry> _entries = new List<Entry>();
        private readonly List<float> _tops = new List<float>();
        private readonly List<float> _heights = new List<float>();
        private readonly Dictionary<int, KitMERow> _active = new Dictionary<int, KitMERow>();
        private readonly Dictionary<ItemInfo.RowItemType, Stack<KitMERow>> _pool = new Dictionary<ItemInfo.RowItemType, Stack<KitMERow>>();
        private readonly List<int> _release = new List<int>();
        private float _lastY = float.NaN, _lastViewH = float.NaN;
        private float _nextTextureCheck;
        private GameObject _currentObject;

        internal static readonly List<string> ShaderOptions = new List<string>();

        public static bool IsVisible { get { return _instance != null && _instance._window != null && _instance._window.Visible; } }

        public static void Probe()
        {
            Kit.Ensure();
        }

        private static KitMEWindow Instance
        {
            get
            {
                if (_instance == null)
                {
                    GameObject go = new GameObject("HSMaterialEditorKitWindow");
                    DontDestroyOnLoad(go);
                    _instance = go.AddComponent<KitMEWindow>();
                    _instance.Build();
                }
                return _instance;
            }
        }

        public static void SetVisible(bool visible)
        {
            if (visible) Instance._window.Show();
            else if (_instance != null && _instance._window != null) _instance._window.Hide();
        }

        public static void BeginPopulate(string filter, GameObject go)
        {
            KitMEWindow w = Instance;
            if (!w._window.Visible) w._window.Show();
            w.SetFilterText(filter ?? "");
            if (go == null) w.SetList(null, null);
        }

        public static void SetItems(List<ItemInfo> items, GameObject go)
        {
            Instance.SetList(items, go);
        }

        // Mirrors upstream's stock part dropdown. The stock one stays authoritative: picking here
        // sets its value, which fires upstream's ChangeItemType.
        public static void SyncItemTypes(Dropdown stock)
        {
            KitMEWindow w = Instance;
            w._stockItemType = stock;
            bool show = stock.gameObject.activeSelf && stock.options.Count > 0;
            if (w._itemType.gameObject.activeSelf != show) w._itemType.gameObject.SetActive(show);
            if (!show) return;
            List<string> names = new List<string>(stock.options.Count);
            for (int i = 0; i < stock.options.Count; i++) names.Add(stock.options[i].text);
            w._itemType.SetOptions(names, stock.value);
        }

        // Material of the current object by (formatted) name - for texture previews.
        internal static Material FindMaterial(string name)
        {
            if (_instance == null || string.IsNullOrEmpty(name)) return null;
            Material m;
            _instance._materialsByName.TryGetValue(name, out m);
            return m;
        }

        internal static bool IsCollapsed(string key)
        {
            return _instance != null && key != null && _instance._collapsed.Contains(key);
        }

        internal static void Toggle(string key)
        {
            if (_instance == null || key == null) return;
            if (!_instance._collapsed.Remove(key)) _instance._collapsed.Add(key);
            KitPopup.CloseAll();
            _instance.Flatten();
        }

        // ------------------------------------------------------------------ build

        private void Build()
        {
            _window = KitWindow.Create("Material Editor", 820f, 700f)
                .Resizable(new Vector2(720f, 380f), new Vector2(2600f, 2000f))
                .Remember("HSMaterialEditor");
            _window.VisibilityChanged += delegate(bool v)
            {
                if (v) return;
                if (MaterialEditorUI.TexChangeWatcher != null) MaterialEditorUI.TexChangeWatcher.Dispose();
            };

            VerticalLayoutGroup v2 = _window.Content.gameObject.AddComponent<VerticalLayoutGroup>();
            v2.padding = new RectOffset(14, 14, 12, 12);
            v2.spacing = 10f;
            v2.childForceExpandWidth = true;
            v2.childForceExpandHeight = false;
            RectTransform c = _window.Content;

            RectTransform bar = KitLayout.Row(c, 8f);
            Kit.Layout(bar.gameObject, -1f, 34f);
            _filter = KitInput.Create(bar, "Filter renderers / materials (comma separated)", "", delegate(string s)
            {
                if (_settingFilter || KK_Plugins.MaterialEditor.MEStudio.Instance == null) return;
                KK_Plugins.MaterialEditor.MEStudio.Instance.RefreshUI(s ?? "");
            });
            _filter.GetComponent<LayoutElement>().flexibleWidth = 1f;
            _itemType = KitDropdown.Create(bar, new[] { "Body" }, 0, delegate(int i)
            {
                if (_stockItemType != null && _stockItemType.value != i) _stockItemType.value = i;
            });
            Kit.Layout(_itemType.gameObject, 220f, 34f);
            _itemType.SearchThreshold = 0;
            _itemType.gameObject.SetActive(false);
            KitTooltip.Attach(_itemType.gameObject, "Body, clothes, hair or accessory of the selected character");
            KitIconButton expand = KitIconButton.Create(bar, Sprites.Chevron, 30f, false, ExpandAll);
            KitTooltip.Attach(expand.gameObject, "Expand all");
            KitIconButton collapse = KitIconButton.Create(bar, Sprites.Chevron, 30f, false, CollapseAll);
            collapse.Icon.transform.localEulerAngles = new Vector3(0f, 0f, 180f);
            KitTooltip.Attach(collapse.gameObject, "Collapse all");

            RectTransform box = Kit.Rect(c, "List");
            LayoutElement ble = box.gameObject.AddComponent<LayoutElement>();
            ble.flexibleHeight = 1f;
            ble.minHeight = 120f;
            Image boxBg = _boxBg = box.gameObject.AddComponent<Image>();
            Kit.SetSprite(boxBg, Sprites.Rounded(Theme.RadiusSmall));
            boxBg.color = ListBackground;
            Theme.Changed += OnThemeChanged;
            boxBg.raycastTarget = false;
            _scroll = KitScroll.Create(box, 0, 0, 0f, true, false);
            _content = _scroll.Content;
            _empty = KitText.Create(box, "", TextRole.Dim, true);
            _empty.Text.alignment = TextAnchor.MiddleCenter;
            Kit.Fill(_empty.Text.rectTransform, 30f, 0f, 30f, 0f);

            BuildTextureSaveRow(c);

            RectTransform hintHolder = Kit.Rect(c, "HintHolder");
            Kit.Layout(hintHolder.gameObject, -1f, 18f);
            KitText hint = KitText.Create(hintHolder, "Click a header to fold it  ·  click a property name to select it for Timeline  ·  drag a number's name or tag to scrub it", TextRole.Small, false);
            Kit.Fill(hint.Text.rectTransform);
            hint.Text.horizontalOverflow = HorizontalWrapMode.Wrap;
            hint.Text.verticalOverflow = VerticalWrapMode.Truncate;

            _window.Rect.gameObject.SetActive(false);
        }

        // Where imported textures go when the scene is saved (HS1LinkedTextures). Embedded is the default.
        private KitSegmented _textureSave;

        private void BuildTextureSaveRow(RectTransform parent)
        {
            RectTransform row = KitLayout.Row(parent, 8f);
            Kit.Layout(row.gameObject, -1f, 30f);
            KitText label = KitText.Create(row, "Imported textures on save", TextRole.Dim, false);
            label.Text.alignment = TextAnchor.MiddleLeft;
            Kit.Layout(label.gameObject, 170f, 30f);
            _textureSave = KitSegmented.Create(row, new[] { "Embedded", "Linked folder", "Shared in scene" }, HS1LinkedTextures.SaveMode, delegate(int i)
            {
                HS1LinkedTextures.SaveMode = i;
            });
            Kit.Layout(_textureSave.gameObject, 360f, 30f);
            KitTooltip.Attach(_textureSave.gameObject, "Embedded: textures are stored inside the scene file (works anywhere).\nLinked folder: the scene only stores a reference; the image is kept once in " + HS1LinkedTextures.DefaultFolder + ". Scenes stay small but only show those textures on a PC that has the files.\nShared in scene: each image is stored once in the scene file, even when several characters and items use it. Smaller scenes that still work anywhere, but older versions of Material Editor load them without those textures.");
            RectTransform spacer = Kit.Rect(row, "Spacer");
            spacer.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            KitButton pack = KitButton.Create(row, "Pack textures into scene", ButtonStyle.Secondary, delegate
            {
                string text = HS1LinkedTextures.Pack();
                if (_textureSave != null) _textureSave.Select(0, false);
                KitToast.Show("Pack textures", text, ToastKind.Info, 6f);
            });
            LayoutElement ple = pack.GetComponent<LayoutElement>();
            ple.preferredHeight = 28f;
            ple.minHeight = 28f;
            KitTooltip.Attach(pack.gameObject, "Before sharing a scene: switch back to Embedded so the next save stores every linked texture inside the scene.");
        }

        internal static Color ListBackground { get { return Kit.Shade(Theme.Surface, -0.18f); } }

        private void SetFilterText(string filter)
        {
            if (_filter.Text == filter) return;
            _settingFilter = true;
            try { _filter.Text = filter; }
            finally { _settingFilter = false; }
        }

        private void ExpandAll()
        {
            _collapsed.Clear();
            KitPopup.CloseAll();
            Flatten();
        }

        private void CollapseAll()
        {
            for (int i = 0; i < _rendererGroups.Count; i++) _collapsed.Add(_rendererGroups[i].Key);
            for (int i = 0; i < _orphanMaterials.Count; i++) _collapsed.Add(_orphanMaterials[i].Key);
            KitPopup.CloseAll();
            _content.anchoredPosition = Vector2.zero;
            Flatten();
        }

        // ------------------------------------------------------------------ grouping

        private void SetList(List<ItemInfo> items, GameObject go)
        {
            bool sameObject = go != null && go == _currentObject;
            if (!sameObject) _collapsed.Clear();
            _currentObject = go;
            _items.Clear();
            if (items != null) _items.AddRange(items);
            RebuildShaderOptions();
            Regroup(go);
            if (!sameObject && _rendererGroups.Count > CollapseRenderersAbove)
            {
                for (int i = 0; i < _rendererGroups.Count; i++) _collapsed.Add(_rendererGroups[i].Key);
            }
            if (!sameObject) _content.anchoredPosition = Vector2.zero;

            _empty.Value = go == null
                ? "Select one item or character in the workspace, then press the Material Editor button."
                : "Nothing matches the filter.";
            Flatten();
        }

        private void Regroup(GameObject go)
        {
            _rendererGroups.Clear();
            _orphanMaterials.Clear();
            _materialUsage.Clear();
            _materialsByName.Clear();

            // Split upstream's flat list: each header owns the rows up to the next header.
            Dictionary<string, Group> materials = new Dictionary<string, Group>();
            List<Group> materialOrder = new List<Group>();
            Dictionary<string, int> nameCount = new Dictionary<string, int>();
            Group current = null;
            for (int i = 0; i < _items.Count; i++)
            {
                ItemInfo it = _items[i];
                if (it.ItemType == ItemInfo.RowItemType.Renderer)
                {
                    string name = it.RendererName ?? "";
                    int n;
                    nameCount.TryGetValue(name, out n);
                    nameCount[name] = n + 1;
                    current = new Group { Header = it, Name = name, Key = "R:" + name + "#" + n };
                    _rendererGroups.Add(current);
                }
                else if (it.ItemType == ItemInfo.RowItemType.Material)
                {
                    string name = it.MaterialName ?? "";
                    current = new Group { Header = it, Name = name, Key = "M:" + name };
                    materials[name] = current;
                    materialOrder.Add(current);
                }
                else if (current != null)
                {
                    current.Rows.Add(it);
                }
            }

            // Which materials each listed renderer uses, via the same helpers PopulateList uses.
            Dictionary<string, List<Renderer>> renderersByName = new Dictionary<string, List<Renderer>>();
            if (go != null)
            {
                foreach (Renderer rend in MaterialAPI.GetRendererList(go))
                {
                    if (rend == null) continue;
                    string rn = rend.NameFormatted();
                    List<Renderer> list;
                    if (!renderersByName.TryGetValue(rn, out list)) renderersByName[rn] = list = new List<Renderer>();
                    list.Add(rend);
                    foreach (Material mat in MaterialAPI.GetMaterials(go, rend))
                    {
                        string mn = mat.NameFormatted();
                        if (!_materialsByName.ContainsKey(mn)) _materialsByName[mn] = mat;
                    }
                }
            }

            HashSet<string> attached = new HashSet<string>();
            Dictionary<string, int> occurrence = new Dictionary<string, int>();
            for (int g = 0; g < _rendererGroups.Count; g++)
            {
                Group rg = _rendererGroups[g];
                int occ;
                occurrence.TryGetValue(rg.Name, out occ);
                occurrence[rg.Name] = occ + 1;
                List<Renderer> same;
                if (!renderersByName.TryGetValue(rg.Name, out same) || occ >= same.Count) continue;
                HashSet<string> seen = new HashSet<string>();
                foreach (Material mat in MaterialAPI.GetMaterials(go, same[occ]))
                {
                    string mn = mat.NameFormatted();
                    Group mg;
                    if (!seen.Add(mn) || !materials.TryGetValue(mn, out mg)) continue;
                    rg.Materials.Add(mg);
                    attached.Add(mn);
                    int u;
                    _materialUsage.TryGetValue(mn, out u);
                    _materialUsage[mn] = u + 1;
                }
            }
            for (int i = 0; i < materialOrder.Count; i++)
            {
                if (!attached.Contains(materialOrder[i].Name)) _orphanMaterials.Add(materialOrder[i]);
            }
        }

        private void AddEntry(ItemInfo item, int depth, string key, int shared)
        {
            _entries.Add(new Entry { Item = item, Depth = depth, Key = key, Shared = shared });
        }

        // Visible entries from the groups and the collapsed set, then row positions.
        private void Flatten()
        {
            ReleaseAll();
            _entries.Clear();
            for (int g = 0; g < _rendererGroups.Count; g++)
            {
                Group rg = _rendererGroups[g];
                AddEntry(rg.Header, 0, rg.Key, 0);
                if (_collapsed.Contains(rg.Key)) continue;
                for (int r = 0; r < rg.Rows.Count; r++) AddEntry(rg.Rows[r], 1, null, 0);
                for (int m = 0; m < rg.Materials.Count; m++)
                {
                    Group mg = rg.Materials[m];
                    string key = rg.Key + "/" + mg.Key;
                    int usage;
                    _materialUsage.TryGetValue(mg.Name, out usage);
                    AddEntry(mg.Header, 1, key, usage);
                    if (_collapsed.Contains(key)) continue;
                    for (int r = 0; r < mg.Rows.Count; r++) AddEntry(mg.Rows[r], 2, null, 0);
                }
            }
            for (int g = 0; g < _orphanMaterials.Count; g++)
            {
                Group mg = _orphanMaterials[g];
                AddEntry(mg.Header, 0, mg.Key, 0);
                if (_collapsed.Contains(mg.Key)) continue;
                for (int r = 0; r < mg.Rows.Count; r++) AddEntry(mg.Rows[r], 1, null, 0);
            }

            _tops.Clear();
            _heights.Clear();
            float y = ListPad;
            for (int i = 0; i < _entries.Count; i++)
            {
                Entry e = _entries[i];
                bool header = IsHeader(e.Item.ItemType);
                if (header && e.Depth == 0 && i > 0) y += GroupGap;
                float h = header ? (e.Depth == 0 ? HeaderRowH : SubHeaderRowH)
                    : (e.Item.ItemType == ItemInfo.RowItemType.TextureProperty ? TextureRowH : PropertyRowH);
                _tops.Add(y);
                _heights.Add(h);
                y += h + RowGap;
            }
            _content.sizeDelta = new Vector2(0f, y + ListPad);
            float max = Mathf.Max(0f, _content.sizeDelta.y - _scroll.ViewportHeight);
            if (_content.anchoredPosition.y > max) _content.anchoredPosition = new Vector2(0f, max);

            bool none = _entries.Count == 0;
            if (_empty.gameObject.activeSelf != none) _empty.gameObject.SetActive(none);
            _lastY = float.NaN;
            UpdateVisible();
        }

        private static bool IsHeader(ItemInfo.RowItemType t)
        {
            return t == ItemInfo.RowItemType.Renderer || t == ItemInfo.RowItemType.Material;
        }

        private static void RebuildShaderOptions()
        {
            ShaderOptions.Clear();
            ShaderOptions.Add("Reset");
            foreach (var shader in MaterialEditorPluginBase.XMLShaderProperties)
            {
                if (shader.Key != "default" && KK_Plugins.MaterialEditor.MaterialEditorPlugin.IsShaderAvailable(shader.Key))
                    ShaderOptions.Add(shader.Key);
            }
        }

        // ------------------------------------------------------------------ virtualization

        private void LateUpdate()
        {
            if (_window == null || !_window.Visible) return;
            UpdateVisible();
            // Texture previews follow imports/resets (file dialog imports finish later).
            if (Time.unscaledTime >= _nextTextureCheck)
            {
                _nextTextureCheck = Time.unscaledTime + 0.5f;
                foreach (KitMERow row in _active.Values) row.Tick();
            }
        }

        private void UpdateVisible()
        {
            float y = _content.anchoredPosition.y;
            float viewH = _scroll.ViewportHeight;
            if (y == _lastY && viewH == _lastViewH) return;
            bool scrolled = !float.IsNaN(_lastY) && Mathf.Abs(y - _lastY) > 0.5f;
            _lastY = y;
            _lastViewH = viewH;
            if (scrolled) KitPopup.CloseAll(); // an open dropdown/picker would float away from its row

            float top = y - CullMargin, bottom = y + viewH + CullMargin;
            _release.Clear();
            foreach (KeyValuePair<int, KitMERow> kv in _active)
            {
                int i = kv.Key;
                if (i >= _entries.Count || _tops[i] + _heights[i] < top || _tops[i] > bottom) _release.Add(i);
            }
            for (int r = 0; r < _release.Count; r++) Release(_release[r]);

            for (int i = 0; i < _entries.Count; i++)
            {
                if (_tops[i] > bottom) break;
                if (_tops[i] + _heights[i] < top || _active.ContainsKey(i)) continue;
                Entry e = _entries[i];
                KitMERow row = Acquire(e.Item.ItemType);
                float indent = e.Depth * Indent;
                row.Rect.anchoredPosition = new Vector2(indent * 0.5f, -_tops[i]);
                row.Rect.sizeDelta = new Vector2(-2f * ListPad - 6f - indent, _heights[i]);
                row.Depth = e.Depth;
                row.GroupKey = e.Key;
                row.Shared = e.Shared;
                row.Bind(e.Item);
                _active[i] = row;
            }
        }

        private KitMERow Acquire(ItemInfo.RowItemType type)
        {
            Stack<KitMERow> stack;
            if (_pool.TryGetValue(type, out stack) && stack.Count > 0)
            {
                KitMERow row = stack.Pop();
                row.Rect.gameObject.SetActive(true);
                return row;
            }
            return KitMERow.Create(type, _content);
        }

        private void Release(int index)
        {
            KitMERow row;
            if (!_active.TryGetValue(index, out row)) return;
            _active.Remove(index);
            row.Unbind();
            row.Rect.gameObject.SetActive(false);
            Stack<KitMERow> stack;
            if (!_pool.TryGetValue(row.Type, out stack)) _pool[row.Type] = stack = new Stack<KitMERow>();
            stack.Push(row);
        }

        private Image _boxBg;

        // Rows take their colours from the theme when they're built and are then pooled, so a theme switch
        // left the open list in the old theme (dark rows on Candy Light, invisible names). Rebuild them.
        private void OnThemeChanged()
        {
            if (_boxBg == null) return;
            Kit.SetSprite(_boxBg, Sprites.Rounded(Theme.RadiusSmall));
            _boxBg.color = ListBackground;
            ReleaseAll();
            foreach (Stack<KitMERow> stack in _pool.Values)
                foreach (KitMERow row in stack) Destroy(row.Rect.gameObject);
            _pool.Clear();
            Flatten();
        }

        private void OnDestroy()
        {
            Theme.Changed -= OnThemeChanged;
        }

        private void ReleaseAll()
        {
            _release.Clear();
            foreach (int i in _active.Keys) _release.Add(i);
            for (int r = 0; r < _release.Count; r++) Release(_release[r]);
        }
    }
}
