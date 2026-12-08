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
- **Center Vision Cone & F-35 See-Through Cockpit (Optional)**: Enable `CenterLimitEnabled` to confine VISR to a forward view cone; in cockpit view, non-glass opaque aircraft structures (fuselage, canopy frame, glare shield/dashboard, MFD bezel, etc.) can become semi-transparent see-through windows while keeping canopy glass and windshields completely clear.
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

---

## Expected Gameplay Balance Impact

- Players using this mod gain extra situational awareness in **low-visibility conditions (heavy fog, cloud layers, etc.)**, which is the intended feature. No radar, sensor locking, weapon performance, damage or detection-range logic is altered; VISR only draws an outline/fill overlay over geometry the client already has.
- **`Limited` is the default mode and is datalink-gated.** Enemy aircraft, ships, ground vehicles and missiles are only drawn while the player's own faction `FactionHQ.trackingDatabase` holds a live contact for them — the same four-second freshness window the game itself uses for `FactionHQ.IsTargetBeingTracked`. Undetected and stale contacts are never rendered, so VISR cannot reveal more than the aircraft's own sensors and datalink already know. Enemy **and** neutral buildings are hidden outright until the datalink holds a live contact for them — no neutral-colour fallback — and only friendly structures are always drawn. Airbase static props carry no per-object track, so in this mode only your own base structures keep the building channel; every other airbase structure is drawn as fixed infrastructure — the same `Static` channel used for roads and terrain props — instead of a faction colour.
- **Multiplayer is always `Limited` — for host and guest alike.** Any networked session pins VISR to `Limited`, the mode entry is locked while connected, and the configured mode is restored when the session ends. This is a flat rule rather than a host check, so no player can claim an exemption.
- **`Boost` mode is the classic full-scene overlay and is a single-player feature.** When it is active the HUD reads `VISR-Boost`; the default `Limited` mode keeps the plain `VISR` badge.
- **Diagnostic tools are not part of the release build.** Mask debug, force-unit redraw, the mask-all bypass and the on-disk unit dump are compiled only into development builds (`tools/build.ps1 -Dev`); the release DLL contains no trace of them. Development builds expose them without any unlock step, so they can be used for testing in single player and in a local multiplayer session alike.

---

## Expected Performance Impact

- **With VISR active**: Expect roughly a **5% – 30% FPS reduction** depending on unit count in view and camera angle.
- **Author benchmark reference**:
  - **Hardware**: AMD Ryzen 9 7945HX with Radeon / NVIDIA GeForce RTX 4060 Laptop GPU
  - **Conditions**: *Escalation* mission, `2560×1440` resolution, FPS cap Off, High graphics settings
  - **Measured result**: Minimum FPS **stays at or above 60 FPS**
- **With VISR off**: Toggling VISR off via hotkey or the radial menu completely skips all VISR render passes with **zero performance impact**.

---

## Requirements

| Component | Requirement |
| --- | --- |
| Game | *Nuclear Option* (Unity `2022.3.62f2c1`, URP) |
| Mod Loader | BepInEx `5.4.23+` (**BepInEx 5.x only; 6.x is not supported**) |
| Platform | Windows x64 / Direct3D 11 |
| Config UI (Recommended) | `BepInEx.ConfigurationManager` (press `F1` in-game) |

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

## Default Settings (`1.0.2(45)`)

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
| | `CenterLimitEnabled` / `Angle` | `false` / `52.3` | Constrain VISR to a center view cone |
| | `CenterLimitCockpitOverlay` / `Opacity` | `true` / `0.23` | F-35 cockpit see-through toggle & opacity over non-glass parts |
| `6. Performance` | `HiZOcclusionCulling` | `false` | Optional GPU Hi-Z occlusion culling for distant geometry |
| | `PropMaxDistance` / `BuildingMaxDistance` | `30000` / `30000` | Max draw distance (metres, `0 = unlimited`) for props / buildings |
| | `MinDetailPixels` | `1.2` | Minimum projected radius (px, `0 = disabled`) for static clutter |
| | `UnitMaxDistance` / `UnitMinDetailPixels` | `0` / `0` | Active unit distance & pixel thresholds (`0 = disabled` for pop-free tracking) |
| | `ExperimentalConeCulling` | `false` | Experimental CPU cone culling (can pop on close objects) |
| `99. Debug` | `MaskDebug` / `MaskAll` / `ForceUnits` / `ExportUnitsKey` | `false` / `F8` | **Development builds only** (`tools/build.ps1 -Dev`). Not present in the release DLL; in dev builds they are available immediately (no unlock code) |

---

## Building from Source

Prerequisites: .NET SDK, BepInEx 5, Unity **`2022.3.62f2c1`**, and a *Nuclear Option* installation (for game assemblies).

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
├── unity/                     Unity 2022.3.62f2c1 shader & compute shader project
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
