using System;
using System.Collections.Generic;
using System.IO;
using System.Xml;
using ExtensibleSaveFormat;
using KK_Plugins.MaterialEditor;
using KKAPI.Studio.SaveLoad;
using Studio;

namespace HSMaterialEditor
{
    /// <summary>
    /// Material edits of Studio items as a self-contained text block, for other plugins that save items
    /// outside a scene (NeoAssetBrowser attach presets). Textures are always embedded.
    /// </summary>
    public static class PresetApi
    {
        public const int Version = 1;

        internal static bool Exporting;

        /// <summary>The edits of the items with these scene ids (ObjectInfo.dicKey), or null when they have none.</summary>
        public static string Export(int[] sceneIds)
        {
            try
            {
                SceneController c = StudioSaveLoadApi.GetController<SceneController>();
                if (c == null || sceneIds == null || sceneIds.Length == 0) return null;
                PluginData data = c.HS1ExportFor(new HashSet<int>(sceneIds));
                if (data == null) return null;
                var sw = new StringWriter();
                using (var w = new XmlTextWriter(sw))
                {
                    w.WriteStartElement("ME");
                    KKAPI.Chara.PluginDataXml.Write(w, data);
                    w.WriteEndElement();
                }
                return sw.ToString();
            }
            catch (Exception e) { Log.Write("PresetApi.Export EXCEPTION: " + e); return null; }
        }

        /// <summary>Applies text from Export to loaded items. map: the scene id each item had when exported -> the loaded item.</summary>
        public static bool Import(string text, Dictionary<int, ObjectCtrlInfo> map)
        {
            try
            {
                SceneController c = StudioSaveLoadApi.GetController<SceneController>();
                if (c == null || string.IsNullOrEmpty(text) || map == null) return false;
                var doc = new XmlDocument();
                doc.LoadXml(text);
                PluginData data = KKAPI.Chara.PluginDataXml.Read(doc.DocumentElement);
                if (data == null) return false;
                c.HS1ImportFor(data, map);
                return true;
            }
            catch (Exception e) { Log.Write("PresetApi.Import EXCEPTION: " + e); return false; }
        }
    }
}
