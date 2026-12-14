using System;
using BepInEx.Bootstrap;
using IllusionPlugin;
using KK_Plugins.MaterialEditor;
using UnityEngine;

namespace HSMaterialEditor
{
    // HS1 port of Material Editor (DeathWeasel / IllusionMods KK_Plugins, GPL-3.0,
    // https://github.com/IllusionMods/KK_Plugins), based on release v241 (Material Editor 3.1.24).
    // Upstream source lives under Upstream\ with HS1 changes marked "HS1"; Compat\ stands in for
    // BepInEx, KKAPI, ExtensibleSaveFormat and MessagePack, which HS1 doesn't have.
    public class Plugin : IEnhancedPlugin
    {
        public string Name { get { return "HSMaterialEditor"; } }
        public string Version { get { return "0.4.0"; } }
        public string[] Filter { get { return new[] { "StudioNEO_64", "StudioNEO_32" }; } }

        private MEStudio _studio;

        public void OnApplicationStart()
        {
            KitUIBridge.GuardCheck();
            try
            {
                // Same components BepInEx would create: the core plugin, then the Studio UI.
                GameObject host = Chainloader.ManagerObject;
                host.AddComponent<MaterialEditorPlugin>();
                _studio = host.AddComponent<MEStudio>();
                Log.Write("Plugin.OnApplicationStart - installed.");
            }
            catch (Exception ex)
            {
                // IPA swallows exceptions out of OnApplicationStart invisibly - log ourselves.
                Log.Write("OnApplicationStart: exception during install: " + ex);
            }
        }

        public void OnLevelWasInitialized(int level)
        {
            if (Application.loadedLevelName != "Studio" || _studio == null) return;
            try
            {
                _studio.HS1InitUI("Studio");
                HS1Timeline.Register();
                Log.Write("Studio UI initialized.");
            }
            catch (Exception ex)
            {
                Log.Write("OnLevelWasInitialized: exception initializing Studio UI: " + ex);
            }
        }

        public void OnApplicationQuit() { }
        public void OnLevelWasLoaded(int level) { }
        public void OnFixedUpdate() { }
        public void OnLateUpdate() { }
        public void OnUpdate()
        {
            try { HS1ShaderPacks.Tick(); }
            catch (Exception ex) { Log.Write("OnUpdate: " + ex); }
            try { HS1AnimatedTextures.Tick(); }
            catch (Exception ex) { Log.Write("OnUpdate animated textures: " + ex); }
        }
    }
}
