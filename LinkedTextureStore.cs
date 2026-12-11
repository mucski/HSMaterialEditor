using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HSMaterialEditor
{
    /// <summary>
    /// File side of linked textures: an imported image is stored once in a shared folder as
    /// ME_LocalTex_&lt;hash&gt;.&lt;ext&gt; and a scene only keeps the hash. Same layout as upstream Material
    /// Editor's local textures, but a different hash, so files are not interchangeable with KK.
    /// No Unity types here (unit-tested).
    /// </summary>
    internal static class LinkedTextureStore
    {
        public const string FilePrefix = "ME_LocalTex_";

        /// <summary>First 8 bytes of the MD5 of the image bytes as 16 upper-case hex characters.</summary>
        public static string HashOf(byte[] data)
        {
            if (data == null) throw new ArgumentNullException("data");
            byte[] md5;
            using (MD5 m = MD5.Create()) md5 = m.ComputeHash(data);
            var sb = new StringBuilder(16);
            for (int i = 0; i < 8; i++) sb.Append(md5[i].ToString("X2"));
            return sb.ToString();
        }

        /// <summary>A hash read from a scene is used in a file name: only 16 hex characters are accepted.</summary>
        public static bool IsValidHash(string hash)
        {
            if (hash == null || hash.Length != 16) return false;
            for (int i = 0; i < hash.Length; i++)
            {
                char c = hash[i];
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'))) return false;
            }
            return true;
        }

        public static string ExtensionOf(byte[] data)
        {
            if (data != null && data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47) return "png";
            if (data != null && data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF) return "jpg";
            return "bin";
        }

        public static string FileNameFor(string hash, byte[] data) { return FilePrefix + hash + "." + ExtensionOf(data); }

        /// <summary>The one file holding this hash, or null when there is none (or more than one).</summary>
        public static string FindFile(string dir, string hash)
        {
            if (!IsValidHash(hash) || string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            string found = null;
            foreach (string f in Matches(dir, hash))
            {
                if (found != null) return null;
                found = f;
            }
            return found;
        }

        // Files for this hash, minus half-written ".tmp" leftovers.
        private static System.Collections.Generic.List<string> Matches(string dir, string hash)
        {
            var list = new System.Collections.Generic.List<string>();
            foreach (string f in Directory.GetFiles(dir, FilePrefix + hash + ".*", SearchOption.TopDirectoryOnly))
                if (!f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) list.Add(f);
            return list;
        }

        /// <summary>Writes the image unless a file with this hash already exists. False if it could not be written.</summary>
        public static bool Write(string dir, string hash, byte[] data)
        {
            if (!IsValidHash(hash) || data == null || data.Length == 0) return false;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                if (Matches(dir, hash).Count > 0) return true;
                string path = Path.Combine(dir, FileNameFor(hash, data));
                string temp = path + ".tmp";
                if (File.Exists(temp)) File.Delete(temp);
                File.WriteAllBytes(temp, data);
                File.Move(temp, path);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
