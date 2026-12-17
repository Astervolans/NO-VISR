<p align="center">
  <img src="docs/assets/logo.jpg" width="220" alt="NO-VISR Logo">
</p>

<h1 align="center">NO-VISR</h1>

<p align="center">
  Client-side <strong>VISR (Enhanced Visual Outline Overlay)</strong> Mod for <em>Nuclear Option</em> (BepInEx 5 + URP)
</p>

<p align="center">
  <strong>English</strong> | <a href="README.zh-CN.md">简体中文</a>
</p>

---

## Overview

**NO-VISR** adds an electro-optical / helmet-mounted display (HMD / VISR) style real-time edge outline and scene fill overlay to *Nuclear Option*:

- **Dual Colour Modes**:
  - **Full Color (`FullColor`, default)**: Classifies all broad units (buildings, air, sea, and ground units) into three faction groups (**Friendly / Enemy / Neutral**), with independent styling for terrain, static props, coastlines, and sky.
  - **Monochrome (`Monochrome`)**: Applies a unified outline colour paired with separate solid object and sky fill tints.
- **Center Vision Cone & F-35 See-Through Cockpit (default on)**: `CenterLimitEnabled` is on by default and confines VISR to a forward view cone — turn it off in `5. Effects` for a full-screen overlay. In cockpit view, non-glass opaque aircraft structures (fuselage, canopy frame, glare shield/dashboard, MFD bezel, etc.) can become semi-transparent see-through windows while keeping canopy glass and windshields completely clear.
- **Transparent Material Isolation**: Glass, light decals/cards, clouds, exhaust plumes, and particle effects never occlude or pick up outlines.
- **Collapsible F1 Config Menu**: Organised sections inside `BepInEx.ConfigurationManager` with live sliders, colour swatches, and hex input.
- **Native Keybind & Custom Radial Menu Icon**: Registers `Toggle VISR` directly into *Nuclear Option*'s native `Options -> Controls` bindings (default `K`) and injects a dedicated `VISR` icon into the radial menu (embedded in `NOVISR.dll`, no extra image files needed).

---

## Showcase

| # | Feature | Preview |
| :---: | --- | :---: |
| **1** | **Full Color (`FullColor`)** — Distant terrain contours and 3-faction (Friendly / Enemy / Neutral) outlines | ![Screenshot 1 — Full Color Mode](docs/assets/screenshots/01-fullcolor.jpg) |
| **2** | **Monochrome (`Monochrome`)** — Unified outline hue and fill tint | ![Screenshot 2 — Monochrome Mode](docs/assets/screenshots/02-monochrome.jpg) |
| **3** | **Center Cone Limit (`CenterLimit`) & F-35 See-Through Cockpit** — Adjustable see-through over opaque cockpit geometry while glass stays crystal clear | ![Screenshot 3 — Center Limit & Cockpit See-Through](docs/assets/screenshots/03-cockpit-seethrough.jpg) |
| **4** | **Low-Visibility Contrast** — Dense fog / cloud penetration comparison (Left: VISR Off; Right: VISR On) | ![Screenshot 4 — Low Visibility Comparison](docs/assets/screenshots/04-low-visibility.jpg) |
| **5** | **Radial Menu `VISR` Icon** — Native `Options -> Controls` binding support (default hotkey: `K`) | ![Screenshot 5 — Radial Menu Icon](docs/assets/screenshots/05-radial-menu.jpg) |
| **6** | **F1 Collapsible Configuration Menu** — Live tuning inside `ConfigurationManager` | ![Screenshot 6 — F1 Configuration Menu](docs/assets/screenshots/06-f1-config-menu.png) |
| **7–8** | **Datalink-driven reveal (`Limited` mode)** — Fig. 7: before the enemy base is lit up; Fig. 8: after it is lit up | Fig. 7 — before the enemy base is lit up: unknown neutral and enemy buildings stay hidden<br>![Screenshot 7 — Limited: before detection](docs/assets/screenshots/07-limited-before-datalink.jpg)<br>Fig. 8 — after the enemy base is lit up<br>![Screenshot 8 — Limited: after detection](docs/assets/screenshots/08-limited-after-datalink.jpg) |

---

## Expected Gameplay Balance Impact

- Players using this mod gain extra situational awareness in **low-visibility conditions (heavy fog, cloud layers, etc.)**, which is the intended feature. No radar, sensor locking, weapon performance, damage or detection-range logic is altered; VISR only draws an outline/fill overlay over geometry the client already has.
- **`Limited` is the default mode and is datalink-gated.** Enemy aircraft, ships, ground vehicles and missiles are only drawn while the player's own faction `FactionHQ.trackingDatabase` holds a live contact for them — VISR calls the game's own `FactionHQ.IsTargetBeingTracked` directly. Undetected or stale contacts are never rendered, so VISR cannot reveal more than the aircraft's own sensors and datalink already know. Enemy **and** neutral buildings are only shown once the datalink holds a live contact; before that they are hidden outright (no neutral-colour fallback), and friendly structures are always drawn. Airbase static props have no independent track: only your own base structures keep the building channel, and every other airbase structure is drawn as fixed infrastructure (the `Static` channel shared with roads and terrain props) instead of a faction colour. As a result, the mod never provides more situational information than the in-game HUD.
- **Multiplayer is always `Limited` — for host and guest alike.** Any networked session pins VISR to `Limited`, the mode entry is locked while connected, and the previously configured mode is restored when the session ends. This is a flat rule rather than a host check, so no player can claim an exemption. The only balance risk in multiplayer is improved terrain awareness in bad weather, which is negligible — other client-side mods (such as NOXMFD's TGP IR window) offer similar or better capability.
- **`Boost` mode is the classic full-scene overlay and is a single-player feature.** When it is active the HUD reads `VISR-Boost`.

---

## Expected Performance Impact

- **With VISR active**: Expect roughly a **5% – 30% FPS reduction** depending on unit count in view and camera angle, with potentially larger drops under extreme load.
- **Performance options now scale CPU work, not just draw calls.** A spatial grid pre-culls static props/buildings, terrain tiles and stationary unit groups by the main-camera frustum and configured distance, so off-screen targets are never visited; static transforms are cached and the periodic scene/cockpit scans run on throttled timers. **`TerrainMaxDistance`** controls the terrain mesh pass itself, which is the largest remaining fixed cost; set it in `6. Performance` when you need a clearly measurable gain at very short distances.
- **1.0.6 static `DrawRenderers` lane**: eligible solid static map targets are drawn through `ScriptableRenderContext.DrawRenderers` with a rendering-layer whitelist instead of the per-frame managed static traversal; mixed-material, static-batched and partial-LOD targets fall back to the legacy per-submesh path. Compared with 1.0.5 on the same scene, FPS improved from about **60 → 73 FPS**.
- **Author benchmark reference**:
  - **Hardware**: AMD Ryzen 9 7945HX with Radeon Graphics / NVIDIA GeForce RTX 4060 Laptop GPU
  - **Conditions**: *Escalation* mission, `2560×1440` resolution, FPS cap Off, High graphics settings
  - **Measured result**: Minimum FPS **stays at or above 60 FPS**
- **With VISR off**: Toggling VISR off via hotkey or the radial menu completely skips all VISR render passes with **zero performance impact**.

---

## Requirements

| Component | Requirement |
| --- | --- |
| Game | *Nuclear Option* 0.35+ (Unity 6 / `6000.3.28f1`, URP 17 Render Graph) |
| Mod Loader | BepInEx `5.4.23+` (**BepInEx 5.x only; 6.x is not supported**) |
| Platform | Windows x64 / Direct3D 11 |
| Config UI (Recommended) | `BepInEx.ConfigurationManager` (press `F1` in-game) |

### Known Issues

Some reports indicate the mod may fail to load under **BepInEx `5.4.26`**. It has not been reproduced yet and needs further investigation.

Releases before **1.0.3** shipped a shader bundle with Direct3D 11 programs only, so the overlay did nothing when the game ran Direct3D 12 (DLSS mod or `-force-d3d12`) or Vulkan (`-force-vulkan`). 1.0.3 and newer include Direct3D 11, Direct3D 12 and Vulkan programs.

---

## Installation & Usage

1. Install BepInEx 5 into your *Nuclear Option* directory and launch the game at least once to initialize `BepInEx/plugins/`.
2. If upgrading from the old prototype, remove `BepInEx/plugins/NOBNV/` first to avoid conflicts.
3. Extract the `NOVISR/` folder from the release `.zip` directly into `BepInEx/plugins/` (or copy the files from `dist/`):

   ```text
   Nuclear Option/BepInEx/plugins/NOVISR/
   ├── NOVISR.dll
   └── novisr.shaders
   ```

   > Optional: place a custom `visr-icon.png` alongside `NOVISR.dll` to override the radial menu icon; by default the icon is embedded inside `NOVISR.dll` and `nightvis-icon.png` is no longer generated.

4. In-game controls:
   - **Toggle Hotkey**: Press `K` to toggle VISR (rebindable in `Options -> Controls` under `Toggle VISR`).
   - **Radial Menu**: Select `VISR` from the main radial menu.
   - **F1 Menu**: Open ConfigurationManager to adjust colours, outline width, `CenterLimit`, cockpit see-through opacity, and culling parameters in real time.
   - **Config File**: `BepInEx/config/com.astervolans.novisr.cfg`.

---

## Default Settings (`1.0.7(59)`)

| Section | Setting | Default | Description |
| --- | --- | --- | --- |
| `1. General` | `Enabled` | `true` | Master enable switch |
| | `StartEnabled` | `false` | Automatically activate VISR on mission start |
| | `ShowHud` | `true` | Top-left VISR active indicator |
| | `ColorMode` | `FullColor` | `FullColor` (faction colours) / `Monochrome` (unified outline) |
| | `Mode` | `Limited` | `Limited` (datalink-gated, default) / `Boost` (full scene, single-player only; multiplayer always forces `Limited`) |
| `2. Shared Style` | `Width` | `0.89` | Outline thickness in screen pixels (`0.5–6.0`) |
| | `Intensity` | `0.42` | Outline brightness multiplier (`0–5.0`) |
| `3. Monochrome` | `OutlineColor` / `ObjectColor` / `SkyColor` | `#4CE6FF` / `#0F4773` / `#0D2985` | Outline, solid object fill, and sky fill colours |
| | `ObjectStrength` / `SkyStrength` | `0.18` / `0.16` | Fill strength for solids and sky |
| `4. Full Color - Environment` | `Terrain*` / `Static*` / `CoastOutline` / `SkyFill` | Green / Cyan / Navy presets | Terrain, static props, coastline, and sky colours & strengths |
| `4. Full Color - Units` | `Friendly*` / `Enemy*` / `Neutral*` | Blue / Red / Grey presets | Broad unit/building outline and fill colours by faction |
| | `FillStrength` | `0.14` | Interior fill strength for units and buildings |
| `5. Effects` | `NoiseEnabled` / `Strength` | `false` / `1.0` | Night-vision style animated grain |
| | `CenterLimitEnabled` / `Angle` | `true` / `52.3` | Constrain VISR to a center view cone (default on) |
| | `CenterLimitCockpitOverlay` / `Opacity` | `true` / `0.23` | F-35 cockpit see-through toggle & opacity over non-glass parts |
| `6. Performance` | `HiZOcclusionCulling` | `true` | GPU Hi-Z occlusion culling for distant geometry |
| | `TerrainMaxDistance` | `0` | Maximum terrain draw distance in metres (`0 = unlimited`); lowering it removes the largest mesh pass |
| | `PropMaxDistance` / `BuildingMaxDistance` | `30000` / `30000` | Max draw distance (metres, `0 = unlimited`) for props / buildings |
| | `MinDetailPixels` | `2.5` | Minimum projected radius (px, `0 = disabled`) for static clutter and scenery |
| | `UnitMaxDistance` / `UnitMinDetailPixels` | `40000` / `2.5` | Active unit distance & pixel thresholds (`0 = disabled`) |
| | `ExperimentalConeCulling` | `false` | Experimental CPU cone culling (can pop on close objects) |

---

## Building from Source

Prerequisites: .NET SDK, BepInEx 5, the Unity 6 editor installed at `E:\Unity\Editor\Unity.exe`, and a *Nuclear Option* installation (for game assemblies).

```powershell
# 1. Build Shader & ComputeShader AssetBundle (outputs unity/Build/novisr.shaders)
.\tools\build-shaders.ps1

# 2. Build plugin DLL and stage release files in dist/
.\tools\build.ps1
```

Outputs in `dist/`:

```text
dist/
├── NOVISR.dll        # embeds visr-icon.png
├── NOVISR.pdb
├── NOVISR.deps.json
├── novisr.shaders    # Depth / DepthIndirect / Mask / Composite / Probe / HiZCulling
└── SHA256SUMS
```

---

## Repository Structure

```text
.
├── src/NOVISR/                Plugin C# source (Core / Rendering / Targets / UI / Resources)
├── unity/                     Unity 6 (6000.0.28f1) shader & compute shader project
├── tools/                     Build scripts (build-shaders.ps1 / build.ps1)
├── dist/                      Built binaries and SHA256SUMS
├── docs/                      Design notes, architecture docs, logo & showcase screenshots
├── archive/proto-0044-approx/ Read-only archive of early prototype
├── CHANGELOG.md               Version history
├── LICENSE                    MIT License
├── README.md                  English documentation (default)
└── README.zh-CN.md            Simplified Chinese documentation
```

---

## License & Acknowledgements

- Plugin source code and shaders are licensed under the **MIT License**; see [`LICENSE`](LICENSE).
- *Nuclear Option* is © Shockfront Studios; this repository contains no game assets or decompiled game code.
- BepInEx is © BepInEx team (LGPL-2.1), referenced at compile time only.
- Early prototype concepts drew inspiration from [Boscali Summer](https://github.com/GrabowMar/Boscali-Summer) (MIT).
- Assisted in development with **Deepseek V4.1 Flash** and **Gemini 4 Hydrogen**.
