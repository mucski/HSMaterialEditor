# HSMaterialEditor

A port of [Material Editor](https://github.com/IllusionMods/KK_Plugins) (by DeathWeasel / IllusionMods) to **Honey Select Studio NEO**.

Edit the materials of Studio items and characters in-game: colors, float values, textures, texture offset/scale, shaders, render queue and renderer settings. Edits are saved with the scene.

Based on Material Editor 3.1.24.

## Requirements

- Honey Select with Studio NEO and the IPA plugin loader
- `0Harmony.dll` (Harmony 1.2) in `Plugins`
- HSExtSave (Joan6694) in `Plugins` - used to store the edits in scene files
- Optional: Timeline (Joan6694), for keyframing material values
- `HSUIKit.dll` (included) - the UI library the Material Editor window is built with
  ([HSUIKit](https://github.com/mucski/HSUIKit))

## Installation

Copy the contents of the zip into your game folder:

- `Plugins\HSMaterialEditor.dll` and `Plugins\HSUIKit.dll`
- `UserData\MaterialEditor\ShaderPacks\HS1Example\` - the example shader pack (optional)

If you already have an `HSUIKit.dll` from another plugin, keep the newer one: right-click the file > Properties >
Details > File version. A file without a version there is older than 1.0.0.

## Usage

Select an item or a character in the Workspace list and click the Material Editor button in the Workspace toolbar.

- **Items**: every renderer of the item is listed with its settings and the materials it uses. Click a header to fold
  it; the buttons at the top fold or unfold everything. A material used by several renderers carries a "shared" badge.
- **Characters**: use the dropdown at the top of the window to switch between the body, each clothing slot, hair and
  accessories.
- A changed value is highlighted and gets a reset button next to it.
- Textures show a thumbnail (click it for a larger preview) and can be exported and imported (PNG). Renderers can be
  exported as OBJ or as a UV map.
- Drag a number's name to scrub it. The filter box at the top narrows the list down by renderer or material name
  (comma-separated).
- The original Material Editor window is still available: set `UseKitUI=False` in `UserData\modprefs.ini`, section
  `[HSMaterialEditor]`.

### Imported textures: embedded, linked or shared

The Import texture dialog opens in `UserData\MaterialEditor` and then remembers the last folder you used.

By default an imported texture is stored inside the scene file (**Embedded**), so the scene works anywhere,
but every different image makes the scene file bigger. The switch at the bottom of the Material Editor window can
change this to **Linked folder**: when you save a scene, each imported image is written once to
`UserData\MaterialEditor\_LocalTextures` (named `ME_LocalTex_<code>.png`) and the scene only keeps a reference.
Scenes stay small and images used in several scenes are stored once. This applies to items and to characters saved in
the scene. The setting is remembered (`TextureSaveMode` in `UserData\modprefs.ini`, section `[HSMaterialEditor]`;
`LinkedTexturePath` can point to another folder).

- **Sharing a scene**: a linked texture only shows on a PC that has the file. Before sharing, click **Pack textures
  into scene** (this switches back to Embedded) and save the scene again; every linked texture is then stored inside it.
- **Missing file**: if a linked file isn't found, the log names it and a message appears; the material keeps its
  original texture, and the link stays in the scene when you save it, so copying the file back later restores it.
- **Older versions** of this plugin don't know linked textures: they show those materials with their original texture
  (texture offset/scale edits on those slots are skipped too), and if such a version saves the scene, the links are
  lost. Embedded textures work in every version.
- Don't delete files from `_LocalTextures` while scenes still use them; there is no automatic clean-up.

**Shared in scene** is the third choice. Embedded stores an image again for every character that uses it (five copies of
a character carry five copies of their textures). Shared stores each image only once inside the scene file, however
many characters and items use it, so the scene still works anywhere and stays smaller. Older versions of this plugin
load such a scene without those textures (as with linked textures, the materials keep their originals). Character
cards saved on their own are always embedded.

### Removing a texture, Colour or Linear

- **Remove** (next to Import, or right-click the thumbnail) sets the slot to no texture. It is saved with the scene;
  Reset brings the original texture back. Older versions of this plugin ignore the removal and show the original.
- **Right-click an imported texture's thumbnail** to choose **Colour (sRGB)** (the default) or **Linear (like
  RendererEditor)**. Studio renders in linear colour space: Colour decodes the image as a colour picture, Linear uses
  the raw values, which is right for normal maps and masks and makes colour images look lighter, the way
  RendererEditor shows them. The choice is saved with the scene; older versions show the texture as Colour. Only
  imported textures can be switched (the game's own textures can't be re-read). Copy/paste of edits pastes the
  texture as Colour.

### Animated textures (GIF, APNG)

**Import…** also accepts animated GIF and APNG files. The texture plays in a loop at the file's own speed on every
material that uses it. Colour/Linear and Sampling work as for any imported texture. The scene keeps the original
file, in all three save modes. Older versions of this plugin show the first frame as a still image (in Embedded saves).
Every frame stays in video memory while the texture is in use, so long or large animations take a lot of it.

### Texture sampling (filter, aniso, wrap)

Right-click an imported texture's thumbnail and choose **Sampling…** to set, like RendererEditor's image properties:

- **Filter:** Point (sharp pixels), Bilinear, Trilinear (smoother at a distance).
- **Anisotropic level** 1-16: keeps the texture sharp on surfaces seen at a shallow angle, such as floors.
- **Wrap:** Repeat (tiles) or Clamp (edge pixels stretch, no tiling seams).

**Default** (and aniso 0) leaves the setting as Material Editor always had it. The settings belong to the texture,
are saved with the scene, and the row's info shows them. Older versions of this plugin ignore them. Only imported
textures can be changed.

### Skinned renderer options

Skinned renderers (characters, clothes, hair, posable items) have two more switches under the renderer:

- **Update When Off-Screen** keeps the mesh updating while it is outside the camera view. Turn it on if a part
  vanishes or flickers at the screen edge (its bounds stop following the pose).
- **Recalculate Normals** rebuilds the mesh's shading normals from its own shape. It can fix dark patches or hard
  edges on ported meshes with broken normals; it does nothing useful on meshes that are already fine. Reset puts the
  original mesh back.

Both are saved with the scene; older versions of this plugin ignore them.

### Shader properties that aren't listed

Material Editor shows the properties listed for each shader. A shader without a list of its own (most mod shaders)
is checked against about 170 known property names (the ones RendererEditor knows, such as `_Anisotropy`,
`_AnisoAngle` or `_GlossAniso`, plus every name from the game's shaders); the ones it really has are shown. Some mod
shaders have a built-in entry, such as Pupalup's HSStandard (Four Colors). Extra properties are shown after the
listed ones, and edits to them are saved in scenes like any other edit.

To add more names, edit `UserData\MaterialEditor\extra_properties.xml` (created on first start, with examples) and
restart the game. A property directly inside `<Properties>` is checked on every material (game shaders included);
one inside a `<Shader Name="...">` entry only on materials using that shader. Keywords can't be detected, so they
need a shader entry. Lines that can't be read are skipped and reported in the log.

```xml
<Properties>
  <Property Name="_MyGlossStrength" Type="Float" Range="0,2" />
  <Shader Name="HSStandard">
    <Property Name="_MY_KEYWORD" Type="Keyword" />
  </Shader>
</Properties>
```

### Timeline

Click the name of a property in the Material Editor window (it turns cyan) to select it, then add the matching "Material Editor" interpolable in Timeline.

Supported: float and color properties, texture offset/scale, shader, render queue, renderer enabled, shadow casting mode and receive shadows. Timeline only lists the interpolables of the object selected in the Workspace.

### Keyboard shortcuts (Studio)

| Keys | Action |
|---|---|
| N | Paste copied edits onto the selected items |
| Ctrl+M / Alt+M / Ctrl+Alt+M | Disable / enable / reset shadow casting on the selected items |
| Ctrl+N / Alt+N / Ctrl+Alt+N | Disable / enable / reset receive shadows on the selected items |

Shortcuts and window size can be changed in `UserData\modprefs.ini`, section `[HSMaterialEditor]`.

## Shader packs

New shaders can be added as shader packs: folders in `UserData\MaterialEditor\ShaderPacks\`. Their shaders show up in
the shader list as `Custom/<PackId>/<Name>`. An example pack (HS1 Example Shaders) and the Unity 5.3.5 export tool for
making packs are included; see `README_ShaderPacks.md` for installing, making packs and the game's limits.

## Notes and limitations

- Studio only; there is no character maker integration.
- Shaders are listed from a property list built from Honey Select's own shaders. A shader is loaded on demand from the game files that contain it; shaders that can't be found on your install are hidden from the list.
- Mod shaders that aren't in the list still show their properties, but may be missing some.
- Outfit (clothes) files saved from Studio don't carry Material Editor edits (HSExtSave only writes that data from the main game). Edits made in Studio are saved in the scene.
- Material Editor scene data is not compatible with Material Editor for other games.
- Swapping textures and shader keywords can't be keyframed in Timeline yet.

## Changes

- **0.4.0** - Mod shaders without an entry of their own show every known property they have (RendererEditor's
  names, such as the anisotropy ones, plus the game shaders' names). More names can be added in
  `UserData\MaterialEditor\extra_properties.xml`. Built-in entry for Pupalup's HSStandard (Four Colors) shader:
  extra colour slots, colour mask, extra detail layers and the anisotropy settings (ANISO_ON switches it on).
- **0.3.0** - Imported textures can be saved embedded (as before), in a linked folder, or shared once per scene
  (smaller scenes when the same image is used many times). Animated GIF and APNG textures. Remove a texture,
  Colour/Linear switch and per-texture filter, anisotropic level and wrap mode (thumbnail right-click menu). Update
  When Off-Screen and Recalculate Normals for skinned renderers. The import dialog opens in the last used folder.
  Fixes from the original Material Editor: keyword paste, broken texture entries, and OBJ export with the baked
  mesh and world position options. Fixed the Receive Shadows reset value. Needs HSUIKit 1.7.1 or newer (1.8.1 included).
- **0.2.0** - New Material Editor window (folding renderer and material groups, texture thumbnails, scrubbable
  numbers). Shader packs: add new shaders from `UserData\MaterialEditor\ShaderPacks\`, with an example pack and a
  Unity 5.3.5 export tool for making packs. One "Shader not found" message when a scene uses a shader that isn't
  installed. Texture reset restores the original texture right away. Character edits of the body material can be
  found and reset from both the body and the clothing that carries a copy of the body. Reset also works when the
  original shader comes from a mod that replaces shaders.
- **0.1.1** - Fixed the game hitching while the Material Editor window is dragged, and the delay when it opens. Faster check of which shaders are available.
- **0.1.0** - First release.

## Building

Visual Studio 2019+ / MSBuild, .NET Framework 3.5 target. Clone [HSUIKit](https://github.com/mucski/HSUIKit) next
to this repository and build it first:

```
msbuild ..\HSUIKit\HSUIKit.csproj /p:Configuration=Release /p:HSDir="C:\path\to\HoneySelect"
msbuild HSMaterialEditor.csproj /p:Configuration=Release /p:HSDir="C:\path\to\HoneySelect"
```

`HSDir` must point to a Honey Select install (references are taken from `StudioNEO_64_Data\Managed` and `Plugins`).

`Tools\extract_shader_xml.py` regenerates `Resources\hs1_shaders.xml` from a Honey Select install (needs [UnityPy](https://github.com/K0lb3/UnityPy)).

`Tests\` (a console program) covers the shader pack reader; `ShaderPackKit\` holds the Unity 5.3.5 export tool and the
example pack's source.

Source layout: `Upstream\` holds the original Material Editor source, with Honey Select changes inside `#if HS1` blocks. `Compat\` contains small stand-ins for the BepInEx, KKAPI, ExtensibleSaveFormat and MessagePack APIs the original uses.

## Credits and license

- Material Editor: DeathWeasel and the IllusionMods contributors - https://github.com/IllusionMods/KK_Plugins
- HSExtSave and Timeline: Joan6694
- GIF decoding: mgGif by Gwaredd Mountain (MIT, `Upstream\ThirdParty\mgGif\LICENSE.txt`); APNG decoding: LibAPNG by
  Amemiya (MIT, `Upstream\ThirdParty\LibAPNG\LICENSE.txt`), both as used by the original Material Editor

Licensed under the GNU General Public License v3.0, the same as the original Material Editor. See `LICENSE`.
HSUIKit is included under the same license; source: https://github.com/mucski/HSUIKit. This plugin's source:
https://github.com/mucski/HSMaterialEditor.
