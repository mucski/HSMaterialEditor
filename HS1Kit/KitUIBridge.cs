using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HSKitGuard;
using MaterialEditorAPI;
using UnityEngine;
using UnityEngine.UI;

namespace HSMaterialEditor
{
    // Decides once whether the HSUIKit window replaces the upstream one, and routes the upstream
    // hooks to it. The kit window is used when HSUIKit.dll is loaded and UseKitUI is on.
    //
    // Every call that touches HSUIKit types is in KitCalls: Mono resolves a missing assembly when
    // it compiles the method that uses its types, so keeping those out of this class's own methods
    // lets the try/catch here fall back to the upstream window instead of breaking it.
    internal static class KitUIBridge
    {
        private static int _mode; // 0 undecided, 1 kit, 2 upstream
        private static bool _kitVersionOk = true;

        // Called from Plugin.OnApplicationStart (the only time KitGuard can add its banner). Skipped
        // when UseKitUI is off: the upstream window needs no kit, so there is nothing to warn about.
        public static void GuardCheck()
        {
            bool wanted = true;
            try { wanted = IllusionPlugin.ModPrefs.GetBool("HSMaterialEditor", "UseKitUI", true, true); }
            catch (Exception) { }
            if (wanted) _kitVersionOk = KitGuard.Check("HSMaterialEditor", "1.8.1");
        }

        public static bool Active
        {
            get
            {
                if (_mode == 0) Decide();
                return _mode == 1;
            }
        }

        private static void Decide()
        {
            _mode = 2;
            bool wanted = true;
            try { wanted = IllusionPlugin.ModPrefs.GetBool("HSMaterialEditor", "UseKitUI", true, true); }
            catch (Exception e) { Log.Write("KitUIBridge: reading UseKitUI failed: " + e.Message); }
            if (!wanted) { Log.Write("KitUIBridge: UseKitUI=False - upstream window."); return; }
            if (!_kitVersionOk) { Log.Write("KitUIBridge: HSUIKit.dll missing or too old - upstream window."); return; }
            if (!KitLoaded()) { Log.Write("KitUIBridge: HSUIKit.dll not loaded - upstream window."); return; }
            try
            {
                KitCalls.Probe();
                _mode = 1;
                Log.Write("KitUIBridge: using the HSUIKit window.");
            }
            catch (Exception e)
            {
                Log.Write("KitUIBridge: HSUIKit window unavailable (" + e.GetType().Name + ": " + e.Message + ") - upstream window.");
            }
        }

        private static bool KitLoaded()
        {
            foreach (System.Reflection.Assembly a in AppDomain.CurrentDomain.GetAssemblies())
            {
                try { if (a.GetName().Name == "HSUIKit") return true; } catch { }
            }
            return false;
        }

        private static void Fail(Exception e)
        {
            Log.Write("KitUIBridge: HSUIKit window failed, using the upstream window from now on: " + e);
            _mode = 2;
        }

        public static void BeginPopulate(string filter, GameObject go)
        {
            try { KitCalls.BeginPopulate(filter, go); }
            catch (Exception e) { Fail(e); }
        }

        public static void SetItems(List<ItemInfo> items, GameObject go)
        {
            try { KitCalls.SetItems(items, go); }
            catch (Exception e) { Fail(e); }
        }

        public static void Toast(string title, string text)
        {
            if (!Active) return;
            try { KitCalls.Toast(title, text); }
            catch (Exception e) { Log.Write("KitUIBridge: toast failed: " + e.Message); }
        }

        public static bool Visible
        {
            get
            {
                try { return KitCalls.Visible(); }
                catch (Exception e) { Fail(e); return false; }
            }
            set
            {
                try { KitCalls.SetVisible(value); }
                catch (Exception e) { Fail(e); }
            }
        }

        public static void SyncItemTypes(Dropdown stock)
        {
            if (!Active || stock == null) return;
            try { KitCalls.SyncItemTypes(stock); }
            catch (Exception e) { Fail(e); }
        }

        private static class KitCalls
        {
            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void Probe() { KitMEWindow.Probe(); }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void Toast(string title, string text) { HSUIKit.KitToast.Show(title, text, HSUIKit.ToastKind.Warning, 6f); }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void BeginPopulate(string filter, GameObject go) { KitMEWindow.BeginPopulate(filter, go); }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void SetItems(List<ItemInfo> items, GameObject go) { KitMEWindow.SetItems(items, go); }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static bool Visible() { return KitMEWindow.IsVisible; }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void SetVisible(bool v) { KitMEWindow.SetVisible(v); }

            [MethodImpl(MethodImplOptions.NoInlining)]
            public static void SyncItemTypes(Dropdown stock) { KitMEWindow.SyncItemTypes(stock); }
        }
    }
}
