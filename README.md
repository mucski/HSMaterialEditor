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

Licensed under the GNU General Public License v3.0, the same as the original Material Editor. See `LICENSE`.
HSUIKit is included under the same license; source: https://github.com/mucski/HSUIKit. This plugin's source:
https://github.com/mucski/HSMaterialEditor.
