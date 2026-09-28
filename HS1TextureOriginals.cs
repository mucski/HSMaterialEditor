using System.Collections.Generic;
using MaterialEditorAPI;
using UnityEngine;

namespace HSMaterialEditor
{
    // Live texture reset. Upstream 3.1.24 does not keep a material's original texture, so its
    // reset only drops the saved edit and asks for a scene/character reload. This remembers the
    // texture a material had right before Material Editor first replaced it (on import or when a
    // save applies an edit) and puts it back on reset. Session-only: after a reload the original
    // comes back from the game files anyway.
    internal static class HS1TextureOriginals
    {
        private static readonly Dictionary<string, Texture> Originals = new Dictionary<string, Texture>();

        // Set by the most recent Restore call; the kit window reads it to word its toast.
        public static bool LastResetRestored;

        private static string Key(GameObject go, string materialName, string propertyName)
        {
            return go.GetInstanceID() + "|" + materialName + "|" + propertyName;
        }

        // Call BEFORE Material Editor applies a texture. alreadyEdited = an ME texture is already
        // on this property, so the material's current texture is not the original.
        public static void Remember(GameObject go, Material material, string propertyName, bool alreadyEdited)
        {
            if (go == null || material == null || alreadyEdited) return;
            string key = Key(go, material.NameFormatted(), propertyName);
            if (Originals.ContainsKey(key)) return;
            if (!material.HasProperty("_" + propertyName)) return;
            Originals[key] = material.GetTexture("_" + propertyName);
        }

        // Load-time variant: saved edits are applied by material NAME, before any Material object
        // is at hand. Reads the texture from the first matching material under go.
        public static void RememberByName(GameObject go, string materialName, string propertyName)
        {
            if (go == null || string.IsNullOrEmpty(materialName)) return;
            string key = Key(go, materialName, propertyName);
            if (Originals.ContainsKey(key)) return;
            string prop = "_" + propertyName;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material m in r.sharedMaterials)
                {
                    if (m == null || m.NameFormatted() != materialName || !m.HasProperty(prop)) continue;
                    Originals[key] = m.GetTexture(prop);
                    return;
                }
            }
        }

        // Puts the remembered original back on every material of that name under go.
        public static bool Restore(GameObject go, Material material, string propertyName)
        {
            LastResetRestored = false;
            if (go == null || material == null) return false;
            string key = Key(go, material.NameFormatted(), propertyName);
            Texture original;
            if (!Originals.TryGetValue(key, out original)) return false;
            Originals.Remove(key);
            MaterialAPI.SetTexture(go, material.NameFormatted(), propertyName, original);
            LastResetRestored = true;
            Log.Write("Texture reset restored the original: " + key);
            return true;
        }
    }
}
