using System;
using System.Collections.Generic;
using System.Reflection;
using System.Xml;
using ExtensibleSaveFormat;
using Harmony;
using Studio;
using UnityEngine;

// Stand-in for KKAPI's per-character controller (KKAPI.Chara), driven by Harmony hooks on HS1's
// CharInfo lifecycle and by HSExtSave's card/clothes handlers. Maps KKAPI's events like this:
//   OnReload(maintainState: false)   CharFemale/CharMale.Load (character added or scene loaded),
//                                    CharInfo.Reload after Studio's "Change character"
//   OnCoordinateBeingLoaded          CharInfo.Reload after Studio's clothes-file load
//   OnReload(maintainState: true)    any other CharInfo.Reload (clothes/hair rebuilt)
//   OnCardBeingSaved                 HSExtSave character write (main game only), and Studio
//                                    scene save (see WriteSceneCharacters)
//   OnCoordinateBeingSaved           HSExtSave clothes write (main game only)

namespace KKAPI
{
    public enum GameMode { Unknown, Maker, Studio, MainGame }
}

namespace KKAPI.Maker
{
    // HS1 build is Studio-only; upstream's maker branches check these and bail out.
    public static class MakerAPI
    {
        public static bool InsideAndLoaded { get { return false; } }
        public static bool InsideMaker { get { return false; } }
        public static CharInfo GetCharacterControl() { return null; }
        // null = "not loading in maker" -> upstream takes its full-reload path.
        public static CharacterLoadFlags GetCharacterLoadFlags() { return null; }
        public static CoordinateLoadFlags GetCoordinateLoadFlags() { return null; }
    }

    public class CharacterLoadFlags { public bool Clothes, Face, Body, Hair, Parameters; }
    public class CoordinateLoadFlags { public bool Clothes, Accessories; }

    public class AccessorySlotEventArgs : EventArgs
    {
        public int SlotIndex;
    }

    public class AccessoryTransferEventArgs : EventArgs
    {
        public int SourceSlotIndex;
        public int DestinationSlotIndex;
    }
}

namespace KKAPI.Chara
{
    public abstract class CharaCustomFunctionController : MonoBehaviour
    {
        public CharInfo ChaControl { get; private set; }
        public CharFile ChaFileControl { get { return ChaControl != null ? ChaControl.chaFile : null; } }

        protected virtual void Awake()
        {
            ChaControl = GetComponent<CharInfo>();
        }

        protected virtual void Update() { }
        protected virtual void OnDestroy() { }

        protected abstract void OnCardBeingSaved(GameMode currentGameMode);
        protected abstract void OnReload(GameMode currentGameMode, bool maintainState);
        protected virtual void OnCoordinateBeingSaved(CharFileInfoClothes coordinate) { }
        protected virtual void OnCoordinateBeingLoaded(CharFileInfoClothes coordinate, bool maintainState) { }

        protected PluginData GetExtendedData()
        {
            return ChaFileControl != null ? CharacterApi.GetCardData(ChaFileControl) : null;
        }

        protected void SetExtendedData(PluginData data)
        {
            if (ChaFileControl != null) CharacterApi.SetCardData(ChaFileControl, data);
        }

        protected PluginData GetCoordinateExtendedData(CharFileInfoClothes coordinate)
        {
            return CharacterApi.GetClothesData(coordinate);
        }

        protected void SetCoordinateExtendedData(CharFileInfoClothes coordinate, PluginData data)
        {
            CharacterApi.SetClothesData(coordinate, data);
        }

        internal void RaiseCardBeingSaved() { OnCardBeingSaved(GameMode.Studio); }
        internal void RaiseReload(bool maintainState) { OnReload(GameMode.Studio, maintainState); }
        internal void RaiseCoordinateBeingSaved(CharFileInfoClothes c) { OnCoordinateBeingSaved(c); }
        internal void RaiseCoordinateBeingLoaded(CharFileInfoClothes c) { OnCoordinateBeingLoaded(c, false); }
    }

    public static class CharacterApi
    {
        // Separate from the scene handler's name: HSExtSave keys handlers by name.
        private const string HandlerName = "HSMaterialEditorChara";
        private static Type _controllerType;

        // Extended data by the file object it belongs to; replaced whenever the same CharFile or
        // clothes object is read again.
        private static readonly Dictionary<CharFile, PluginData> CardData = new Dictionary<CharFile, PluginData>();
        private static readonly Dictionary<CharFileInfoClothes, PluginData> ClothesData = new Dictionary<CharFileInfoClothes, PluginData>();

        private enum PendingReload { None, NewCard, NewClothes }
        private static readonly Dictionary<CharInfo, PendingReload> Pending = new Dictionary<CharInfo, PendingReload>();

        public static void RegisterExtraBehaviour<T>(string extendedDataId) where T : CharaCustomFunctionController
        {
            _controllerType = typeof(T);

            bool registered = HSExtSave.HSExtSave.RegisterHandler(HandlerName, OnCharRead, OnCharWrite, null, null, null, OnClothesRead, OnClothesWrite);
            HSMaterialEditor.Log.Write("CharacterApi: HSExtSave.RegisterHandler -> " + registered);

            HarmonyInstance h = HarmonyInstance.Create("hsmaterialeditor.charaapi");
            Patch(h, typeof(CharFemale).GetMethod("Load", new[] { typeof(bool) }), null, "LoadPostfix");
            Patch(h, typeof(CharMale).GetMethod("Load", new[] { typeof(bool) }), null, "LoadPostfix");
            Patch(h, typeof(CharFemale).GetMethod("Reload", new[] { typeof(bool), typeof(bool), typeof(bool) }), null, "ReloadPostfix");
            Patch(h, typeof(CharMale).GetMethod("Reload", new[] { typeof(bool), typeof(bool), typeof(bool) }), null, "ReloadPostfix");
            Patch(h, typeof(OCIChar).GetMethod("ChangeChara", new[] { typeof(string) }), "ChangeCharaPrefix", null);
            Patch(h, typeof(OCIChar).GetMethod("LoadClothesFile", new[] { typeof(string) }), "LoadClothesFilePrefix", null);
        }

        public static T GetController<T>(CharInfo chara) where T : CharaCustomFunctionController
        {
            if (chara == null) return null;
            var c = chara.GetComponent<T>();
            if (c == null && _controllerType != null && typeof(T).IsAssignableFrom(_controllerType))
                c = (T)chara.gameObject.AddComponent(_controllerType);
            return c;
        }

        public static IEnumerable<CharaCustomFunctionController> AllControllers()
        {
            if (_controllerType == null) yield break;
            foreach (UnityEngine.Object o in UnityEngine.Object.FindObjectsOfType(_controllerType))
                yield return (CharaCustomFunctionController)o;
        }

        private static CharaCustomFunctionController Ensure(CharInfo chara)
        {
            return GetController<CharaCustomFunctionController>(chara);
        }

        private static void Patch(HarmonyInstance h, MethodInfo target, string prefix, string postfix)
        {
            if (target == null)
            {
                HSMaterialEditor.Log.Write("CharacterApi: patch target missing for " + (prefix ?? postfix));
                return;
            }
            h.Patch(target,
                prefix == null ? null : new HarmonyMethod(typeof(CharacterApi).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)),
                postfix == null ? null : new HarmonyMethod(typeof(CharacterApi).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        // ---- extended data storage ------------------------------------------------------------

        internal static PluginData GetCardData(CharFile file) { PluginData d; return file != null && CardData.TryGetValue(file, out d) ? d : null; }
        internal static void SetCardData(CharFile file, PluginData d) { if (d == null) CardData.Remove(file); else CardData[file] = d; }
        internal static PluginData GetClothesData(CharFileInfoClothes c) { PluginData d; return c != null && ClothesData.TryGetValue(c, out d) ? d : null; }
        internal static void SetClothesData(CharFileInfoClothes c, PluginData d) { if (c == null) return; if (d == null) ClothesData.Remove(c); else ClothesData[c] = d; }

        private static void OnCharRead(CharFile charFile, XmlNode node)
        {
            SetCardData(charFile, PluginDataXml.Read(node));
        }

        private static void OnCharWrite(CharFile charFile, XmlTextWriter writer)
        {
            try
            {
                foreach (CharaCustomFunctionController c in AllControllers())
                {
                    if (c.ChaFileControl != charFile) continue;
                    c.RaiseCardBeingSaved();
                    break;
                }
                PluginDataXml.Write(writer, GetCardData(charFile));
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("CharacterApi: card write EXCEPTION: " + e); }
        }

        private static void OnClothesRead(CharFileInfoClothes clothes, XmlNode node)
        {
            SetClothesData(clothes, PluginDataXml.Read(node));
        }

        private static void OnClothesWrite(CharFileInfoClothes clothes, XmlTextWriter writer)
        {
            try
            {
                foreach (CharaCustomFunctionController c in AllControllers())
                {
                    if (c.ChaControl == null || c.ChaControl.clothesInfo != clothes) continue;
                    c.RaiseCoordinateBeingSaved(clothes);
                    break;
                }
                PluginDataXml.Write(writer, GetClothesData(clothes));
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("CharacterApi: clothes write EXCEPTION: " + e); }
        }

        // ---- Studio scenes -------------------------------------------------------------------
        // HSExtSave's character/clothes write hooks are main-game only (Prepare() checks Binary.Game),
        // so in Studio NEO a character's data never gets embedded in the scene. Store it in the
        // scene's own Material Editor block instead, keyed by the character's scene ID.

        internal static void WriteSceneCharacters(XmlTextWriter writer)
        {
            // Characters written into a scene may link their textures (HS1LinkedTextures); card saves never do.
            HSMaterialEditor.HS1LinkedTextures.SceneSaveActive = true;
            try { WriteSceneCharactersCore(writer); }
            finally { HSMaterialEditor.HS1LinkedTextures.SceneSaveActive = false; }
        }

        private static void WriteSceneCharactersCore(XmlTextWriter writer)
        {
            foreach (KeyValuePair<int, ObjectCtrlInfo> kv in Singleton<global::Studio.Studio>.Instance.dicObjectCtrl)
            {
                OCIChar oci = kv.Value as OCIChar;
                if (oci == null || oci.charInfo == null) continue;
                CharaCustomFunctionController c = oci.charInfo.GetComponent<CharaCustomFunctionController>();
                if (c == null) continue;
                c.RaiseCardBeingSaved();
                PluginData data = GetCardData(oci.charInfo.chaFile);
                if (data == null) continue;
                writer.WriteStartElement("character");
                writer.WriteAttributeString("id", kv.Key.ToString());
                PluginDataXml.Write(writer, data);
                writer.WriteEndElement();
                // Shared texture saving left references to the scene's image pool in the kept data;
                // store it self-contained again for anything that reads it after the save.
                if (HSMaterialEditor.HS1LinkedTextures.SaveMode == 2)
                {
                    HSMaterialEditor.HS1LinkedTextures.SceneSaveActive = false;
                    try { c.RaiseCardBeingSaved(); }
                    finally { HSMaterialEditor.HS1LinkedTextures.SceneSaveActive = true; }
                }
            }
        }

        // keyMap: scene ID as saved in the file -> the object it became (same ID on load, a new
        // one on import).
        internal static void ReadSceneCharacters(XmlNode node, IDictionary<int, ObjectCtrlInfo> keyMap)
        {
            if (node == null) return;
            foreach (XmlNode child in node.ChildNodes)
            {
                if (child.Name != "character" || child.Attributes == null || child.Attributes["id"] == null) continue;
                int id;
                ObjectCtrlInfo oci;
                if (!int.TryParse(child.Attributes["id"].Value, out id) || !keyMap.TryGetValue(id, out oci)) continue;
                OCIChar chara = oci as OCIChar;
                if (chara == null || chara.charInfo == null) continue;
                SetCardData(chara.charInfo.chaFile, PluginDataXml.Read(child));
                Ensure(chara.charInfo).RaiseReload(false);
            }
        }

        // Duplicating a character re-reads it from a byte copy with no extended data; copy it over.
        internal static void CopyDuplicatedCharacters(IDictionary<int, ObjectCtrlInfo> oldKeyToCopy)
        {
            Dictionary<int, ObjectCtrlInfo> all = Singleton<global::Studio.Studio>.Instance.dicObjectCtrl;
            foreach (KeyValuePair<int, ObjectCtrlInfo> kv in oldKeyToCopy)
            {
                OCIChar copy = kv.Value as OCIChar;
                ObjectCtrlInfo sourceOci;
                if (copy == null || !all.TryGetValue(kv.Key, out sourceOci)) continue;
                OCIChar source = sourceOci as OCIChar;
                if (source == null || source == copy || source.charInfo == null) continue;
                CharaCustomFunctionController c = source.charInfo.GetComponent<CharaCustomFunctionController>();
                if (c == null) continue;
                c.RaiseCardBeingSaved();
                SetCardData(copy.charInfo.chaFile, GetCardData(source.charInfo.chaFile));
                Ensure(copy.charInfo).RaiseReload(false);
            }
        }

        // ---- lifecycle hooks ------------------------------------------------------------------

        private static void LoadPostfix(CharInfo __instance)
        {
            try { Ensure(__instance).RaiseReload(false); }
            catch (Exception e) { HSMaterialEditor.Log.Write("CharacterApi: Load postfix EXCEPTION: " + e); }
        }

        private static void ChangeCharaPrefix(OCIChar __instance) { if (__instance.charInfo != null) Pending[__instance.charInfo] = PendingReload.NewCard; }
        private static void LoadClothesFilePrefix(OCIChar __instance) { if (__instance.charInfo != null) Pending[__instance.charInfo] = PendingReload.NewClothes; }

        private static void ReloadPostfix(CharInfo __instance)
        {
            try
            {
                PendingReload pending;
                if (!Pending.TryGetValue(__instance, out pending)) pending = PendingReload.None;
                Pending.Remove(__instance);

                CharaCustomFunctionController c = Ensure(__instance);
                if (pending == PendingReload.NewCard) c.RaiseReload(false);
                else if (pending == PendingReload.NewClothes) c.RaiseCoordinateBeingLoaded(__instance.clothesInfo);
                else c.RaiseReload(true);
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("CharacterApi: Reload postfix EXCEPTION: " + e); }
        }
    }

    // PluginData <-> HSExtSave XML, same format the scene controller uses.
    internal static class PluginDataXml
    {
        public static PluginData Read(XmlNode node)
        {
            if (node == null) return null;
            var data = new PluginData();
            XmlAttribute v = node.Attributes != null ? node.Attributes["version"] : null;
            if (v != null) int.TryParse(v.Value, out data.version);
            foreach (XmlNode c in node.ChildNodes)
            {
                if (c.Name != "entry" || c.Attributes == null || c.Attributes["key"] == null) continue;
                data.data[c.Attributes["key"].Value] = Convert.FromBase64String(c.InnerText);
            }
            return data.data.Count > 0 ? data : null;
        }

        public static void Write(XmlTextWriter writer, PluginData data)
        {
            if (data == null) return;
            writer.WriteAttributeString("version", data.version.ToString());
            foreach (KeyValuePair<string, object> kv in data.data)
            {
                byte[] bytes = kv.Value as byte[];
                if (bytes == null) continue; // upstream only stores byte[] blobs (null = empty list)
                writer.WriteStartElement("entry");
                writer.WriteAttributeString("key", kv.Key);
                writer.WriteString(Convert.ToBase64String(bytes));
                writer.WriteEndElement();
            }
        }
    }
}
