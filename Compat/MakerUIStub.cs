namespace KK_Plugins.MaterialEditor
{
    // The HS1 build has no character-maker UI; upstream's controller only touches this when
    // MakerAPI.InsideAndLoaded, which is always false here.
    internal class MEMaker
    {
        public static MEMaker Instance { get { return null; } }
        public void UpdateUIAccessory() { }
        public static void ToggleButtonVisibility() { }
    }
}
