using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using ExtensibleSaveFormat;
using KK_Plugins;
using MaterialEditorAPI;
using MessagePack;
using UnityEngine;

namespace HSMaterialEditor
{
    /// <summary>
    /// Optional linked texture saving. By default imported textures are embedded in the scene, as
    /// always. In Linked mode a scene stores only a hash per texture and the image is kept once in
    /// UserData\MaterialEditor\_LocalTextures (LinkedTextureStore).
    ///
    /// Save format: linked textures and the texture edits that use them go under their own keys
    /// (LinkedTextureDictionary, LinkedTexturePropertyList) and are left out of TextureDictionary /
    /// MaterialTexturePropertyList. Older versions never see a texture ID they can't resolve: they
    /// show those materials unchanged (and drop the links if they re-save). With nothing linked the
    /// embedded output is exactly what it always was.
    ///
    /// A linked texture whose file is missing is reported once per load, the material keeps its own
    /// texture, and the link is written again on the next save in either mode.
    /// </summary>
    internal static class HS1LinkedTextures
    {
        public const string DictKey = "LinkedTextureDictionary";
        public const string PropKey = "LinkedTexturePropertyList";
        /// <summary>Texture edits that set a slot to no texture (TexID == RemovedID); never in MaterialTexturePropertyList.</summary>
        public const string RemovedKey = "RemovedTexturePropertyList";
        /// <summary>IDs (embedded or linked) of textures sampled raw (TextureContainer.Linear).</summary>
        public const string LinearKey = "LinearTextureIDList";
        /// <summary>Sampler settings of textures that have any: flat list of [ID, filter, aniso, wrap] groups (-1 = default).</summary>
        public const string SamplingKey = "TextureSamplingList";
        /// <summary>Embedded animated images (GIF/APNG) by ID; TextureDictionary holds a still first frame for older versions.</summary>
        public const string AnimatedKey = "AnimatedTextureDictionary";
        /// <summary>In-memory TexID of an edit that removes the slot's texture.</summary>
        public const int RemovedID = -1;

        public static bool IsRemoved(int? texID) { return texID == RemovedID; }
        private const string EmbeddedDictKey = "TextureDictionary";
        private const string EmbeddedPropKey = "MaterialTexturePropertyList"; // read side only

        private const string Section = "HSMaterialEditor";
        private const string ModeKey = "TextureSaveMode";
        private const string PathKey = "LinkedTexturePath";
        private const string LastFolderKey = "LastImportFolder";

        /// <summary>True while characters are written into a scene; only then do their textures get linked.</summary>
        internal static bool SceneSaveActive;

        private static readonly HashSet<string> ReportedMissing = new HashSet<string>();
        private static bool _toastShown;

        // ------------------------------------------------------------------ settings

        private static readonly string[] ModeNames = { "Embedded", "Linked", "Shared" };

        /// <summary>
        /// 0 Embedded (each item block / character carries its own image bytes), 1 Linked (images in Folder),
        /// 2 Shared (scene saves store each image once in the scene file, referenced like linked textures).
        /// </summary>
        public static int SaveMode
        {
            get
            {
                string v = GetPref(ModeKey, "Embedded");
                for (int i = 1; i < ModeNames.Length; i++)
                    if (string.Equals(v, ModeNames[i], StringComparison.OrdinalIgnoreCase)) return i;
                return 0;
            }
            set { SetPref(ModeKey, ModeNames[value >= 0 && value < ModeNames.Length ? value : 0]); }
        }

        /// <summary>Textures are saved by reference (Linked or Shared); false sets Embedded.</summary>
        public static bool LinkMode
        {
            get { return SaveMode != 0; }
            set { SaveMode = value ? 1 : 0; }
        }

        // ------------------------------------------------------------------ shared images (SaveMode 2)
        // Written as a "texturepool" element after the characters in the scene's Material Editor block,
        // so versions that don't know it skip it. Read before the scene and its characters load.

        private const string PoolElement = "texturepool", PoolItem = "texture", PoolHash = "hash";
        private static Dictionary<string, byte[]> _writePool, _readPool;

        public static void BeginSceneWrite() { _writePool = SaveMode == 2 ? new Dictionary<string, byte[]>() : null; }

        public static void WriteScenePool(XmlTextWriter writer)
        {
            Dictionary<string, byte[]> pool = _writePool;
            _writePool = null;
            if (pool == null || pool.Count == 0) return;
            writer.WriteStartElement(PoolElement);
            foreach (KeyValuePair<string, byte[]> kv in pool)
            {
                writer.WriteStartElement(PoolItem);
                writer.WriteAttributeString(PoolHash, kv.Key);
                writer.WriteString(Convert.ToBase64String(kv.Value));
                writer.WriteEndElement();
            }
            writer.WriteEndElement();
        }

        public static void EndSceneWrite() { _writePool = null; }

        public static void BeginSceneRead(XmlNode node)
        {
            _readPool = null;
            if (node == null) return;
            foreach (XmlNode child in node.ChildNodes)
            {
                if (child.Name != PoolElement) continue;
                foreach (XmlNode item in child.ChildNodes)
                {
                    if (item.Name != PoolItem || item.Attributes == null || item.Attributes[PoolHash] == null) continue;
                    string hash = item.Attributes[PoolHash].Value;
                    if (!LinkedTextureStore.IsValidHash(hash)) continue;
                    try
                    {
                        if (_readPool == null) _readPool = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
                        _readPool[hash] = Convert.FromBase64String(item.InnerText);
                    }
                    catch (Exception e) { Warn("Material Editor: shared texture " + hash + " is unreadable (" + e.Message + ")."); }
                }
            }
        }

        public static void EndSceneRead() { _readPool = null; }

        public static string DefaultFolder
        {
            get { return Path.Combine(MaterialEditorPluginBase.ExportPathDefault, "_LocalTextures"); }
        }

        public static string Folder
        {
            get
            {
                string custom = GetPref(PathKey, "").Trim();
                if (custom.Length == 0) return DefaultFolder;
                return Path.IsPathRooted(custom) ? custom : Path.Combine(BepInEx.Paths.GameRootPath, custom);
            }
        }

        /// <summary>Start folder of the Import texture dialog: last folder used, else UserData\MaterialEditor.</summary>
        public static string ImportFolder()
        {
            string last = GetPref(LastFolderKey, "");
            try
            {
                if (last.Length > 0 && Directory.Exists(last)) return last.Replace('/', '\\');
                string folder = MaterialEditorPluginBase.ExportPath;
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                return Path.GetFullPath(folder).Replace('/', '\\');
            }
            catch (Exception e)
            {
                Log.Write("Import folder: " + e.Message);
                return null;
            }
        }

        public static void RememberImportFolder(string filePath)
        {
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir)) SetPref(LastFolderKey, dir);
            }
            catch (Exception e) { Log.Write("Import folder: " + e.Message); }
        }

        private static string GetPref(string key, string def)
        {
            try { return IllusionPlugin.ModPrefs.GetString(Section, key, def, true) ?? def; }
            catch (Exception) { return def; }
        }

        private static void SetPref(string key, string value)
        {
            try { IllusionPlugin.ModPrefs.SetString(Section, key, value); }
            catch (Exception e) { Log.Write("ModPrefs " + key + ": " + e.Message); }
        }

        // ------------------------------------------------------------------ save

        /// <summary>
        /// Writes the texture dictionary (replaces upstream's block) and the linked keys into data;
        /// mainProps gets the texture edits that stay in MaterialTexturePropertyList, which the caller
        /// writes where it always did. Missing textures are always linked; with link true every texture is.
        /// </summary>
        public static void WriteTextures<T>(PluginData data, Dictionary<int, TextureContainer> dict, List<T> props, Func<T, int?> texId, bool link, out List<T> mainProps)
        {
            Dictionary<int, string> links = null;
            Dictionary<int, byte[]> animated = null;
            var embedded = new Dictionary<int, byte[]>();
            bool writeFailed = false;
            // Shared needs a scene save to collect the images; anything else saved in that mode is embedded.
            if (link && SaveMode == 2 && _writePool == null) link = false;
            Dictionary<string, byte[]> pool = link ? _writePool : null;
            string folder = link && pool == null ? Folder : null;

            foreach (KeyValuePair<int, TextureContainer> kv in dict)
            {
                TextureContainer c = kv.Value;
                string hash = null;
                if (c.IsMissing) hash = c.Hash;
                else if (link)
                {
                    string h = c.Hash;
                    if (pool != null) { pool[h] = c.Data; hash = h; }
                    else if (LinkedTextureStore.Write(folder, h, c.Data)) hash = h;
                    else writeFailed = true;
                }

                if (hash != null)
                {
                    if (links == null) links = new Dictionary<int, string>();
                    links[kv.Key] = hash;
                }
                else if (!c.IsMissing)
                {
                    byte[] still = c.IsAnimated ? c.FirstFramePng : null;
                    if (still != null)
                    {
                        embedded.Add(kv.Key, still);
                        if (animated == null) animated = new Dictionary<int, byte[]>();
                        animated[kv.Key] = c.Data;
                    }
                    else embedded.Add(kv.Key, c.Data);
                }
            }
            if (animated != null) data.data[AnimatedKey] = MessagePackSerializer.Serialize(animated);

            if (writeFailed)
                Warn("Material Editor: could not write linked textures to " + folder + " - those textures were embedded in the scene instead.");

            data.data[EmbeddedDictKey] = embedded.Count > 0 ? MessagePackSerializer.Serialize(embedded) : null;

            List<int> linearIDs = null;
            foreach (KeyValuePair<int, TextureContainer> kv in dict)
                if (kv.Value.Linear && (embedded.ContainsKey(kv.Key) || (links != null && links.ContainsKey(kv.Key))))
                {
                    if (linearIDs == null) linearIDs = new List<int>();
                    linearIDs.Add(kv.Key);
                }
            if (linearIDs != null) data.data[LinearKey] = MessagePackSerializer.Serialize(linearIDs);

            List<int> sampling = null;
            foreach (KeyValuePair<int, TextureContainer> kv in dict)
                if (kv.Value.HasSampling && (embedded.ContainsKey(kv.Key) || (links != null && links.ContainsKey(kv.Key))))
                {
                    if (sampling == null) sampling = new List<int>();
                    sampling.Add(kv.Key);
                    sampling.Add(kv.Value.Filter);
                    sampling.Add(kv.Value.Aniso);
                    sampling.Add(kv.Value.Wrap);
                }
            if (sampling != null) data.data[SamplingKey] = MessagePackSerializer.Serialize(sampling);

            var main = new List<T>();
            var linked = new List<T>();
            List<T> removed = null;
            for (int i = 0; i < props.Count; i++)
            {
                int? id = texId(props[i]);
                if (IsRemoved(id))
                {
                    if (removed == null) removed = new List<T>();
                    removed.Add(props[i]);
                }
                else if (id != null && links != null && links.ContainsKey(id.Value)) linked.Add(props[i]);
                else main.Add(props[i]);
            }
            mainProps = main;
            if (removed != null) data.data[RemovedKey] = MessagePackSerializer.Serialize(removed);

            if (links != null)
            {
                data.data[DictKey] = MessagePackSerializer.Serialize(links);
                data.data[PropKey] = linked.Count > 0 ? MessagePackSerializer.Serialize(linked) : null;
            }
        }

        // ------------------------------------------------------------------ load

        /// <summary>Call once at the start of a scene load or import: re-arms the missing-texture report.</summary>
        public static void BeginLoad()
        {
            ReportedMissing.Clear();
            _toastShown = false;
        }

        /// <summary>
        /// Loads the linked textures of data (file or missing placeholder) and hands each one to add
        /// with the ID it was saved under.
        /// </summary>
        public static void ReadTextures(PluginData data, Action<int, TextureContainer> add)
        {
            object raw;
            if (data == null || !data.data.TryGetValue(DictKey, out raw) || raw == null) return;
            Dictionary<int, string> links;
            try { links = MessagePackSerializer.Deserialize<Dictionary<int, string>>((byte[])raw); }
            catch (Exception e)
            {
                Warn("Material Editor: linked texture list is unreadable (" + e.Message + ") - linked textures skipped.");
                return;
            }
            SavedTextureFlags linear = LinearIDs(data);
            foreach (KeyValuePair<int, string> kv in links)
            {
                TextureContainer c = Load(kv.Value);
                linear.ApplyTo(c, kv.Key);
                add(kv.Key, c);
            }
        }

        /// <summary>The embedded texture edit list followed by the linked one (either may be absent).</summary>
        public static List<T> ReadProperties<T>(PluginData data)
        {
            List<T> result = null;
            object raw;
            if (data.data.TryGetValue(EmbeddedPropKey, out raw) && raw != null)
                result = MessagePackSerializer.Deserialize<List<T>>((byte[])raw);
            if (result == null) result = new List<T>();
            if (data.data.TryGetValue(PropKey, out raw) && raw != null)
            {
                try { result.AddRange(MessagePackSerializer.Deserialize<List<T>>((byte[])raw)); }
                catch (Exception e) { Warn("Material Editor: linked texture edits are unreadable (" + e.Message + ") - skipped."); }
            }
            if (data.data.TryGetValue(RemovedKey, out raw) && raw != null)
            {
                try { result.AddRange(MessagePackSerializer.Deserialize<List<T>>((byte[])raw)); }
                catch (Exception e) { Warn("Material Editor: removed-texture edits are unreadable (" + e.Message + ") - skipped."); }
            }
            return result;
        }

        /// <summary>Per-texture flags saved with the textures: linear sampling and sampler settings.</summary>
        public sealed class SavedTextureFlags
        {
            public readonly HashSet<int> Linear = new HashSet<int>();
            public readonly Dictionary<int, int[]> Sampling = new Dictionary<int, int[]>();

            public readonly Dictionary<int, byte[]> Animated = new Dictionary<int, byte[]>();

            public void ApplyTo(TextureContainer c, int savedID)
            {
                byte[] anim;
                if (Animated.TryGetValue(savedID, out anim) && anim != null) c.Data = anim;
                c.Linear = Linear.Contains(savedID);
                int[] s;
                if (Sampling.TryGetValue(savedID, out s)) c.InitSampling(s[0], s[1], s[2]);
            }
        }

        /// <summary>Saved flags of the textures in data (empty for scenes without any).</summary>
        public static SavedTextureFlags LinearIDs(PluginData data)
        {
            var flags = new SavedTextureFlags();
            object raw;
            if (data == null) return flags;
            if (data.data.TryGetValue(LinearKey, out raw) && raw != null)
            {
                try { foreach (int id in MessagePackSerializer.Deserialize<List<int>>((byte[])raw)) flags.Linear.Add(id); }
                catch (Exception e) { Warn("Material Editor: linear texture list is unreadable (" + e.Message + ") - textures shown as colour."); }
            }
            if (data.data.TryGetValue(SamplingKey, out raw) && raw != null)
            {
                try
                {
                    List<int> list = MessagePackSerializer.Deserialize<List<int>>((byte[])raw);
                    for (int i = 0; i + 3 < list.Count; i += 4)
                        flags.Sampling[list[i]] = new[] { list[i + 1], list[i + 2], list[i + 3] };
                }
                catch (Exception e) { Warn("Material Editor: texture sampling list is unreadable (" + e.Message + ") - default sampling used."); }
            }
            if (data.data.TryGetValue(AnimatedKey, out raw) && raw != null)
            {
                try
                {
                    foreach (KeyValuePair<int, byte[]> kv in MessagePackSerializer.Deserialize<Dictionary<int, byte[]>>((byte[])raw))
                        flags.Animated[kv.Key] = kv.Value;
                }
                catch (Exception e) { Warn("Material Editor: animated textures are unreadable (" + e.Message + ") - first frames shown."); }
            }
            return flags;
        }

        /// <summary>An embedded texture read from data, with the flags it was saved with.</summary>
        public static TextureContainer Embedded(byte[] bytes, int savedID, SavedTextureFlags flags)
        {
            var c = new TextureContainer(bytes);
            flags.ApplyTo(c, savedID);
            return c;
        }

        /// <summary>Saved texture ID -> ID in this session: removal is kept as is, unknown IDs drop the texture.</summary>
        public static int? MapImportID(int? saved, Dictionary<int, int> importDictionary)
        {
            if (saved == null) return null;
            if (IsRemoved(saved)) return RemovedID;
            int mapped;
            return importDictionary.TryGetValue(saved.Value, out mapped) ? mapped : (int?)null;
        }

        private static TextureContainer Load(string hash)
        {
            byte[] shared;
            if (_readPool != null && hash != null && _readPool.TryGetValue(hash, out shared))
                return new TextureContainer(shared);
            string folder = Folder;
            string file = LinkedTextureStore.FindFile(folder, hash);
            if (file != null)
            {
                try { return new TextureContainer(File.ReadAllBytes(file)); }
                catch (Exception e) { Warn("Material Editor: could not read linked texture " + file + ": " + e.Message); }
            }
            ReportMissing(hash, folder);
            return TextureContainer.CreateMissing(hash);
        }

        private static void ReportMissing(string hash, string folder)
        {
            if (!ReportedMissing.Add(hash ?? "")) return;
            Warn("Material Editor: linked texture " + LinkedTextureStore.FilePrefix + hash + ".* not found in " + folder + " - original texture kept. The link stays in the scene when you save it.");
            if (_toastShown) return;
            _toastShown = true;
            KitUIBridge.Toast("Linked textures missing", "Some textures this scene links to are not in " + folder + ". Those materials keep their original texture; see the log for the file names.");
        }

        private static void Warn(string text)
        {
            MaterialEditorPluginBase.Logger.LogWarning(text);
            Debug.LogWarning(text);
        }

        // ------------------------------------------------------------------ helpers for the controllers

        /// <summary>The texture to apply for a saved ID; null if unknown or missing. keep: a missing link whose edit must be kept.</summary>
        public static Texture TextureOf(Dictionary<int, TextureContainer> dict, int? id, out bool keep)
        {
            keep = false;
            TextureContainer c;
            if (id == null || !dict.TryGetValue(id.Value, out c) || c == null) return null;
            if (c.IsMissing) { keep = true; return null; }
            return c.Texture;
        }

        /// <summary>
        /// Applies a texture edit when a scene loads or an item is duplicated: the texture, no texture (removed),
        /// or nothing for a missing linked file. True when the edit is to be kept.
        /// </summary>
        public static bool Apply(GameObject go, string materialName, string propertyName, Dictionary<int, TextureContainer> dict, int? id)
        {
            if (id == null) return false;
            if (IsRemoved(id)) return MaterialAPI.SetTexture(go, materialName, propertyName, null);
            bool keep;
            Texture tex = TextureOf(dict, id, out keep);
            if (tex != null) return MaterialAPI.SetTexture(go, materialName, propertyName, tex);
            return keep;
        }

        /// <summary>Image bytes for a saved ID, or null if unknown or missing (copy/paste).</summary>
        public static byte[] DataOf(Dictionary<int, TextureContainer> dict, int? id)
        {
            TextureContainer c;
            if (id == null || !dict.TryGetValue(id.Value, out c) || c == null) return null;
            return c.Data;
        }

        /// <summary>Same image: byte compare when both have data, else by hash.</summary>
        public static bool SameTexture(TextureContainer a, TextureContainer b)
        {
            if (a == null || b == null || a.Linear != b.Linear || !a.SameSampling(b.Filter, b.Aniso, b.Wrap)) return false;
            if (!a.IsMissing && !b.IsMissing)
            {
                byte[] x = a.Data, y = b.Data;
                if (x.Length != y.Length) return false;
                for (int i = 0; i < x.Length; i++) if (x[i] != y[i]) return false;
                return true;
            }
            return a.Hash != null && a.Hash == b.Hash;
        }

        /// <summary>Counts the distinct textures the edits use: with data (packable) and missing.</summary>
        public static void Count<T>(Dictionary<int, TextureContainer> dict, List<T> props, Func<T, int?> texId, ref int packable, ref int missing)
        {
            var seen = new HashSet<int>();
            for (int i = 0; i < props.Count; i++)
            {
                int? id = texId(props[i]);
                TextureContainer c;
                if (id == null || !seen.Add(id.Value) || !dict.TryGetValue(id.Value, out c) || c == null) continue;
                if (c.IsMissing) missing++;
                else packable++;
            }
        }

        /// <summary>"Pack textures into scene": back to Embedded; returns the toast text.</summary>
        public static string Pack()
        {
            LinkMode = false;
            int packable = 0, missing = 0;
            try
            {
                var scene = KK_Plugins.MaterialEditor.MEStudio.GetSceneController();
                if (scene != null) scene.HS1CountTextures(ref packable, ref missing);
                Studio.Studio studio = Singleton<Studio.Studio>.Instance;
                if (studio != null)
                    foreach (KeyValuePair<int, Studio.ObjectCtrlInfo> kv in studio.dicObjectCtrl)
                    {
                        Studio.OCIChar oci = kv.Value as Studio.OCIChar;
                        if (oci == null || oci.charInfo == null) continue;
                        var c = oci.charInfo.GetComponent<KK_Plugins.MaterialEditor.MaterialEditorCharaController>();
                        if (c != null) c.HS1CountTextures(ref packable, ref missing);
                    }
            }
            catch (Exception e) { Log.Write("Pack count: " + e); }

            string text = "Texture saving is set to Embedded. " + packable + " texture" + (packable == 1 ? "" : "s") + " will be stored in the scene on the next save.";
            if (missing > 0)
                text += " " + missing + " linked texture" + (missing == 1 ? " is" : "s are") + " missing from " + Folder + " and can't be packed (the link is kept).";
            Log.Write("Pack textures: " + text);
            return text;
        }
    }
}
