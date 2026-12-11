using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Xml;
using Harmony;
using Studio;
using UnityEngine;

// Stand-ins for the KKAPI / ExtensibleSaveFormat pieces upstream Material Editor's Studio layer
// uses. The scene controller events are driven by Harmony hooks on HS1's own Studio methods,
// and the scene data is stored through HSExtSave (Joan6694), HS1's equivalent of ExtSave.

namespace KKAPI
{
    public static class KoikatuAPI
    {
        public const string GUID = "marco.kkapi";
        public const string VersionConst = "1.0";
        public static GameMode GetCurrentGameMode() { return GameMode.Studio; }
    }
}

namespace KKAPI.Maker
{
    // Upstream imports this namespace; nothing in the Studio build uses it.
    internal static class MakerNamespacePlaceholder { }
}

namespace KKAPI.Utilities
{
    public class ReadOnlyDictionary<TKey, TValue> : IEnumerable<KeyValuePair<TKey, TValue>>
    {
        private readonly IDictionary<TKey, TValue> _dict;
        public ReadOnlyDictionary(IDictionary<TKey, TValue> dict) { _dict = dict; }

        public TValue this[TKey key] { get { return _dict[key]; } }
        public int Count { get { return _dict.Count; } }
        public ICollection<TKey> Keys { get { return _dict.Keys; } }
        public ICollection<TValue> Values { get { return _dict.Values; } }
        public bool ContainsKey(TKey key) { return _dict.ContainsKey(key); }
        public bool TryGetValue(TKey key, out TValue value) { return _dict.TryGetValue(key, out value); }
        public IEnumerator<KeyValuePair<TKey, TValue>> GetEnumerator() { return _dict.GetEnumerator(); }
        IEnumerator IEnumerable.GetEnumerator() { return _dict.GetEnumerator(); }
    }
}

namespace KKAPI.Studio
{
    public static class StudioAPI
    {
        public static bool InsideStudio { get { return true; } }
    }

    public static class StudioObjectExtensions
    {
        public static int GetSceneId(this ObjectCtrlInfo obj)
        {
            return obj.objectInfo.dicKey;
        }

        public static CharInfo GetChaControl(this OCIChar ociChar)
        {
            return ociChar.charInfo;
        }
    }
}

namespace ExtensibleSaveFormat
{
    public class PluginData
    {
        public int version;
        public Dictionary<string, object> data = new Dictionary<string, object>();
    }
}

namespace KKAPI.Studio.SaveLoad
{
    using ExtensibleSaveFormat;
    using KKAPI.Utilities;

    public enum SceneOperationKind { Load, Import, Clear }

    public abstract class SceneCustomFunctionController : MonoBehaviour
    {
        private PluginData _data;

        protected PluginData GetExtendedData() { return _data; }
        protected void SetExtendedData(PluginData data) { _data = data; }

        protected abstract void OnSceneSave();
        protected abstract void OnSceneLoad(SceneOperationKind operation, ReadOnlyDictionary<int, ObjectCtrlInfo> loadedItems);
        protected virtual void OnObjectsCopied(ReadOnlyDictionary<int, ObjectCtrlInfo> copiedItems) { }
        protected virtual void OnObjectDeleted(ObjectCtrlInfo objectCtrlInfo) { }
        protected virtual void OnObjectVisibilityToggled(ObjectCtrlInfo objectCtrlInfo, bool visible) { }
        protected virtual void OnObjectsSelected(List<ObjectCtrlInfo> objectCtrlInfo) { }

        // Entry points for StudioSaveLoadApi's hooks (the events above stay protected so the
        // upstream overrides compile unchanged).
        internal void SetDataForLoad(PluginData data) { _data = data; }
        internal PluginData TakeDataForSave() { _data = null; OnSceneSave(); return _data; }
        internal void RaiseSceneLoad(SceneOperationKind op, ReadOnlyDictionary<int, ObjectCtrlInfo> items) { OnSceneLoad(op, items); }
        internal void RaiseObjectsCopied(ReadOnlyDictionary<int, ObjectCtrlInfo> items) { OnObjectsCopied(items); }
        internal void RaiseObjectDeleted(ObjectCtrlInfo oci) { OnObjectDeleted(oci); }
        internal void RaiseVisibilityToggled(ObjectCtrlInfo oci, bool visible) { OnObjectVisibilityToggled(oci, visible); }
        internal void RaiseObjectsSelected(List<ObjectCtrlInfo> ocis) { OnObjectsSelected(ocis); }
    }

    public static class StudioSaveLoadApi
    {
        private const string HandlerName = "HSMaterialEditor";

        private static SceneCustomFunctionController _controller;
        private static GameObject _host;
        private static XmlNode _loadNode;
        private static XmlNode _importNode;
        private static bool _inLoad;
        // ObjectInfo -> the dicKey it had in the file being imported/duplicated (HS1 discards it).
        private static readonly Dictionary<ObjectInfo, int> _importOldKeys = new Dictionary<ObjectInfo, int>();
        private static bool _capturingImport;

        public static T RegisterExtraBehaviour<T>(string extendedDataId) where T : SceneCustomFunctionController
        {
            if (_host == null)
                _host = BepInEx.Bootstrap.Chainloader.ManagerObject;
            T controller = _host.AddComponent<T>();
            _controller = controller;
            InstallHooks();
            return controller;
        }

        public static T GetController<T>() where T : SceneCustomFunctionController
        {
            return _controller as T;
        }

        private static bool _hooksInstalled;

        private static void InstallHooks()
        {
            if (_hooksInstalled) return;
            _hooksInstalled = true;

            bool registered = HSExtSave.HSExtSave.RegisterHandler(HandlerName, null, null, OnExtLoad, OnExtImport, OnExtWrite, null, null);
            HSMaterialEditor.Log.Write("StudioSaveLoadApi: HSExtSave.RegisterHandler -> " + registered);

            HarmonyInstance h = HarmonyInstance.Create("hsmaterialeditor.sceneapi");
            Type t = typeof(StudioSaveLoadApi);
            Type studio = typeof(global::Studio.Studio);
            Patch(h, studio.GetMethod("LoadScene"), "LoadScenePrefix", "LoadScenePostfix");
            Patch(h, studio.GetMethod("ImportScene"), "CapturePrefix", "ImportScenePostfix");
            Patch(h, studio.GetMethod("Duplicate"), "CapturePrefix", "DuplicatePostfix");
            Patch(h, studio.GetMethod("InitScene"), null, "InitScenePostfix");
            Patch(h, studio.GetMethod("OnDeleteNode"), "OnDeleteNodePrefix", null);
            Patch(h, typeof(OCIItem).GetMethod("OnVisible"), null, "OnVisiblePostfix");
            Patch(h, typeof(TreeNodeCtrl).GetMethod("AddSelectNode"), null, "AddSelectNodePostfix");
            Patch(h, typeof(ObjectInfo).GetMethod("Load", new[] { typeof(BinaryReader), typeof(Version), typeof(bool), typeof(bool) }), "ObjectInfoLoadPrefix", null);
        }

        private static void Patch(HarmonyInstance h, MethodInfo target, string prefix, string postfix)
        {
            if (target == null)
            {
                HSMaterialEditor.Log.Write("StudioSaveLoadApi: patch target missing for " + (prefix ?? postfix));
                return;
            }
            h.Patch(target,
                prefix == null ? null : new HarmonyMethod(typeof(StudioSaveLoadApi).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)),
                postfix == null ? null : new HarmonyMethod(typeof(StudioSaveLoadApi).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        // ---- HSExtSave callbacks ------------------------------------------------------------

        private static void OnExtLoad(string path, XmlNode node) { _loadNode = node; }
        private static void OnExtImport(string path, XmlNode node) { _importNode = node; }

        private static void OnExtWrite(string path, XmlTextWriter writer)
        {
            HSMaterialEditor.HS1LinkedTextures.BeginSceneWrite();
            try
            {
                PluginData data = _controller != null ? _controller.TakeDataForSave() : null;
                if (data != null)
                {
                    writer.WriteAttributeString("version", data.version.ToString());
                    foreach (KeyValuePair<string, object> kv in data.data)
                    {
                        byte[] bytes = kv.Value as byte[];
                        if (bytes == null) continue; // upstream only stores byte[] blobs
                        writer.WriteStartElement("entry");
                        writer.WriteAttributeString("key", kv.Key);
                        writer.WriteString(Convert.ToBase64String(bytes));
                        writer.WriteEndElement();
                    }
                }
                // Character edits live here too in Studio (see CharacterApi.WriteSceneCharacters).
                // A failing character must not cost the shared images the item blocks above refer to.
                try { KKAPI.Chara.CharacterApi.WriteSceneCharacters(writer); }
                catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: character write EXCEPTION: " + e); }
                // Images shared by the blocks above (Shared texture saving); last, so it is written once.
                HSMaterialEditor.HS1LinkedTextures.WriteScenePool(writer);
            }
            catch (Exception e)
            {
                HSMaterialEditor.Log.Write("StudioSaveLoadApi: scene write EXCEPTION: " + e);
            }
            finally { HSMaterialEditor.HS1LinkedTextures.EndSceneWrite(); }
        }

        private static PluginData Parse(XmlNode node)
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

        // ---- Studio hooks ------------------------------------------------------------------

        private static Dictionary<int, ObjectCtrlInfo> AllObjects()
        {
            return new Dictionary<int, ObjectCtrlInfo>(Singleton<global::Studio.Studio>.Instance.dicObjectCtrl);
        }

        private static void LoadScenePrefix() { _inLoad = true; _loadNode = null; }

        private static void LoadScenePostfix(bool __result)
        {
            _inLoad = false;
            if (_controller == null) return;
            try
            {
                HSMaterialEditor.HS1LinkedTextures.BeginSceneRead(__result ? _loadNode : null);
                _controller.SetDataForLoad(__result ? Parse(_loadNode) : null);
                _controller.RaiseSceneLoad(SceneOperationKind.Load, new ReadOnlyDictionary<int, ObjectCtrlInfo>(AllObjects()));
                if (__result) KKAPI.Chara.CharacterApi.ReadSceneCharacters(_loadNode, AllObjects());
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: OnSceneLoad(Load) EXCEPTION: " + e); }
            finally { HSMaterialEditor.HS1LinkedTextures.EndSceneRead(); }
            _loadNode = null;
        }

        private static void CapturePrefix()
        {
            _importOldKeys.Clear();
            _importNode = null;
            _capturingImport = true;
        }

        // In import mode HS1 reads the object's saved dicKey and throws it away, assigning a fresh
        // one. Peek it first so edits saved under the old key can be moved to the new object.
        private static void ObjectInfoLoadPrefix(ObjectInfo __instance, BinaryReader _reader, bool _import)
        {
            if (!_import || !_capturingImport) return;
            try
            {
                Stream s = _reader.BaseStream;
                long pos = s.Position;
                int oldKey = _reader.ReadInt32();
                s.Position = pos;
                _importOldKeys[__instance] = oldKey;
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: ObjectInfo.Load peek EXCEPTION: " + e); }
        }

        private static Dictionary<int, ObjectCtrlInfo> OldKeyMap()
        {
            var map = new Dictionary<int, ObjectCtrlInfo>();
            Dictionary<int, ObjectCtrlInfo> all = Singleton<global::Studio.Studio>.Instance.dicObjectCtrl;
            foreach (KeyValuePair<ObjectInfo, int> kv in _importOldKeys)
            {
                ObjectCtrlInfo oci;
                if (all.TryGetValue(kv.Key.dicKey, out oci)) map[kv.Value] = oci;
            }
            return map;
        }

        private static void ImportScenePostfix(bool __result)
        {
            _capturingImport = false;
            if (_controller == null || !__result) return;
            try
            {
                HSMaterialEditor.HS1LinkedTextures.BeginSceneRead(_importNode);
                _controller.SetDataForLoad(Parse(_importNode));
                _controller.RaiseSceneLoad(SceneOperationKind.Import, new ReadOnlyDictionary<int, ObjectCtrlInfo>(OldKeyMap()));
                KKAPI.Chara.CharacterApi.ReadSceneCharacters(_importNode, OldKeyMap());
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: OnSceneLoad(Import) EXCEPTION: " + e); }
            finally { HSMaterialEditor.HS1LinkedTextures.EndSceneRead(); }
            _importNode = null;
            _importOldKeys.Clear();
        }

        private static void DuplicatePostfix()
        {
            _capturingImport = false;
            if (_controller == null) return;
            try
            {
                _controller.RaiseObjectsCopied(new ReadOnlyDictionary<int, ObjectCtrlInfo>(OldKeyMap()));
                KKAPI.Chara.CharacterApi.CopyDuplicatedCharacters(OldKeyMap());
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: OnObjectsCopied EXCEPTION: " + e); }
            _importOldKeys.Clear();
        }

        // LoadScene calls InitScene itself; only a standalone InitScene (File > New) is a Clear.
        private static void InitScenePostfix()
        {
            if (_inLoad || _controller == null) return;
            try
            {
                _controller.SetDataForLoad(null);
                _controller.RaiseSceneLoad(SceneOperationKind.Clear, new ReadOnlyDictionary<int, ObjectCtrlInfo>(new Dictionary<int, ObjectCtrlInfo>()));
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: OnSceneLoad(Clear) EXCEPTION: " + e); }
        }

        private static void OnDeleteNodePrefix(TreeNodeObject _node)
        {
            if (_controller == null || _node == null) return;
            ObjectCtrlInfo oci;
            if (Singleton<global::Studio.Studio>.Instance.dicInfo.TryGetValue(_node, out oci))
            {
                try { _controller.RaiseObjectDeleted(oci); }
                catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: OnObjectDeleted EXCEPTION: " + e); }
            }
        }

        private static void OnVisiblePostfix(OCIItem __instance, bool _visible)
        {
            if (_controller == null) return;
            try { _controller.RaiseVisibilityToggled(__instance, _visible); }
            catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: OnObjectVisibilityToggled EXCEPTION: " + e); }
        }

        private static void AddSelectNodePostfix()
        {
            if (_controller == null || _inLoad) return;
            try
            {
                var selected = new List<ObjectCtrlInfo>();
                global::Studio.Studio studio = Singleton<global::Studio.Studio>.Instance;
                foreach (TreeNodeObject node in studio.treeNodeCtrl.selectNodes)
                {
                    ObjectCtrlInfo oci;
                    if (studio.dicInfo.TryGetValue(node, out oci)) selected.Add(oci);
                }
                _controller.RaiseObjectsSelected(selected);
            }
            catch (Exception e) { HSMaterialEditor.Log.Write("StudioSaveLoadApi: OnObjectsSelected EXCEPTION: " + e); }
        }
    }
}

namespace XUnity.ResourceRedirector
{
    // Upstream uses this only for its optional "Shader Optimization" asset hook, which has no
    // HS1 equivalent; registration is a no-op.
    public enum HookBehaviour { OneCallbackPerResourceLoaded, OneCallbackPerLoadCall }

    public class AssetLoadedContext
    {
        public UnityEngine.Object Asset;
    }

    public static class ResourceRedirection
    {
        public static void RegisterAssetLoadedHook(HookBehaviour behaviour, Action<AssetLoadedContext> callback) { }
    }

    namespace Constants
    {
        public static class PluginData
        {
            public const string Identifier = "gravydevsupreme.xunity.resourceredirector";
            public const string Version = "1.0";
        }
    }
}
