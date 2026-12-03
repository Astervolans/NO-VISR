# NOBNV — Nuclear Option Night Vision Terrain Fusion

A small BepInEx 5 mod for **Nuclear Option** that adds a thermal/fused night-vision
style **terrain silhouette** while night vision is active.

The effect is deliberately not a topographic contour overlay. It is a screen-space
silhouette: the line appears where **terrain meets sky** (mountain ridges, coastlines,
the horizon), exactly what you see from the cockpit.

## What it does

- Terrain is drawn into a depth-tested mask, so **models occlude it normally**.
- A full-screen shader samples that mask and the camera depth, and draws a glowing
  line on terrain pixels that have sky next to them.
- The composite is drawn **after transparents/clouds** and before URP post-processing:
  clouds and fog do not hide the outline, while the night-vision bloom and colour grade
  still apply to it.
- The effect exists **only while night vision is active**.

There is **no terrain pre-build and no GPU readback**; the mask is rendered every frame
with a simple unlit material. The old contour/edge-builder prototype has been removed.

## Requirements

- Nuclear Option (Steam, Unity 2022.3.62f2, URP)
- BepInEx 5.4.23 or newer (5.x, not BepInEx 6)
- Windows / Direct3D 11

## Install

1. Install BepInEx 5 into the game folder and run the game once.
2. Copy the contents of `dist/` into:

   ```
   Nuclear Option/BepInEx/plugins/NOBNV/
   ```

   The folder must contain both `NOBNV.dll` and `nobnv.shaders`.

3. Start the game, enter a mission, and turn night vision on.

## Configuration

The config file is `BepInEx/config/com.astervolans.nobnv.cfg`.
With [BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager)
installed, press **F1** in game.

| Key | Default | Meaning |
| --- | --- | --- |
| `General.Enabled` | `true` | Master switch. |
| `Outline.Tint` | `(0.40, 1.00, 0.60, 1.00)` | Line colour; the NVG grade/bloom is applied on top. |
| `Outline.Intensity` | `1.8` | HDR intensity. |
| `Outline.Width` | `1.6` | Line width in screen pixels. |
| `Outline.MaxDistance` | `15000` | Terrain farther than this is skipped in the mask. |
| `Outline.SkyDepth` | `0.985` | Depth factor treated as sky; raise if haze creates false edges. |
| `Debug.VerboseLogging` | `false` | Log terrain counts and mask draw counts. |

## Build

### Plugin

```powershell
dotnet build src/NOBNV/NOBNV.csproj -c Release -p:GameDir="C:\Path\To\Nuclear Option" -o dist
```

Or:

```powershell
./tools/build.ps1 -GameDir "C:\Path\To\Nuclear Option"
```

### Shader bundle

The shader bundle must be built once with the matching Unity Editor
(**2022.3.62f2**, changeset `7670c08855a9`):

```powershell
./tools/build-shaders.ps1 -UnityExe "C:\Program Files\Unity\Hub\Editor\2022.3.62f2\Editor\Unity.exe"
```

This writes `unity/Build/nobnv.shaders` and copies it to `dist/`.

The Unity project lives in `unity/`; it only contains the two shaders and the
AssetBundle build script. It does not contain or redistribute any Nuclear Option
assets.

## How it works

1. `TerrainFusionOutline` caches the map's terrain `MeshRenderer`s (identified by
   the game's `terrainMaterial` PhysicMaterial).
2. A `ScriptableRenderPass` at `AfterRenderingTransparents`:
   - renders those tiles into an R8 mask with the camera depth bound
     (`ZTest LEqual`), so models occlude the mask;
   - binds the camera colour/depth and blits a full-screen outline shader.
3. The shader draws a pixel when the mask says “terrain here” and a neighbour is
   sky (depth at/near the far plane). No CPU readback, no mesh processing.

## Status

Early prototype (`0.2.0`). The shader path replaced the earlier contour/wireframe
prototype because that approach could not show view-dependent mountain-vs-sky
silhouettes. Feedback and screenshots are welcome.

## Credits

- Nuclear Option by Shockfront Studios.
- BepInEx by the BepInEx team.
- The night-vision reference implementation and the idea of a depth-tested mask
  were informed by [Boscali Summer](https://github.com/GrabowMar/Boscali-Summer)
  (MIT); no Boscali code or assets are included here.

## License

MIT. See [LICENSE](LICENSE).