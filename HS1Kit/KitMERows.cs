using System.Globalization;
using HSUIKit;
using MaterialEditorAPI;
using UnityEngine;
using UnityEngine.UI;

namespace HSMaterialEditor
{
    // Row views for the HSUIKit window, one class per ItemInfo row type. Views are pooled and
    // re-bound, so every Bind must fully overwrite what a previous item left behind. Edit semantics
    // follow upstream ListEntry: a value equal to the original calls the reset callback, anything
    // else the change callback; reset restores the original.
    internal abstract class KitMERow
    {
        public RectTransform Rect;
        public ItemInfo.RowItemType Type;
        public ItemInfo Item;
        // Set by the window before Bind: nesting depth, the header's group key, and for material
        // headers how many listed renderers use the material.
        public int Depth;
        public string GroupKey;
        public int Shared;

        public static KitMERow Create(ItemInfo.RowItemType type, RectTransform content)
        {
            KitMERow row;
            switch (type)
            {
                case ItemInfo.RowItemType.Renderer: row = new RendererHeaderRow(); break;
                case ItemInfo.RowItemType.Material: row = new MaterialHeaderRow(); break;
                case ItemInfo.RowItemType.RendererEnabled:
                case ItemInfo.RowItemType.RendererReceiveShadows:
                case ItemInfo.RowItemType.RendererUpdateWhenOffscreen:
                case ItemInfo.RowItemType.RendererRecalculateNormals:
                case ItemInfo.RowItemType.KeywordProperty: row = new ToggleRow(); break;
                case ItemInfo.RowItemType.RendererShadowCastingMode: row = new ShadowModeRow(); break;
                case ItemInfo.RowItemType.Shader: row = new ShaderRow(); break;
                case ItemInfo.RowItemType.ShaderRenderQueue: row = new RenderQueueRow(); break;
                case ItemInfo.RowItemType.TextureProperty: row = new TextureRow(); break;
                case ItemInfo.RowItemType.TextureOffsetScale: row = new OffsetScaleRow(); break;
                case ItemInfo.RowItemType.ColorProperty: row = new ColorRow(); break;
                default: row = new FloatRow(); break;
            }
            row.Type = type;
            row.Rect = Kit.Rect(content, "Row " + type);
            row.Rect.anchorMin = new Vector2(0f, 1f);
            row.Rect.anchorMax = new Vector2(1f, 1f);
            row.Rect.pivot = new Vector2(0.5f, 1f);
            row.Build();
            return row;
        }

        public void Bind(ItemInfo item)
        {
            Item = item;
            OnBind();
        }

        public void Unbind()
        {
            Item = null;
        }

        protected abstract void Build();
        protected abstract void OnBind();

        // Called about twice a second while the row is visible.
        public virtual void Tick() { }

        // ---- shared helpers ----

        protected static LayoutElement Size(Component c, float width, float height)
        {
            LayoutElement le = Kit.Layout(c.gameObject, width, height);
            return le;
        }

        protected static KitButton SmallButton(Transform parent, string label, ButtonStyle style, VoidHandler onClick, float width)
        {
            KitButton b = KitButton.Create(parent, label, style, onClick);
            LayoutElement le = b.GetComponent<LayoutElement>();
            le.preferredHeight = 28f;
            le.minHeight = 28f;
            if (width > 0f) { le.preferredWidth = width; le.minWidth = width; }
            return b;
        }

        protected static string F(float v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }

    // ---------------------------------------------------------------------- section headers

    internal abstract class HeaderRow : KitMERow
    {
        protected Text Kind, Name;
        protected RectTransform Buttons;
        private Image _bg, _bar, _chevron;
        private Text _badge;
        private RectTransform _badgeHolder;
        private bool _hover;

        protected override void Build()
        {
            _bg = Rect.gameObject.AddComponent<Image>();
            Kit.SetSprite(_bg, Sprites.Rounded(Theme.RadiusSmall));
            _bg.color = Theme.Surface;
            _bg.raycastTarget = false;
            HorizontalLayoutGroup h = Rect.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(16, 8, 0, 0);
            h.spacing = 8f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;

            _bar = Kit.Image(Rect, "Accent", Sprites.Pill(4f), Theme.Accent);
            Kit.IgnoreLayout(_bar.gameObject);
            Kit.Anchor(_bar.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(5f, 0f), new Vector2(4f, 22f));

            RectTransform chevHolder = Kit.Rect(Rect, "Chevron");
            Size(chevHolder, 16f, 30f);
            _chevron = Kit.Image(chevHolder, "Icon", Sprites.Chevron, Theme.TextDim);
            Kit.Anchor(_chevron.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(16f, 16f));

            RectTransform kindHolder = Kit.Rect(Rect, "KindHolder");
            Size(kindHolder, 78f, 30f);
            Kind = Kit.MakeText(kindHolder, "Kind", "", Theme.SmallSize, Theme.TextDim, TextAnchor.MiddleLeft);
            Kit.Fill(Kind.rectTransform);
            Kind.fontStyle = FontStyle.Bold;

            RectTransform nameHolder = Kit.Rect(Rect, "NameHolder");
            LayoutElement nle = Size(nameHolder, -1f, 30f);
            nle.flexibleWidth = 1f;
            nle.minWidth = 80f;
            Name = Kit.MakeText(nameHolder, "Name", "", Theme.FontSize, Theme.Text, TextAnchor.MiddleLeft);
            Kit.Fill(Name.rectTransform);
            Name.fontStyle = FontStyle.Bold;
            Name.horizontalOverflow = HorizontalWrapMode.Wrap;
            Name.verticalOverflow = VerticalWrapMode.Truncate;

            _badgeHolder = Kit.Rect(Rect, "Badge");
            Size(_badgeHolder, 96f, 22f);
            Image badgeBg = Kit.Image(_badgeHolder, "Bg", Sprites.Pill(22f), Kit.Alpha(Theme.Accent, 0.18f));
            Kit.Fill(badgeBg.rectTransform);
            _badge = Kit.MakeText(_badgeHolder, "Text", "", Theme.SmallSize, Theme.Accent, TextAnchor.MiddleCenter);
            Kit.Fill(_badge.rectTransform);
            KitTooltip.Attach(_badgeHolder.gameObject, "This material is used by several renderers in this list; editing it here edits all of them");
            _badgeHolder.gameObject.SetActive(false);

            BuildButtons(Rect);

            // The whole header folds its group; the buttons on it claim their own clicks.
            _bg.raycastTarget = true;
            KitHoverClick hc = KitHoverClick.On(Rect.gameObject);
            hc.OnClick = delegate { if (GroupKey != null) KitMEWindow.Toggle(GroupKey); };
            hc.OnEnter = delegate { _hover = true; _bg.color = BgColor(); };
            hc.OnExit = delegate { _hover = false; _bg.color = BgColor(); };
        }

        private Color BgColor()
        {
            Color c = Depth == 0 ? Theme.Surface : Kit.Shade(Theme.Surface, -0.06f);
            return _hover ? Kit.Shade(c, 0.05f) : c;
        }

        protected abstract void BuildButtons(RectTransform parent);

        protected void RefreshStyle()
        {
            _bg.color = BgColor();
            _bar.color = Depth == 0 ? Theme.Accent : Kit.Alpha(Theme.Accent, 0.5f);
            Kind.color = Theme.TextDim;
            Name.color = Theme.Text;
            Kind.font = Kit.Font;
            Name.font = Kit.Font;
            bool collapsed = KitMEWindow.IsCollapsed(GroupKey);
            _chevron.color = Theme.TextDim;
            _chevron.transform.localEulerAngles = new Vector3(0f, 0f, collapsed ? 90f : 0f);
            bool shared = Shared > 1;
            if (_badgeHolder.gameObject.activeSelf != shared) _badgeHolder.gameObject.SetActive(shared);
            if (shared) _badge.text = "shared ×" + Shared;
        }
    }

    internal sealed class RendererHeaderRow : HeaderRow
    {
        protected override void BuildButtons(RectTransform parent)
        {
            KitButton uv = SmallButton(parent, "UV map", ButtonStyle.Ghost, delegate { if (Item != null && Item.ExportUVOnClick != null) Item.ExportUVOnClick(); }, 86f);
            KitTooltip.Attach(uv.gameObject, "Export this renderer's UV map as a PNG");
            KitButton obj = SmallButton(parent, "Export .obj", ButtonStyle.Ghost, delegate { if (Item != null && Item.ExportObjOnClick != null) Item.ExportObjOnClick(); }, 104f);
            KitTooltip.Attach(obj.gameObject, "Export this renderer's mesh as an .obj file");
        }

        protected override void OnBind()
        {
            RefreshStyle();
            Kind.text = "RENDERER";
            Name.text = Item.RendererName ?? "";
        }
    }

    internal sealed class MaterialHeaderRow : HeaderRow
    {
        private KitButton _paste, _copyRemove;

        protected override void BuildButtons(RectTransform parent)
        {
            KitButton copy = SmallButton(parent, "Copy edits", ButtonStyle.Ghost, delegate { if (Item != null && Item.MaterialOnCopy != null) Item.MaterialOnCopy(); RefreshPaste(); }, 96f);
            KitTooltip.Attach(copy.gameObject, "Copy this material's edits so they can be pasted onto another material");
            _paste = SmallButton(parent, "Paste edits", ButtonStyle.Ghost, delegate { if (Item != null && Item.MaterialOnPaste != null) Item.MaterialOnPaste(); }, 96f);
            _copyRemove = SmallButton(parent, "Copy material", ButtonStyle.Secondary, delegate { if (Item != null && Item.MaterialOnCopyRemove != null) Item.MaterialOnCopyRemove(); }, 128f);
            KitTooltip.Attach(_copyRemove.gameObject, "Add a copy of this material to the renderer, or remove a copy made earlier");
        }

        private void RefreshPaste()
        {
            _paste.Interactable = !MaterialEditorPluginBase.CopyData.IsEmpty;
        }

        protected override void OnBind()
        {
            RefreshStyle();
            Kind.text = "MATERIAL";
            Name.text = Item.MaterialName ?? "";
            RefreshPaste();
            bool isCopy = Item.MaterialName != null && Item.MaterialName.Contains(MaterialAPI.MaterialCopyPostfix);
            _copyRemove.Label = isCopy ? "Remove material" : "Copy material";
            _copyRemove.Style = isCopy ? ButtonStyle.Danger : ButtonStyle.Secondary;
        }
    }

    // ---------------------------------------------------------------------- property rows

    internal abstract class PropertyRow : KitMERow
    {
        protected RectTransform Controls;
        protected RectTransform LabelHolder;
        private Image _hoverBg, _pill, _dot;
        private Text _label;
        private KitIconButton _reset;
        private bool _hover;

        protected override void Build()
        {
            _hoverBg = Rect.gameObject.AddComponent<Image>();
            Kit.SetSprite(_hoverBg, Sprites.Rounded(Mathf.Max(0, Theme.RadiusSmall - 2)));
            _hoverBg.color = Kit.Alpha(Theme.SurfaceHover, 0f);
            _hoverBg.raycastTarget = true;
            HorizontalLayoutGroup h = Rect.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.padding = new RectOffset(10, 8, 0, 0);
            h.spacing = 10f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;

            LabelHolder = Kit.Rect(Rect, "LabelHolder");
            Size(LabelHolder, 210f, 30f);
            _pill = Kit.Image(LabelHolder, "Selected", Sprites.Rounded(Mathf.Max(0, Theme.RadiusSmall - 2)), Color.clear);
            Kit.Fill(_pill.rectTransform, 0f, 3f, 0f, 3f);
            _dot = Kit.Image(LabelHolder, "Changed", Sprites.Circle, Theme.Accent);
            Kit.Anchor(_dot.rectTransform, new Vector2(0f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(8f, 0f), new Vector2(6f, 6f));
            _label = Kit.MakeText(LabelHolder, "Text", "", Theme.FontSize - 1, Theme.Text, TextAnchor.MiddleLeft);
            Kit.Fill(_label.rectTransform, 18f, 0f, 6f, 0f);
            _label.horizontalOverflow = HorizontalWrapMode.Wrap;
            _label.verticalOverflow = VerticalWrapMode.Truncate;
            Kit.HitArea(LabelHolder.gameObject);
            if (HS1Timeline.KitSupported(Type))
            {
                KitHoverClick lc = KitHoverClick.On(LabelHolder.gameObject);
                lc.OnClick = delegate { if (Item != null) HS1Timeline.KitSelect(Item); };
                KitTooltip.Attach(LabelHolder.gameObject, "Click to select this value for Timeline keyframes (click again to clear)");
            }

            Controls = Kit.Rect(Rect, "Controls");
            LayoutElement cle = Size(Controls, -1f, 30f);
            cle.flexibleWidth = 1f;
            cle.minWidth = 120f;
            HorizontalLayoutGroup ch = Controls.gameObject.AddComponent<HorizontalLayoutGroup>();
            ch.spacing = 8f;
            ch.childAlignment = TextAnchor.MiddleLeft;
            ch.childForceExpandWidth = false;
            ch.childForceExpandHeight = false;
            BuildControls(Controls);

            _reset = KitIconButton.Create(Rect, Sprites.Reset, 26f, false, delegate { if (Item != null) { DoReset(); RefreshState(true); } });
            KitTooltip.Attach(_reset.gameObject, "Reset to the original value");
            _reset.SetShown(false, false);

            KitHover hover = KitHover.On(Rect.gameObject);
            hover.OnEnter = delegate { _hover = true; Tween.Tint(_hoverBg, Kit.Alpha(Theme.SurfaceHover, 0.6f), 0.1f, Ease.OutQuad); };
            hover.OnExit = delegate { _hover = false; Tween.Tint(_hoverBg, Kit.Alpha(Theme.SurfaceHover, 0f), 0.18f, Ease.OutQuad); };
        }

        protected abstract void BuildControls(RectTransform controls);
        protected abstract void BindControls();
        protected abstract bool Changed { get; }
        protected abstract void DoReset();

        protected virtual string LabelText { get { return Item.LabelText ?? ""; } }

        protected override void OnBind()
        {
            if (_label.font != Kit.Font) _label.font = Kit.Font;
            _label.text = LabelText;
            Tween.Kill(_hoverBg, "color");
            _hoverBg.color = Kit.Alpha(Theme.SurfaceHover, _hover ? 0.6f : 0f);
            BindControls();
            RefreshState(false);
        }

        // Label colour/dot for "changed", pill for "selected for Timeline", reset button visibility.
        protected void RefreshState(bool animate)
        {
            if (Item == null) return;
            bool changed = Changed;
            bool selected = HS1Timeline.KitSupported(Type) && HS1Timeline.KitIsSelected(Item);
            if (_dot.gameObject.activeSelf != changed) _dot.gameObject.SetActive(changed);
            _label.color = selected ? Color.white : (changed ? Theme.Accent : Theme.Text);
            _label.fontStyle = selected || changed ? FontStyle.Bold : FontStyle.Normal;
            _pill.color = selected ? Kit.Alpha(Theme.Accent, 0.55f) : Color.clear;
            _reset.SetShown(changed, animate);
        }
    }

    // Enabled / Receive Shadows (ints 0/1 in upstream) and shader keywords (bools).
    internal sealed class ToggleRow : PropertyRow
    {
        private KitSwitch _switch;

        protected override void BuildControls(RectTransform controls)
        {
            _switch = KitSwitch.Create(controls, "", false, delegate(bool on) { if (Item != null) Apply(Item, on); });
            Size(_switch, 52f, 30f);
        }

        private bool Value(ItemInfo it)
        {
            switch (Type)
            {
                case ItemInfo.RowItemType.RendererEnabled: return it.RendererEnabled == 1;
                case ItemInfo.RowItemType.RendererReceiveShadows: return it.RendererReceiveShadows == 1;
                case ItemInfo.RowItemType.RendererUpdateWhenOffscreen: return it.RendererUpdateWhenOffscreen == 1;
                case ItemInfo.RowItemType.RendererRecalculateNormals: return it.RendererRecalculateNormals == 1;
                default: return it.KeywordValue;
            }
        }

        private bool Original(ItemInfo it)
        {
            switch (Type)
            {
                case ItemInfo.RowItemType.RendererEnabled: return it.RendererEnabledOriginal == 1;
                case ItemInfo.RowItemType.RendererReceiveShadows: return it.RendererReceiveShadowsOriginal == 1;
                case ItemInfo.RowItemType.RendererUpdateWhenOffscreen: return it.RendererUpdateWhenOffscreenOriginal == 1;
                case ItemInfo.RowItemType.RendererRecalculateNormals: return it.RendererRecalculateNormalsOriginal == 1;
                default: return it.KeywordValueOriginal;
            }
        }

        private void Apply(ItemInfo it, bool on)
        {
            int v = on ? 1 : 0;
            switch (Type)
            {
                case ItemInfo.RowItemType.RendererEnabled:
                    it.RendererEnabled = v;
                    if (it.RendererEnabled != it.RendererEnabledOriginal) it.RendererEnabledOnChange(v); else it.RendererEnabledOnReset();
                    break;
                case ItemInfo.RowItemType.RendererReceiveShadows:
                    it.RendererReceiveShadows = v;
                    if (it.RendererReceiveShadows != it.RendererReceiveShadowsOriginal) it.RendererReceiveShadowsOnChange(v); else it.RendererReceiveShadowsOnReset();
                    break;
                case ItemInfo.RowItemType.RendererUpdateWhenOffscreen:
                    it.RendererUpdateWhenOffscreen = v;
                    if (it.RendererUpdateWhenOffscreen != it.RendererUpdateWhenOffscreenOriginal) it.RendererUpdateWhenOffscreenOnChange(v); else it.RendererUpdateWhenOffscreenOnReset();
                    break;
                case ItemInfo.RowItemType.RendererRecalculateNormals:
                    it.RendererRecalculateNormals = v;
                    if (it.RendererRecalculateNormals != it.RendererRecalculateNormalsOriginal) it.RendererRecalculateNormalsOnChange(v); else it.RendererRecalculateNormalsOnReset();
                    break;
                default:
                    it.KeywordValue = on;
                    if (it.KeywordValue == it.KeywordValueOriginal) it.KeywordValueOnReset(); else it.KeywordValueOnChange(on);
                    break;
            }
            if (Item == it) RefreshState(true);
        }

        protected override void BindControls() { _switch.SetValue(Value(Item), false, false); }

        protected override bool Changed { get { return Value(Item) != Original(Item); } }

        protected override void DoReset()
        {
            bool orig = Original(Item);
            _switch.SetValue(orig, true, false);
            Apply(Item, orig);
        }
    }

    internal sealed class ShadowModeRow : PropertyRow
    {
        private KitSegmented _seg;

        protected override void BuildControls(RectTransform controls)
        {
            _seg = KitSegmented.Create(controls, new[] { "Off", "On", "Two Sided", "Shadows Only" }, 0, delegate(int i) { if (Item != null) Apply(Item, i); });
            LayoutElement le = Size(_seg, 380f, 30f);
            le.minWidth = 280f;
        }

        private void Apply(ItemInfo it, int v)
        {
            it.RendererShadowCastingMode = v;
            if (it.RendererShadowCastingMode != it.RendererShadowCastingModeOriginal) it.RendererShadowCastingModeOnChange(v);
            else it.RendererShadowCastingModeOnReset();
            if (Item == it) RefreshState(true);
        }

        protected override void BindControls()
        {
            _seg.Selected = Mathf.Clamp(Item.RendererShadowCastingMode, 0, 3);
            _seg.Snap();
        }

        protected override bool Changed { get { return Item.RendererShadowCastingMode != Item.RendererShadowCastingModeOriginal; } }

        protected override void DoReset()
        {
            _seg.Select(Mathf.Clamp(Item.RendererShadowCastingModeOriginal, 0, 3), false);
            Apply(Item, Item.RendererShadowCastingModeOriginal);
        }
    }

    internal sealed class ShaderRow : PropertyRow
    {
        private KitDropdown _dropdown;

        protected override void BuildControls(RectTransform controls)
        {
            _dropdown = KitDropdown.Create(controls, new[] { "Reset" }, 0, delegate(int i) { if (Item != null) Pick(Item, i); });
            LayoutElement le = Size(_dropdown, -1f, 30f);
            le.flexibleWidth = 1f;
            le.minWidth = 200f;
        }

        private void Pick(ItemInfo it, int index)
        {
            string selected = index > 0 && index < KitMEWindow.ShaderOptions.Count ? KitMEWindow.ShaderOptions[index] : null;
            if (string.IsNullOrEmpty(selected)) selected = it.ShaderNameOriginal;
            Apply(it, selected);
        }

        private void Apply(ItemInfo it, string shader)
        {
            it.ShaderName = shader;
            if (it.ShaderName != it.ShaderNameOriginal) it.ShaderNameOnChange(it.ShaderName);
            else it.ShaderNameOnReset();
            if (Item == it) { _dropdown.Caption = shader; RefreshState(true); }
        }

        protected override void BindControls()
        {
            int index = KitMEWindow.ShaderOptions.IndexOf(Item.ShaderName);
            _dropdown.SetOptions(KitMEWindow.ShaderOptions, index < 0 ? 0 : index);
            _dropdown.Caption = Item.ShaderName ?? "";
        }

        protected override bool Changed { get { return Item.ShaderName != Item.ShaderNameOriginal; } }

        protected override void DoReset() { Apply(Item, Item.ShaderNameOriginal); }
    }

    internal sealed class RenderQueueRow : PropertyRow
    {
        private KitNumberInput _number;

        protected override void BuildControls(RectTransform controls)
        {
            _number = KitNumberInput.Create(controls, 2000f, true, delegate(float v) { if (Item != null) Apply(Item, Mathf.RoundToInt(v)); });
            Size(_number, 110f, 30f);
            _number.Step = 0.25f;
            _number.AttachScrub(LabelHolder.gameObject, null, false);
        }

        private void Apply(ItemInfo it, int v)
        {
            it.ShaderRenderQueue = v;
            if (it.ShaderRenderQueue != it.ShaderRenderQueueOriginal) it.ShaderRenderQueueOnChange(v);
            else it.ShaderRenderQueueOnReset();
            if (Item == it) RefreshState(true);
        }

        protected override void BindControls() { _number.Value = Item.ShaderRenderQueue; }

        protected override bool Changed { get { return Item.ShaderRenderQueue != Item.ShaderRenderQueueOriginal; } }

        protected override void DoReset()
        {
            _number.Value = Item.ShaderRenderQueueOriginal;
            Item.ShaderRenderQueue = Item.ShaderRenderQueueOriginal;
            Item.ShaderRenderQueueOnReset();
        }
    }

    internal sealed class FloatRow : PropertyRow
    {
        private KitSlider _slider;
        private KitNumberInput _number;

        protected override void BuildControls(RectTransform controls)
        {
            _slider = KitSlider.Create(controls, null, 0f, 1f, 0f, false, delegate(float v)
            {
                if (Item == null) return;
                _number.SetValue(v, false);
                Apply(Item, v);
            });
            LayoutElement sle = _slider.transform.parent.GetComponent<LayoutElement>();
            sle.flexibleWidth = 1f;
            sle.minWidth = 100f;
            sle.preferredHeight = 28f;
            sle.minHeight = 28f;

            _number = KitNumberInput.Create(controls, 0f, false, delegate(float v)
            {
                if (Item == null) return;
                _slider.SetValue(v, true, false);
                Apply(Item, v);
            });
            Size(_number, 86f, 30f);
            _number.Format = "0.###";
            _number.AttachScrub(LabelHolder.gameObject, null, false);
        }

        private void Apply(ItemInfo it, float v)
        {
            it.FloatValue = v;
            if (it.FloatValue == it.FloatValueOriginal) it.FloatValueOnReset();
            else it.FloatValueOnChange(it.FloatValue);
            if (Item == it) RefreshState(true);
        }

        protected override void BindControls()
        {
            float min = Item.FloatValueSliderMin, max = Item.FloatValueSliderMax;
            _slider.SetRange(min, max);
            _slider.SetValue(Item.FloatValue, false, false);
            _number.Step = Mathf.Max(0.0005f, (max - min) / 400f);
            _number.Value = Item.FloatValue;
        }

        protected override bool Changed { get { return Item.FloatValue != Item.FloatValueOriginal; } }

        protected override void DoReset()
        {
            Item.FloatValue = Item.FloatValueOriginal;
            _slider.SetValue(Item.FloatValue, true, false);
            _number.Value = Item.FloatValue;
            Item.FloatValueOnReset();
        }
    }

    internal sealed class ColorRow : PropertyRow
    {
        private RectTransform _chip;
        private Image _chipColor;
        private readonly KitNumberInput[] _channels = new KitNumberInput[4];
        private static readonly string[] Names = { "R", "G", "B", "A" };
        private static readonly string[] Tints = { "#F0616D", "#3DD68C", "#5B8CFF", "#9AA0AE" };

        protected override void BuildControls(RectTransform controls)
        {
            _chip = Kit.Rect(controls, "Chip");
            Size(_chip, 44f, 26f);
            Image checker = Kit.Image(_chip, "Checker", Sprites.Checker(44, 26, 5), Color.white);
            Kit.Fill(checker.rectTransform);
            _chipColor = Kit.Image(_chip, "Color", Sprites.Rounded(5), Color.white);
            Kit.Fill(_chipColor.rectTransform);
            Image ol = Kit.Image(_chip, "Outline", Sprites.Outline(5, 1), Kit.Alpha(Color.white, 0.18f));
            Kit.Fill(ol.rectTransform);
            Kit.HitArea(_chip.gameObject);
            KitHoverClick hc = KitHoverClick.On(_chip.gameObject);
            hc.OnEnter = delegate { Tween.Scale(_chip, 1.08f, 0.18f, Ease.OutCubic); };
            hc.OnExit = delegate { Tween.Scale(_chip, 1f, 0.18f, Ease.OutCubic); };
            hc.OnClick = delegate { OpenPicker(); };
            KitTooltip.Attach(_chip.gameObject, "Open the color picker");

            for (int i = 0; i < 4; i++)
            {
                int channel = i;
                RectTransform cell = Kit.Rect(controls, "Cell " + Names[i]);
                LayoutElement cle = Size(cell, -1f, 30f);
                cle.flexibleWidth = 1f;
                cle.minWidth = 64f;
                RectTransform tag = Kit.Rect(cell, "Tag");
                tag.anchorMin = new Vector2(0f, 0f);
                tag.anchorMax = new Vector2(0f, 1f);
                tag.pivot = new Vector2(0f, 0.5f);
                tag.sizeDelta = new Vector2(20f, 0f);
                tag.anchoredPosition = Vector2.zero;
                Image tagBg = tag.gameObject.AddComponent<Image>();
                Kit.SetSprite(tagBg, Sprites.Rounded(Mathf.Min(Theme.RadiusSmall, 6)));
                tagBg.color = Kit.Alpha(Theme.Hex(Tints[i]), 0.85f);
                Text tagText = Kit.MakeText(tag, "Axis", Names[i], Theme.SmallSize, Color.white, TextAnchor.MiddleCenter);
                tagText.fontStyle = FontStyle.Bold;
                Kit.Fill(tagText.rectTransform);

                KitNumberInput n = KitNumberInput.Create(cell, 0f, false, delegate(float v)
                {
                    if (Item == null) return;
                    Color c = Item.ColorValue;
                    if (channel == 0) c.r = v; else if (channel == 1) c.g = v; else if (channel == 2) c.b = v; else c.a = v;
                    Apply(Item, c, false);
                });
                n.Step = 0.004f;
                n.Format = "0.###";
                Kit.Fill((RectTransform)n.transform, 22f, 0f, 0f, 0f);
                n.AttachScrub(tag.gameObject, null);
                _channels[i] = n;
            }
        }

        private void Apply(ItemInfo it, Color c, bool updateFields)
        {
            it.ColorValue = c;
            if (it.ColorValue == it.ColorValueOriginal) it.ColorValueOnReset();
            else it.ColorValueOnChange(it.ColorValue);
            if (Item != it) return;
            ShowColor(c, updateFields);
            RefreshState(true);
        }

        private void ShowColor(Color c, bool updateFields)
        {
            // The chip shows the color clamped to displayable range; the fields keep HDR values.
            float m = Mathf.Max(1f, Mathf.Max(c.r, Mathf.Max(c.g, c.b)));
            _chipColor.color = new Color(c.r / m, c.g / m, c.b / m, Mathf.Clamp01(c.a));
            if (!updateFields) return;
            _channels[0].Value = c.r;
            _channels[1].Value = c.g;
            _channels[2].Value = c.b;
            _channels[3].Value = c.a;
        }

        // HDR-safe: the picker works on the color divided by its brightest channel (when above 1)
        // and every result is multiplied back, so intensities above 1 survive picker edits.
        private void OpenPicker()
        {
            if (Item == null) return;
            ItemInfo it = Item;
            Color start = it.ColorValue;
            float scale = Mathf.Max(1f, Mathf.Max(start.r, Mathf.Max(start.g, start.b)));
            Color normalized = new Color(start.r / scale, start.g / scale, start.b / scale, Mathf.Clamp01(start.a));
            KitColorPicker.Open(_chip, normalized, true, delegate(Color picked)
            {
                Apply(it, new Color(picked.r * scale, picked.g * scale, picked.b * scale, picked.a), true);
            }, null);
        }

        protected override void BindControls() { ShowColor(Item.ColorValue, true); }

        protected override bool Changed { get { return Item.ColorValue != Item.ColorValueOriginal; } }

        protected override void DoReset()
        {
            Item.ColorValue = Item.ColorValueOriginal;
            ShowColor(Item.ColorValue, true);
            Item.ColorValueOnReset();
        }
    }

    internal sealed class OffsetScaleRow : PropertyRow
    {
        private KitVectorField _offset, _scale;

        protected override string LabelText { get { return "Offset / Scale"; } }

        protected override void BuildControls(RectTransform controls)
        {
            _offset = KitVectorField.Create(controls, "Offset", Vector3.zero, 0.004f, delegate(Vector3 v)
            {
                if (Item == null) return;
                ItemInfo it = Item;
                it.Offset = new Vector2(v.x, v.y);
                if (it.Offset == it.OffsetOriginal) it.OffsetOnReset(); else it.OffsetOnChange(it.Offset);
                RefreshState(true);
            }, 2, 46f);
            LayoutElement ole = Size(_offset, -1f, 30f);
            ole.flexibleWidth = 1f;
            ole.minWidth = 150f;
            _scale = KitVectorField.Create(controls, "Scale", Vector3.one, 0.004f, delegate(Vector3 v)
            {
                if (Item == null) return;
                ItemInfo it = Item;
                it.Scale = new Vector2(v.x, v.y);
                if (it.Scale == it.ScaleOriginal) it.ScaleOnReset(); else it.ScaleOnChange(it.Scale);
                RefreshState(true);
            }, 2, 40f);
            LayoutElement sle = Size(_scale, -1f, 30f);
            sle.flexibleWidth = 1f;
            sle.minWidth = 150f;
        }

        protected override void BindControls()
        {
            _offset.Value = new Vector3(Item.Offset.x, Item.Offset.y, 0f);
            _scale.Value = new Vector3(Item.Scale.x, Item.Scale.y, 0f);
        }

        protected override bool Changed { get { return Item.Offset != Item.OffsetOriginal || Item.Scale != Item.ScaleOriginal; } }

        protected override void DoReset()
        {
            Item.Offset = Item.OffsetOriginal;
            Item.Scale = Item.ScaleOriginal;
            BindControls();
            Item.OffsetOnReset();
            Item.ScaleOnReset();
        }
    }

    internal sealed class TextureRow : PropertyRow
    {
        private KitButton _export, _import, _remove;
        private KitImageButton _thumb;
        private Text _info;
        private Texture _shown;
        private bool _shownNone;

        protected override void BuildControls(RectTransform controls)
        {
            _thumb = KitImageButton.Create(controls, (Texture)null, new Vector2(54f, 54f), delegate
            {
                Texture t = CurrentTexture();
                if (t != null) KitMETexturePreview.Show(_thumb.Rect, t, LabelText, TextureInfo(t));
            });
            KitTooltip.Attach(_thumb.gameObject, "Click for a larger preview\nRight-click: Colour (sRGB) or Linear for an imported texture");
            KitContextMenu.Attach(_thumb.gameObject, BuildMenu);

            RectTransform infoHolder = Kit.Rect(controls, "Info");
            LayoutElement ile = Size(infoHolder, -1f, 54f);
            ile.flexibleWidth = 1f;
            ile.minWidth = 60f;
            _info = Kit.MakeText(infoHolder, "Text", "", Theme.SmallSize, Theme.TextDim, TextAnchor.MiddleLeft);
            Kit.Fill(_info.rectTransform);
            _info.horizontalOverflow = HorizontalWrapMode.Wrap;
            _info.verticalOverflow = VerticalWrapMode.Truncate;

            _export = SmallButton(controls, "Export", ButtonStyle.Secondary, delegate { if (Item != null && Item.TextureOnExport != null) Item.TextureOnExport(); }, 110f);
            KitTooltip.Attach(_export.gameObject, "Save this texture as a PNG and show it in Explorer");
            _import = SmallButton(controls, "Import…", ButtonStyle.Secondary, delegate
            {
                if (Item == null) return;
                ItemInfo it = Item;
                it.TextureChanged = true;
                it.TextureExists = true;
                it.TextureOnImport();
                if (Item == it) { RefreshExport(); RefreshState(true); }
            }, 110f);
            KitTooltip.Attach(_import.gameObject, "Replace this texture with an image file");
            _remove = SmallButton(controls, "Remove", ButtonStyle.Secondary, RemoveTexture, 90f);
            KitTooltip.Attach(_remove.gameObject, "Set this slot to no texture (Reset brings the original back)");
        }

        private void RemoveTexture() { RemoveTexture(Item); }

        private void RemoveTexture(ItemInfo it)
        {
            if (it == null || it.TextureOnRemove == null) return;
            it.TextureOnRemove();
            it.TextureChanged = true;
            it.TextureExists = false;
            if (Item == it) { RefreshExport(); RefreshState(true); Tick(); }
        }

        private KitMenu BuildMenu()
        {
            ItemInfo it = Item;
            bool? linear = it != null && it.TextureLinearGet != null ? it.TextureLinearGet() : null;
            var menu = new KitMenu();
            if (linear == null)
                menu.Item("Colour / Linear: import a texture first", null, null, false);
            else
            {
                menu.Item((linear.Value ? "     " : "•  ") + "Colour (sRGB)", delegate { SetLinear(it, false); });
                menu.Item((linear.Value ? "•  " : "     ") + "Linear (like RendererEditor)", delegate { SetLinear(it, true); });
            }
            menu.Item("Sampling (filter · aniso · wrap)…", delegate { ShowSampling(it); }, null, linear != null && it.TextureSamplingGet != null);
            menu.Separator();
            menu.Item("Remove texture", delegate { RemoveTexture(it); }, null, it != null && it.TextureOnRemove != null);
            return menu;
        }

        private static readonly string[] FilterOptions = { "Default", "Point", "Bilinear", "Trilinear" };
        private static readonly string[] WrapOptions = { "Default", "Repeat", "Clamp" };

        // Like RendererEditor's image properties; saved with the texture. -1 everywhere = as before.
        private void ShowSampling(ItemInfo it)
        {
            int[] cur = it != null && it.TextureSamplingGet != null ? it.TextureSamplingGet() : null;
            if (cur == null) return;
            int filter = cur[0], aniso = cur[1], wrap = cur[2];
            KitModal.Show("Texture sampling", LabelText + ": how the image is filtered on screen. Default leaves it as Material Editor always did.", delegate(RectTransform body)
            {
                SamplingLabel(body, "Filter");
                KitSegmented.Create(body, FilterOptions, filter + 1, delegate(int i) { filter = i - 1; });
                KitSlider.Create(body, "Anisotropic level (0 = default)", 0f, 16f, aniso < 0 ? 0f : aniso, true, delegate(float v) { aniso = v < 0.5f ? -1 : Mathf.RoundToInt(v); });
                SamplingLabel(body, "Wrap");
                KitSegmented.Create(body, WrapOptions, wrap + 1, delegate(int i) { wrap = i - 1; });
            }, new[] { "Cancel", "Apply" }, delegate(int button)
            {
                if (button != 1 || it.TextureSamplingSet == null) return;
                it.TextureSamplingSet(filter, aniso, wrap);
                if (Item == it) { _shown = null; Tick(); }
            }, false, 420f);
        }

        private static void SamplingLabel(RectTransform parent, string text)
        {
            KitText label = KitText.Create(parent, text, TextRole.Dim, false);
            label.Text.alignment = TextAnchor.MiddleLeft;
            Kit.Layout(label.gameObject, -1f, 20f);
        }

        private string SamplingSuffix()
        {
            int[] s = Item != null && Item.TextureSamplingGet != null ? Item.TextureSamplingGet() : null;
            if (s == null) return "";
            string r = "";
            if (s[0] >= 0) r += " · " + FilterOptions[s[0] + 1].ToLower();
            if (s[1] >= 0) r += " · aniso " + s[1];
            if (s[2] >= 0) r += " · " + WrapOptions[s[2] + 1].ToLower();
            return r;
        }

        private void SetLinear(ItemInfo it, bool linear)
        {
            if (it == null || it.TextureLinearSet == null) return;
            it.TextureLinearSet(linear);
            if (Item == it) { _shown = null; Tick(); }
        }

        private string LinearSuffix()
        {
            bool? linear = Item != null && Item.TextureLinearGet != null ? Item.TextureLinearGet() : null;
            return linear == true ? " · linear" : "";
        }

        private void RefreshExport()
        {
            _export.Interactable = Item.TextureExists;
            _export.Label = Item.TextureExists ? "Export" : "No texture";
        }

        // HS1Timeline.AnnotateItems filled in the row's material name; the property is its label.
        private Texture CurrentTexture()
        {
            if (Item == null) return null;
            Material m = KitMEWindow.FindMaterial(Item.HS1MaterialName);
            string prop = "_" + Item.LabelText;
            if (m == null || !m.HasProperty(prop)) return null;
            return m.GetTexture(prop);
        }

        internal static string TextureInfo(Texture t)
        {
            if (t == null) return "No texture";
            string kind = t is Cubemap ? "Cubemap" : (t is RenderTexture ? "RenderTexture" : null);
            Texture2D t2 = t as Texture2D;
            string fmt = t2 != null ? t2.format.ToString() + (t2.mipmapCount > 1 ? " · mips" : "") : kind ?? t.GetType().Name;
            return t.width + " × " + t.height + "\n" + fmt;
        }

        private void ShowTexture(Texture t)
        {
            _shown = t;
            // A cubemap can't be drawn by a RawImage; show its info only.
            if (t == null || t is Cubemap) { _thumb.SetNone(); _shownNone = true; }
            else { _thumb.SetImage(t, false); _shownNone = false; }
            _info.text = TextureInfo(t) + (t != null ? LinearSuffix() + SamplingSuffix() : "");
            _info.color = t == null ? Kit.Alpha(Theme.TextDim, 0.7f) : Theme.TextDim;
        }

        public override void Tick()
        {
            if (Item == null) return;
            Texture t = CurrentTexture();
            if (!ReferenceEquals(t, _shown)) ShowTexture(t);
        }

        protected override void BindControls()
        {
            RefreshExport();
            _shown = null;
            ShowTexture(CurrentTexture());
        }

        protected override bool Changed { get { return Item.TextureChanged; } }

        protected override void DoReset()
        {
            Item.TextureChanged = false;
            HS1TextureOriginals.LastResetRestored = false;
            Item.TextureOnReset();
            Tick();
            // Upstream's own notice goes to the log file only on HS1, so say it here.
            if (HS1TextureOriginals.LastResetRestored)
                KitToast.Show("Texture reset", "Original " + LabelText + " texture restored.", ToastKind.Success, 2.5f);
            else
                KitToast.Show("Texture reset", "Save and reload the scene (or reload the character) to see the original texture.", ToastKind.Info, 5f);
        }
    }

    // Large texture preview, opened from a texture row's thumbnail. Keeps the texture's aspect,
    // closes on any click outside or when the list scrolls.
    internal static class KitMETexturePreview
    {
        private const float MaxSide = 320f, Pad = 12f;

        private static RectTransform _panel, _blocker;
        private static readonly VoidHandler CloseHandler = Close;

        public static void Show(RectTransform anchor, Texture tex, string title, string info)
        {
            KitPopup.Open(CloseHandler);
            _blocker = KitPopup.CreateBlocker(Close);

            float aspect = tex.height > 0 ? tex.width / (float)tex.height : 1f;
            float w = aspect >= 1f ? MaxSide : MaxSide * aspect;
            float h = aspect >= 1f ? MaxSide / aspect : MaxSide;
            Vector2 size = new Vector2(Mathf.Max(w, 200f) + 2f * Pad, h + 2f * Pad + 44f);

            RectTransform panel = Kit.Rect(Kit.PopupLayer, "TexturePreview");
            _panel = panel;
            CanvasGroup g = panel.gameObject.AddComponent<CanvasGroup>();
            g.alpha = 0f;
            int blur = Mathf.Max(1, Theme.ShadowSize / 2);
            Image shadow = Kit.Image(panel, "Shadow", Sprites.Shadow(Theme.Radius, blur), new Color(0f, 0f, 0f, Theme.ShadowAlpha));
            Kit.Fill(shadow.rectTransform, -blur, -blur - 4f, -blur, -blur + 4f);
            Image bg = Kit.Image(panel, "Bg", Sprites.Rounded(Theme.Radius), Kit.Alpha(Theme.Surface, 1f), true);
            Kit.Fill(bg.rectTransform);

            RectTransform imgArea = Kit.Rect(panel, "Image");
            Kit.Anchor(imgArea, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -Pad), new Vector2(w, h));
            Image checker = Kit.Image(imgArea, "Checker", Sprites.Checker(Mathf.RoundToInt(w), Mathf.RoundToInt(h), 6), Color.white);
            Kit.Fill(checker.rectTransform);
            RectTransform rawRt = Kit.Rect(imgArea, "Texture");
            Kit.Fill(rawRt);
            RawImage raw = rawRt.gameObject.AddComponent<RawImage>();
            raw.texture = tex;
            raw.raycastTarget = false;

            Text t = Kit.MakeText(panel, "Title", title ?? "", Theme.FontSize, Theme.Text, TextAnchor.UpperLeft);
            t.fontStyle = FontStyle.Bold;
            Kit.Anchor(t.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(Pad, Pad + 22f), new Vector2(size.x - 2f * Pad, 20f));
            t.rectTransform.pivot = new Vector2(0f, 0f);
            Text i = Kit.MakeText(panel, "Info", (info ?? "").Replace("\n", "  \u00b7  "), Theme.SmallSize, Theme.TextDim, TextAnchor.UpperLeft);
            Kit.Anchor(i.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(Pad, Pad), new Vector2(size.x - 2f * Pad, 18f));
            i.rectTransform.pivot = new Vector2(0f, 0f);

            Image outline = Kit.Image(panel, "Outline", Sprites.Outline(Theme.Radius, 1), Theme.Border);
            Kit.Fill(outline.rectTransform);

            KitPopup.PlaceNear(panel, anchor, size, 8f);
            panel.localScale = new Vector3(0.92f, 0.92f, 1f);
            Tween.Fade(g, 1f, 0.16f, Ease.OutQuad);
            Tween.Scale(panel, 1f, 0.28f, Ease.OutBack);
        }

        public static void Close()
        {
            KitPopup.Forget(CloseHandler);
            if (_blocker != null) Object.Destroy(_blocker.gameObject);
            _blocker = null;
            if (_panel == null) return;
            RectTransform panel = _panel;
            _panel = null;
            CanvasGroup g = panel.GetComponent<CanvasGroup>();
            g.blocksRaycasts = false;
            Tween.Scale(panel, 0.95f, 0.12f, Ease.InQuad);
            Tween.Fade(g, 0f, 0.12f, Ease.InQuad, delegate { if (panel != null) Object.Destroy(panel.gameObject); });
        }
    }
}
