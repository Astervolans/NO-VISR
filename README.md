<p align="center">
  <img src="docs/assets/logo.jpg" width="220" alt="NO-VISR Logo">
</p>

<h1 align="center">NO-VISR</h1>

<p align="center">
  <em>Nuclear Option</em> 的 <strong>VISR（增强视觉轮廓叠加）</strong> 客户端 Mod（BepInEx 5 + URP）
</p>

---

## 简介

**NO-VISR** 为 *Nuclear Option* 提供类似光电/头盔显示（HMD / VISR）的实时轮廓线与场景填充叠加：

- **双配色模式**：
  - **全彩模式（`FullColor`，默认）**：广义单位（建筑、空中、水面、地面单位）按 **我方 / 敌方 / 中立** 三大阵营分色，地形、静态地物、海岸线与天空可独立配置。
  - **单色模式（`Monochrome`）**：全场景使用统一轮廓颜色，搭配独立的物体与天空填充色调。
- **视野中心圆锥限制 & F-35 透视座舱（可选）**：开启 `CenterLimitEnabled` 后，可将 VISR 限制在视野中心的圆锥区域内；在座舱视角下支持穿透本机所有不透明非玻璃结构（机身、座舱框、仪表台、机翼等），以可调透明度叠加显示外部地形与目标，同时保持座舱玻璃与挡风玻璃完全透明。
- **透明材质隔离**：玻璃、灯光贴图、云雾、尾焰与粒子特效不参与 VISR 遮挡或描边。
- **可折叠 F1 配置菜单 & HSL 调色器**：支持按分组逐级折叠的 ConfigurationManager 界面，所有颜色项均内置 **HSL（色相 / 饱和度 / 明度）滑块 + 色板预览 + Hex 输入**。
- **原生按键绑定 & 专属径向菜单图标**：`Toggle VISR` 直接注册到游戏原生 `Options -> Controls` 键位设置（默认 `V`），主径向菜单（Radial Menu）注入专属 `VISR` 图标（内置打包于 DLL 中，无需额外图片文件）。

---

## 效果展示

> 以下位置已预留截图占位与编号，待截图补充后对应替换到 `docs/assets/screenshots/`：

| 编号 | 展示内容 | 预览占位 |
| :---: | --- | --- |
| **图 1** | 全彩模式（`FullColor`）— 远景地形轮廓与三阵营（我方/敌方/中立）单位描边 | `<!-- [Screenshot 01: docs/assets/screenshots/01-fullcolor.png] -->` *（待补充：图 1 — 全彩模式效果）* |
| **图 2** | 单色模式（`Monochrome`）— 统一色相轮廓与填充风格 | `<!-- [Screenshot 02: docs/assets/screenshots/02-monochrome.png] -->` *（待补充：图 2 — 单色模式效果）* |
| **图 3** | 视野中心限制（`CenterLimit`）与 F-35 透视座舱叠加效果（非玻璃机身半透明透视、玻璃保持清晰） | `<!-- [Screenshot 03: docs/assets/screenshots/03-cockpit-seethrough.png] -->` *（待补充：图 3 — 中心视角限制与透视座舱）* |
| **图 4** | 低能见度环境（浓雾 / 云层穿行）下的轮廓增强对比 | `<!-- [Screenshot 04: docs/assets/screenshots/04-low-visibility.png] -->` *（待补充：图 4 — 浓雾/云层低能见度对比）* |
| **图 5** | 径向菜单专属 `VISR` 图标 & 游戏原生 Controls 按键绑定界面 | `<!-- [Screenshot 05: docs/assets/screenshots/05-radial-and-keybind.png] -->` *（待补充：图 5 — 径向菜单图标与原生改键）* |
| **图 6** | F1 可折叠配置菜单与 HSL 颜色选择器 | `<!-- [Screenshot 06: docs/assets/screenshots/06-f1-hsl-menu.png] -->` *（待补充：图 6 — F1 菜单与 HSL 调色器）* |

---

## 预期的对平衡性影响

- 使用本 Mod 的玩家可能在**低能见度（如浓雾、云层等）场景**下获得额外的视觉态势感知优势，这也是本 Mod 的主要核心功能；
- 本 Mod 不修改任何雷达、传感器索敌、武器性能、伤害或视距逻辑，仅基于场景几何体做视觉轮廓叠加，因此**对游戏整体平衡性影响极小**。

---

## 预期的性能影响

- **开启 VISR 时**：受当前画面内单位数量与观察视角影响，FPS 可能出现 **5% – 30%** 的下降；
- **作者测试场景实测参考**：
  - **测试硬件**：AMD Ryzen 9 7945HX with Radeon / NVIDIA GeForce RTX 4060 Laptop GPU
  - **测试条件**：*Escalation* 任务、`2560×1440` 分辨率、关闭帧率限制（FPS Cap Off）、图形设置高（High）
  - **实测表现**：最低 FPS **不低于 60 FPS**；
- **关闭 VISR 时**：仅需按下快捷键或通过径向菜单关闭 VISR 状态（`VISR off`），渲染通道完全跳过，**对游戏无任何性能影响**。

---

## 运行环境

| 组件 | 要求 |
| --- | --- |
| 游戏版本 | *Nuclear Option*（Unity `2022.3.62f2c1`，URP） |
| Mod 框架 | BepInEx `5.4.23+`（**5.x，不支持 6.x**） |
| 运行平台 | Windows x64 / Direct3D 11 |
| 配置界面（推荐） | `BepInEx.ConfigurationManager`（游戏内按 `F1` 打开） |

---

## 安装与使用

1. 在游戏目录安装 BepInEx 5 并至少启动一次游戏以生成 `BepInEx/plugins/`。
2. 如存在旧版原型目录 `BepInEx/plugins/NOBNV/`，请先删除避免冲突。
3. 将 `dist/` 中的以下文件复制到游戏目录 `BepInEx/plugins/NOVISR/`：

   ```text
   Nuclear Option/BepInEx/plugins/NOVISR/
   ├── NOVISR.dll
   └── novisr.shaders
   ```

   > 若需要自定义径向菜单图标，可在同目录额外放置 `visr-icon.png` 覆盖内置图标；默认已打包内置于 `NOVISR.dll` 中，且不会再自动生成 `nightvis-icon.png`。

4. 进入游戏后可通过以下方式操作：
   - **快捷键开关**：按 `V` 切换 VISR（可在游戏菜单 `Options -> Controls` 中修改 `Toggle VISR` 绑定）；
   - **径向菜单**：在主径向菜单中选择 `VISR`；
   - **F1 菜单**：调出配置界面实时调整配色（HSL）、线宽、中心视野限制、透视座舱透明度及裁剪参数；
   - **配置文件路径**：`BepInEx/config/com.astervolans.novisr.cfg`。

---

## 默认配置一览（`0.2.38`）

| 分组 | 配置项 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `1. General` | `Enabled` | `true` | Mod 总开关 |
| | `StartEnabled` | `false` | 进入任务时自动启用 VISR |
| | `ShowHud` | `true` | 左上角状态指示 |
| | `ColorMode` | `FullColor` | `FullColor`（全彩阵营分色） / `Monochrome`（单色统一轮廓） |
| `2. Shared Style` | `Width` | `0.89` | 轮廓线宽（像素，`0.5–6.0`） |
| | `Intensity` | `0.42` | 轮廓亮度乘数（`0–5.0`） |
| `3. Monochrome` | `OutlineColor` / `ObjectColor` / `SkyColor` | `#4CE6FF` / `#0F4773` / `#0D2985` | 单色模式下的轮廓、物体填充与天空填充颜色（F1 使用 HSL 调节） |
| | `ObjectStrength` / `SkyStrength` | `0.18` / `0.16` | 单色模式下物体与天空填充强度 |
| `4. Full Color - Environment` | `Terrain*` / `Static*` / `CoastOutline` / `SkyFill` | 绿/青/深蓝预设 | 地形、静态地物、海岸线与天空配色及填充强度 |
| `4. Full Color - Units` | `Friendly*` / `Enemy*` / `Neutral*` | 蓝/红/灰预设 | 广义单位（建筑/空中/水面/地面）按我方、敌方、中立三类分色 |
| | `FillStrength` | `0.14` | 单位与建筑填充强度 |
| `5. Effects` | `NoiseEnabled` / `Strength` | `false` / `1.0` | 夜视仪风格噪点与强度 |
| | `CenterLimitEnabled` / `Angle` | `false` / `52.3` | 限制叠加在视野中心圆锥角度内 |
| | `CenterLimitCockpitOverlay` / `Opacity` | `true` / `0.23` | 座舱视角透视本机非玻璃部位叠加开关与不透明度 |
| `6. Performance` | `HiZOcclusionCulling` | `false` | 可选 GPU Hi-Z 遮挡剔除（跳过被地形和近景遮挡的远景实例） |
| | `PropMaxDistance` / `BuildingMaxDistance` | `30000` / `30000` | 静态杂物 / 建筑与景物最大距离（米，`0 = 不限制`） |
| | `MinDetailPixels` | `1.2` | 静态杂物 / 景物最小投影像素半径（`0 = 关闭`） |
| | `UnitMaxDistance` / `UnitMinDetailPixels` | `0` / `0` | 活动单位最大距离与最小投影像素半径（默认关闭以保证目标稳定可见） |
| `99. Debug` | `MaskDebug` / `MaskAll` / `ForceUnits` / `ExperimentalConeCulling` | `false` | 调试视图、强制重绘与实验性圆锥裁剪 |
| | `ExportUnitsKey` | `F8` | 导出当前场景注册单位清单 |

---

## 从源码构建

前置条件：.NET SDK、BepInEx 5、Unity **`2022.3.62f2c1`**（以及已安装的 *Nuclear Option* 用于引用程序集）。

```powershell
# 1. 构建 Shader & ComputeShader AssetBundle（输出 unity/Build/novisr.shaders）
.\tools\build-shaders.ps1

# 2. 编译插件并打包产物到 dist/
.\tools\build.ps1
```

输出产物位于 `dist/`：

```text
dist/
├── NOVISR.dll        # 已内嵌 visr-icon.png
├── NOVISR.pdb
├── NOVISR.deps.json
├── novisr.shaders    # 包含 Depth / DepthIndirect / Mask / Composite / Probe / HiZCulling
└── SHA256SUMS
```

---

## 目录结构

```text
.
├── src/NOVISR/               插件源码（Core / Rendering / Targets / UI / Resources）
├── unity/                    Unity 2022.3.62f2c1 Shader 与 ComputeShader 工程
├── tools/                    构建脚本（build-shaders.ps1 / build.ps1）
├── dist/                     编译与打包产物
├── docs/                     设计文档、架构说明与 logo 等静态资源
├── archive/proto-0044-approx/ 早期原型只读归档
├── CHANGELOG.md              版本变更记录
├── LICENSE                   MIT 协议
└── README.md
```

---

## 许可与致谢

- 本项目源码与 Shader 基于 **MIT License** 开源，详见 [`LICENSE`](LICENSE)。
- *Nuclear Option* 版权归 Shockfront Studios 所有；本仓库不包含任何游戏本体资产或反编译代码。
- BepInEx © BepInEx team（LGPL-2.1），仅在编译期引用。
- 早期原型思路参考自 [Boscali Summer](https://github.com/GrabowMar/Boscali-Summer)（MIT）。
