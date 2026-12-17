<p align="center">
  <img src="docs/assets/logo.jpg" width="220" alt="NO-VISR Logo">
</p>

<h1 align="center">NO-VISR</h1>

<p align="center">
  <em>Nuclear Option</em> 的 <strong>VISR（增强视觉轮廓叠加）</strong> 客户端 Mod（BepInEx 5 + URP）
</p>

<p align="center">
  <a href="README.md">English</a> | <strong>简体中文</strong>
</p>

---

## 简介

**NO-VISR** 为 *Nuclear Option* 提供类似光电/头盔显示（HMD / VISR）的实时轮廓线与场景填充叠加：

- **双配色模式**：
  - **全彩模式（`FullColor`，默认）**：广义单位（建筑、空中、水面、地面单位）按 **我方 / 敌方 / 中立** 三大阵营分色，地形、静态地物、海岸线与天空可独立配置。
  - **单色模式（`Monochrome`）**：全场景使用统一轮廓颜色，搭配独立的物体与天空填充色调。
- **视野中心圆锥限制 & F-35 透视座舱（默认开启）**：`CenterLimitEnabled` 默认开启，把 VISR 限制在视野中心的圆锥区域内；需要全屏叠加时可在 `5. Effects` 中关闭。在座舱视角下支持穿透本机所有不透明非玻璃结构（机身、座舱框、仪表台、机翼等），以可调透明度叠加显示外部地形与目标，同时保持座舱玻璃与挡风玻璃完全透明。
- **透明材质隔离**：玻璃、灯光贴图、云雾、尾焰与粒子特效不参与 VISR 遮挡或描边。
- **可折叠 F1 配置菜单 & 调色器**：支持按分组逐级折叠的 ConfigurationManager 界面，提供色板预览与 Hex/滑块实时调色。
- **原生按键绑定 & 专属径向菜单图标**：`Toggle VISR` 直接注册到游戏原生 `Options -> Controls` 键位设置（默认 `K`），主径向菜单（Radial Menu）注入专属 `VISR` 图标（内置打包于 DLL 中，无需额外图片文件）。

---

## 效果展示

| 编号 | 展示内容 | 效果预览 |
| :---: | --- | :---: |
| **图 1** | 全彩模式（`FullColor`）— 远景地形轮廓与三阵营（我方/敌方/中立）单位描边 | ![图 1 — 全彩模式效果](docs/assets/screenshots/01-fullcolor.jpg) |
| **图 2** | 单色模式（`Monochrome`）— 统一色相轮廓与填充风格 | ![图 2 — 单色模式效果](docs/assets/screenshots/02-monochrome.jpg) |
| **图 3** | 视野中心限制（`CenterLimit`）与 F-35 透视座舱叠加效果（非玻璃机身半透明透视、玻璃保持清晰） | ![图 3 — 中心视角限制与透视座舱](docs/assets/screenshots/03-cockpit-seethrough.jpg) |
| **图 4** | 低能见度环境（浓雾 / 云层穿行）下的轮廓增强对比（左：关闭 VISR；右：开启 VISR） | ![图 4 — 浓雾/云层低能见度对比](docs/assets/screenshots/04-low-visibility.jpg) |
| **图 5** | 径向菜单专属 `VISR` 图标（支持原生 `Options -> Controls` 自定义按键，默认 `K`） | ![图 5 — 径向菜单 VISR 图标](docs/assets/screenshots/05-radial-menu.jpg) |
| **图 6** | F1 可折叠配置菜单与实时参数调节界面 | ![图 6 — F1 可折叠配置菜单](docs/assets/screenshots/06-f1-config-menu.png) |
| **图 7-8** | 数据链联动机制说明（Limited 模式）| 图 7 — 敌方基地建筑物被点亮前：未知的中立与敌方建筑不显示<br>![图 7 — Limited：点亮前](docs/assets/screenshots/07-limited-before-datalink.jpg)<br>图 8 — 敌方基地建筑物被点亮后<br>![图 8 — Limited：点亮后](docs/assets/screenshots/08-limited-after-datalink.jpg) |

---

## 预期的对平衡性影响

- 使用本 Mod 的玩家会在**低能见度（如浓雾、云层等）场景**下获得额外的视觉态势感知能力，这是本 Mod 的核心功能；本 Mod 不修改任何雷达、传感器索敌、武器性能、伤害或视距逻辑，仅对客户端已有的场景几何体做视觉轮廓叠加。
- **`Limited` 是默认模式，并受数据链约束。** 敌方飞机、舰船、地面车辆与导弹只有在本方阵营 `FactionHQ.trackingDatabase` 中存在实时航迹时才会被绘制——判定直接调用游戏自身的 `FactionHQ.IsTargetBeingTracked`。未被探测或已 STALE 的目标完全不渲染，因此 VISR 不可能暴露超出本机传感器与数据链已知范围的目标。敌方**与中立**建筑在 `Limited` 下只有在本方数据链持有实时航迹时才会显示，未点亮时直接隐藏；我方建筑始终显示。机场静态结构没有独立航迹：`Limited` 下只有我方基地的结构保留建筑通道，非我方一律按固定基础设施（`Static`，与道路、地形附属物同一通道）绘制，不再带阵营色。因此，本 Mod 不会提供比游戏内 HUD 更多的态势信息。
- **多人模式一律 `Limited`，房主与客机相同。** 只要进入联机会话，VISR 就固定为 `Limited`，模式项在联机期间锁定，退出房间后恢复之前的配置。这是一条统一规则，不再依赖房主判定，任何人都没有豁免。本 Mod 在多人游戏中唯一的平衡性风险是可增强玩家在恶劣天气中对地形的感知能力，而这是可以忽略不计的，且其他客户端 Mod  （如 NOXMFD 的 TGP IR 窗口可以提供类似或更好的能力）。
- **`Boost` 模式是经典的全场景叠加，仅属于单人功能。** 开启时 HUD 显示 `VISR-Boost`。

---

## 预期的性能影响

- **开启 VISR 时**：受当前画面内单位数量与观察视角影响，FPS 可能出现 **5% – 30%** 的下降，在极端负载场景下可能有更大的性能下降；
- **性能选项现在同时影响 CPU 遍历，而不只是减少 draw call**：静态道具/建筑、地形块与静止单位组会先经空间网格按主相机视锥和配置距离粗筛，视野外目标不再进入逐项遍历；静态矩阵已缓存，周期性场景/座舱扫描改为降频且错峰执行。新增的 **`TerrainMaxDistance`** 控制地形网格本身（调低后剩余的最大固定开销也会消失）；如果距离调得很近仍想看到明显帧率提升，请在 `6. Performance` 中一并调低它。
- **1.0.6 静态目标 `DrawRenderers` 通道**：满足条件的实体静态地图目标改由 `ScriptableRenderContext.DrawRenderers` + `renderingLayerMask` 白名单标签绘制，不再逐帧遍历托管静态列表；混合材质、静态合批与局部 LOD 目标回退旧路径。同一场景相比 1.0.5 实测帧率约由 **60 FPS 提升至 73 FPS**。
- **作者测试场景实测参考**：
  - **测试硬件**：AMD Ryzen 9 7945HX with Radeon Graphics/ NVIDIA GeForce RTX 4060 Laptop GPU
  - **测试条件**：*Escalation* 任务、`2560×1440` 分辨率、关闭帧率限制（FPS Cap Off）、图形设置高（High）
  - **实测表现**：最低 FPS **不低于 60 FPS**；
- **关闭 VISR 时**：仅需按下快捷键或通过径向菜单关闭 VISR 状态（`VISR off`），渲染通道完全跳过，**对游戏无任何性能影响**。

---

## 运行环境

| 组件 | 要求 |
| --- | --- |
| 游戏版本 | *Nuclear Option* 0.35+（Unity 6 / `6000.3.28f1`，URP 17 Render Graph） |
| Mod 框架 | BepInEx `5.4.23+`（**5.x，不支持 6.x**） |
| 运行平台 | Windows x64 / Direct3D 11 |
| 配置界面（推荐） | `BepInEx.ConfigurationManager`（游戏内按 `F1` 打开） |

### 已知问题

有报告指出本 Mod 可能在 **BepInEx `5.4.26`** 下无法正常加载，暂时未有复现记录，需要进一步调查。

**1.0.3** 之前的发行版只打包了 Direct3D 11 的 shader 程序：当游戏以 Direct3D 12（DLSS Mod 或 `-force-d3d12`）或 Vulkan（`-force-vulkan`）运行时轮廓叠加不会生效。1.0.3 及之后同时包含 Direct3D 11、Direct3D 12 与 Vulkan 程序。

---

## 安装与使用

1. 在游戏目录安装 BepInEx 5 并至少启动一次游戏以生成 `BepInEx/plugins/`。
2. 如存在旧版原型目录 `BepInEx/plugins/NOBNV/`，请先删除避免冲突。
3. 将 Release 压缩包中的 `NOVISR/` 文件夹整体解压至游戏目录 `BepInEx/plugins/` 下（或从 `dist/` 复制）：

   ```text
   Nuclear Option/BepInEx/plugins/NOVISR/
   ├── NOVISR.dll
   └── novisr.shaders
   ```

   > 若需要自定义径向菜单图标，可在同目录额外放置 `visr-icon.png` 覆盖内置图标；默认已打包内置于 `NOVISR.dll` 中，且不会再自动生成 `nightvis-icon.png`。

4. 进入游戏后可通过以下方式操作：
   - **快捷键开关**：按 `K` 切换 VISR（可在游戏菜单 `Options -> Controls` 中修改 `Toggle VISR` 绑定）；
   - **径向菜单**：在主径向菜单中选择 `VISR`；
   - **F1 菜单**：调出配置界面实时调整配色、线宽、中心视野限制、透视座舱透明度及裁剪参数；
   - **配置文件路径**：`BepInEx/config/com.astervolans.novisr.cfg`。

---

## 默认配置一览（`1.0.7(59)`）

| 分组 | 配置项 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `1. General` | `Enabled` | `true` | Mod 总开关 |
| | `StartEnabled` | `false` | 进入任务时自动启用 VISR |
| | `ShowHud` | `true` | 左上角状态指示 |
| | `ColorMode` | `FullColor` | `FullColor`（全彩阵营分色） / `Monochrome`（单色统一轮廓） |
| | `Mode` | `Limited` | `Limited`（数据链约束，默认）/ `Boost`（全场景，仅单人；多人一律强制 `Limited`） |
| `2. Shared Style` | `Width` | `0.89` | 轮廓线宽（像素，`0.5–6.0`） |
| | `Intensity` | `0.42` | 轮廓亮度乘数（`0–5.0`） |
| `3. Monochrome` | `OutlineColor` / `ObjectColor` / `SkyColor` | `#4CE6FF` / `#0F4773` / `#0D2985` | 单色模式下的轮廓、物体填充与天空填充颜色 |
| | `ObjectStrength` / `SkyStrength` | `0.18` / `0.16` | 单色模式下物体与天空填充强度 |
| `4. Full Color - Environment` | `Terrain*` / `Static*` / `CoastOutline` / `SkyFill` | 绿/青/深蓝预设 | 地形、静态地物、海岸线与天空配色及填充强度 |
| `4. Full Color - Units` | `Friendly*` / `Enemy*` / `Neutral*` | 蓝/红/灰预设 | 广义单位（建筑/空中/水面/地面）按我方、敌方、中立三类分色 |
| | `FillStrength` | `0.14` | 单位与建筑填充强度 |
| `5. Effects` | `NoiseEnabled` / `Strength` | `false` / `1.0` | 夜视仪风格噪点与强度 |
| | `CenterLimitEnabled` / `Angle` | `true` / `52.3` | 限制叠加在视野中心圆锥角度内（默认开启） |
| | `CenterLimitCockpitOverlay` / `Opacity` | `true` / `0.23` | 座舱视角透视本机非玻璃部位叠加开关与不透明度 |
| `6. Performance` | `HiZOcclusionCulling` | `true` | GPU Hi-Z 遮挡剔除（跳过被地形和近景遮挡的远景实例） |
| | `TerrainMaxDistance` | `0` | 地形最大绘制距离（米，`0 = 不限制`）；调低可去掉最大的地形网格开销 |
| | `PropMaxDistance` / `BuildingMaxDistance` | `30000` / `30000` | 静态杂物 / 建筑与景物最大距离（米，`0 = 不限制`） |
| | `MinDetailPixels` | `2.5` | 静态杂物 / 景物最小投影像素半径（`0 = 关闭`） |
| | `UnitMaxDistance` / `UnitMinDetailPixels` | `40000` / `2.5` | 活动单位最大距离与最小投影像素半径 |
| | `ExperimentalConeCulling` | `false` | 实验性 CPU 圆锥裁剪（近距离大物体可能闪烁） |


---

## 从源码构建

前置条件：.NET SDK、BepInEx 5、位于 `E:\Unity\Editor\Unity.exe` 的 Unity 6 编辑器（以及已安装的 *Nuclear Option* 用于引用程序集）。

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
├── unity/                    Unity 6（6000.0.28f1）Shader 与 ComputeShader 工程
├── tools/                    构建脚本（build-shaders.ps1 / build.ps1）
├── dist/                     编译与打包产物
├── docs/                     设计文档、架构说明、logo 与效果截图
├── archive/proto-0044-approx/ 早期原型只读归档
├── CHANGELOG.md              版本变更记录
├── LICENSE                   MIT 协议
├── README.md                 英文默认说明文档
└── README.zh-CN.md           简体中文说明文档
```

---

## 许可与致谢

- 本项目源码与 Shader 基于 **MIT License** 开源，详见 [`LICENSE`](LICENSE)。
- *Nuclear Option* 版权归 Shockfront Studios 所有；本仓库不包含任何游戏本体资产或反编译代码。
- BepInEx © BepInEx team（LGPL-2.1），仅在编译期引用。
- 早期原型思路参考自 [Boscali Summer](https://github.com/GrabowMar/Boscali-Summer)（MIT）。
- 本项目使用 **Deepseek V4.1 Flash** 与 **Gemini 4 Hydrogen** 辅助开发。
