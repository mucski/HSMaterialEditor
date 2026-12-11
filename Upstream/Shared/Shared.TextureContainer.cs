using System;
using System.IO;
using UnityEngine;

namespace KK_Plugins
{
    /// <summary>
    /// A class for containing texture data, stored as a byte array. Access the texture with the Texture property and use Dispose to safely destroy it and prevent memory leaks.
    /// </summary>
    public sealed class TextureContainer : IDisposable
    {
        private byte[] _data;
        private Texture _texture;

        /// <summary>
        /// Load a byte array containing texture data.
        /// </summary>
        /// <param name="data"></param>
        public TextureContainer(byte[] data)
        {
            Data = data ?? throw new ArgumentNullException(nameof(data));
        }

        /// <summary>
        /// Load the texture at the specified file path.
        /// </summary>
        /// <param name="filePath">Path of the file to load</param>
        public TextureContainer(string filePath)
        {
            var data = LoadTextureBytes(filePath);
            Data = data ?? throw new ArgumentNullException(nameof(data));
        }

        /// <summary>
        /// Byte array containing the texture data.
        /// </summary>
        public byte[] Data
        {
            get => _data;
            set
            {
                Dispose();
                _data = value;
#if HS1
                _hash = null;
                _animated = -1;
                _firstFrame = null;
#endif
            }
        }

        /// <summary>
        /// Texture data. Created from the Data byte array when accessed.
        /// </summary>
        public Texture Texture
        {
            get
            {
                if (_texture == null)
                    if (_data != null)
#if HS1
                    {
                        if (IsAnimated)
                            _texture = HSMaterialEditor.HS1AnimatedTextures.Create(_data, _linear, out _player);
                        if (_texture == null)
                            _texture = _linear ? HS1LinearTextureFromBytes(_data) : TextureFromBytes(_data);
                        if (HasSampling) ApplySampling(_texture);
                    }
#else
                        _texture = TextureFromBytes(_data);
#endif

                return _texture;
            }
        }

#if HS1 // HS1: linked textures (HS1LinkedTextures). A missing one knows its hash but has no data.
        private string _hash;

        private TextureContainer() { }

        /// <summary>A linked texture whose file was not found: no data, no texture, hash kept so it can be saved again.</summary>
        public static TextureContainer CreateMissing(string hash)
        {
            return new TextureContainer { _hash = hash };
        }

        public bool IsMissing => _data == null;

        private bool _linear;

        /// <summary>
        /// Sample the image raw (no sRGB decode), like RendererEditor's "Bypass sRGB sampling". Studio renders in
        /// linear colour space, so this makes colour images lighter and is right for normal/mask maps.
        /// </summary>
        public bool Linear
        {
            get => _linear;
            set
            {
                if (_linear == value) return;
                Dispose();
                _linear = value;
            }
        }

        /// <summary>Same image, other sampling mode (shares the byte array).</summary>
        public TextureContainer WithLinear(bool linear)
        {
            if (_data == null) return CreateMissing(_hash);
            return new TextureContainer(_data) { _hash = _hash, _linear = linear, _filter = _filter, _aniso = _aniso, _wrap = _wrap };
        }

        // Animated GIF / APNG (HS1AnimatedTextures): -1 not checked yet, 0 still image, 1 animated.
        private int _animated = -1;
        private HSMaterialEditor.HS1AnimatedTextures.Player _player;
        private byte[] _firstFrame;

        public bool IsAnimated
        {
            get
            {
                if (_animated < 0) _animated = HSMaterialEditor.HS1AnimatedTextures.IsAnimated(_data) ? 1 : 0;
                return _animated == 1;
            }
        }

        /// <summary>Still PNG of the first frame of an animated image (cached), or null.</summary>
        public byte[] FirstFramePng
        {
            get
            {
                if (_firstFrame == null && IsAnimated) _firstFrame = HSMaterialEditor.HS1AnimatedTextures.FirstFramePng(_data);
                return _firstFrame;
            }
        }

        // Sampler settings (like RendererEditor's image properties); -1 leaves Unity's / the slot's own value.
        private int _filter = -1, _aniso = -1, _wrap = -1;

        /// <summary>FilterMode as int, or -1 for the default (bilinear).</summary>
        public int Filter => _filter;
        /// <summary>Anisotropic level 0-16, or -1 for the default.</summary>
        public int Aniso => _aniso;
        /// <summary>TextureWrapMode as int, or -1 to keep the wrap mode of the texture it replaces.</summary>
        public int Wrap => _wrap;
        public bool HasSampling => _filter >= 0 || _aniso >= 0 || _wrap >= 0;
        public bool SameSampling(int filter, int aniso, int wrap) => _filter == filter && _aniso == aniso && _wrap == wrap;

        /// <summary>Same image and linear mode, other sampler settings (shares the byte array).</summary>
        public TextureContainer WithSampling(int filter, int aniso, int wrap)
        {
            if (_data == null) return CreateMissing(_hash);
            return new TextureContainer(_data) { _hash = _hash, _linear = _linear, _filter = filter, _aniso = aniso, _wrap = wrap };
        }

        /// <summary>Sets the sampler settings on a container that has no texture built yet (loading).</summary>
        public void InitSampling(int filter, int aniso, int wrap)
        {
            Dispose();
            _filter = filter;
            _aniso = Mathf.Clamp(aniso, -1, 16);
            _wrap = wrap;
        }

        /// <summary>Applies the sampler settings to a texture made from this container.</summary>
        public void ApplySampling(Texture tex)
        {
            if (tex == null) return;
            if (_filter >= 0) tex.filterMode = (FilterMode)_filter;
            if (_aniso >= 0) tex.anisoLevel = _aniso;
            if (_wrap >= 0)
            {
                tex.wrapMode = (TextureWrapMode)_wrap;
                MaterialEditorAPI.MaterialAPI.HS1LockWrap(tex, true);
            }
        }

        /// <summary>Hash of the image bytes (cached), or the saved hash of a missing texture.</summary>
        public string Hash
        {
            get
            {
                if (_hash == null && _data != null)
                    _hash = HSMaterialEditor.LinkedTextureStore.HashOf(_data);
                return _hash;
            }
        }
#endif

        /// <summary>
        /// Dispose of the texture data. Does not dispose of the byte array. Texture data will be recreated when accessing the Texture property, if needed.
        /// </summary>
        public void Dispose()
        {
            if (_texture != null)
            {
#if HS1
                MaterialEditorAPI.MaterialAPI.HS1LockWrap(_texture, false);
                if (_player != null) { HSMaterialEditor.HS1AnimatedTextures.Release(_player); _player = null; }
#endif
                UnityEngine.Object.Destroy(_texture);
                _texture = null;
            }
        }

        /// <summary>
        /// Read the specified file and return a byte array.
        /// </summary>
        /// <param name="filePath">Path of the file to load</param>
        /// <returns>Byte array with texture data</returns>
        private static byte[] LoadTextureBytes(string filePath)
        {
            return File.ReadAllBytes(filePath);
        }

        /// <summary>
        /// Convert a byte array to Texture2D.
        /// </summary>
        /// <param name="texBytes">Byte array containing the image</param>
        /// <param name="format">TextureFormat</param>
        /// <param name="mipmaps">Whether to generate mipmaps</param>
        /// <returns></returns>
        private static Texture TextureFromBytes(byte[] texBytes, TextureFormat format = TextureFormat.ARGB32, bool mipmaps = true)
        {
            if (texBytes == null || texBytes.Length == 0) return null;

            //LoadImage automatically resizes the texture so the texture size doesn't matter here
            var tex = new Texture2D(2, 2, format, mipmaps);
            tex.LoadImage(texBytes);

            RenderTexture rt = new RenderTexture(tex.width, tex.height, 0);
            rt.useMipMap = mipmaps;
#if HS1 // HS1: keep the active render target and free the source texture
            RenderTexture active = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = active;
            UnityEngine.Object.Destroy(tex);
#else
            RenderTexture.active = rt;
            Graphics.Blit(tex, rt);
#endif

            return rt;
        }

#if HS1
        // TextureFromBytes for Linear: a linear Texture2D blitted into a linear RenderTexture keeps the raw values.
        private static Texture HS1LinearTextureFromBytes(byte[] texBytes, bool mipmaps = true)
        {
            if (texBytes == null || texBytes.Length == 0) return null;

            var tex = new Texture2D(2, 2, TextureFormat.ARGB32, mipmaps, true);
            tex.LoadImage(texBytes);

            RenderTexture rt = new RenderTexture(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            rt.useMipMap = mipmaps;
            RenderTexture active = RenderTexture.active;
            Graphics.Blit(tex, rt);
            RenderTexture.active = active;
            UnityEngine.Object.Destroy(tex);

            return rt;
        }
#endif
    }
}
