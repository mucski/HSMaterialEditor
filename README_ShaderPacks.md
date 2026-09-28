# Shader packs for HSMaterialEditor

A shader pack adds new shaders to Honey Select Studio NEO. Once installed, its shaders appear in Material Editor's
shader list and can be applied to any item, clothing, hair or body part, like the game's own shaders.

## Installing a pack

1. Unzip the pack so its folder sits here:
   ```
   <game>\UserData\MaterialEditor\ShaderPacks\<PackId>\
       pack.xml
       <packid>.unity3d
   ```
2. Start (or restart) Studio NEO.
3. In Material Editor, open a material's shader list: the pack's shaders are listed as `Custom/<PackId>/<Name>`.

Scenes and character cards save only the shader's name. When you share a scene, the other person needs the same pack.
Without it the scene still loads normally: those materials keep their original shader, and Material Editor shows one
"Shader not found" message listing the missing shaders.

The included **HS1 Example Shaders** pack (`HS1Example`) has two shaders:
- **Matcap Rim** - a matcap (a picture of a lit sphere) multiplied over the item's texture, plus an optional rim
  light. Looks the same under any lighting.
- **Toon Ramp** - lit by the scene's lights through a ramp texture, for a cel-shaded look.

## Making a pack

You need **Unity 5.3.5f1** exactly (Windows build support included).

1. Create a Unity 5.3.5f1 project and copy the `ShaderPackKit` folder into its `Assets` folder.
2. Put your shaders and the textures they use as defaults in one folder inside `Assets`
   (see `ShaderPackKit\Example` for a complete one).
3. Follow the naming rules:
   - Shader names: `Custom/<PackId>/<Name>`, where `<PackId>` is letters, digits or `_` (e.g. `Custom/MyToon/Soft`).
   - Property names start with `_` (`_Color`, `_MainTex`, `_Ramp`...).
   - Keywords start with `_` and are declared with `multi_compile`, e.g. `#pragma multi_compile __ _RIM_ON`.
   - Keep `_MainTex` and `_Color` as the names of the main texture and tint, so an item's own texture and color carry
     over when someone switches it to your shader.
4. Optional, one per shader: a **sample material** using the shader. Its colors, values, textures and enabled keywords
   become the pack's defaults. Without one, the defaults written in the shader's `Properties` block are used.
5. Edit > Project Settings > Player > Other Settings: the Windows graphics API list must contain **Direct3D11**
   (and **Direct3D9** if you want the pack to work for people running the game in DX9 mode).
6. Menu **HS1 > Export Shader Pack**: choose the folder, pack id, name, author, version and an output folder, then
   Export. Warnings (skipped properties, `shader_feature` use...) are shown after the export.
7. Copy the exported `<PackId>` folder into `UserData\MaterialEditor\ShaderPacks\` and test it in Studio. Zip that
   folder to share it.

## Why it works this way

These are limits of the game and its Unity version, not choices of the plugin:

- **Honey Select runs Unity 5.3.5.** AssetBundles built with any newer Unity version do not load, so packs must be
  built with 5.3.5f1.
- **Shaders are compiled when the pack is built, not in the game.** The pack contains compiled shader programs for
  the graphics APIs selected in Unity (Direct3D11, Direct3D9); the game cannot compile shader source.
- **Unity 5.3 cannot list a shader's properties while the game runs** (that ability arrived in Unity 2019.3). The
  exporter writes them to `pack.xml`, which is how Material Editor knows which sliders, colors and textures to show.
- **An AssetBundle file can only be open once.** Material Editor opens each pack the first time one of its shaders is
  used and keeps it open for the session, so a shader in use never disappears.
- **Shaders are found by name.** Two shaders with the same name would clash, so pack shaders must be named
  `Custom/<PackId>/...`. The game's own shaders always take priority, and if two packs contain the same name, the
  first pack (alphabetical folder order) wins.
- **The game's .NET 3.5 cannot read zip files.** Packs are plain folders; unzip them before use.
- **Scenes store only the shader name.** No extra data is saved, so scenes stay compatible with everyone. Someone
  without the pack sees the original shaders instead.
- **Every property and keyword needs a leading `_`.** Material Editor addresses every shader property as `_` + name,
  so properties or keywords without it cannot be edited.
- **Use `multi_compile` for keywords.** Unity strips `shader_feature` variants from a bundle unless a material inside
  the bundle enables them, so the toggle would do nothing in the game.
- **Vector properties are not editable.** Material Editor has fields for colors, numbers, textures and keywords only.
- **Pack defaults never replace what the item already has.** When a pack shader is applied, the item keeps its own
  color, values and textures wherever the old shader had the same property; only what was missing (a matcap, a ramp)
  gets the pack's default. Keywords are always set to the pack's default.
- **Lighting and effects are the shader's job.** A shader only looks right if it is written for Unity's forward or
  deferred rendering as Honey Select uses it; screen effects that read the G-buffer (e.g. HSLRE's SSAO or SSR) see
  whatever the shader writes there.

## Troubleshooting

Material Editor writes to `Plugins\Logs\HSPlugins.debug.log`; look for lines starting with `Shader packs:`.

- `couldn't open ... (built with a Unity version other than 5.3, or not a Windows bundle)` - rebuild the pack with
  Unity 5.3.5f1.
- `... is listed in <pack>'s pack.xml but not in its bundle` - the pack is out of date; export it again.
- `... already exists in HS1 or an earlier pack - skipped` - rename the shader.
- `no pack.xml - not a shader pack` - a folder in `ShaderPacks` without `pack.xml` (usually a pack unzipped one
  folder too deep).
