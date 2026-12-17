# Changelog

本项目遵循“每个可回退状态都有提交/标签”的原则。
`visual/NNNN` 标签只在 5 场景截图验收通过后创建。

## 1.0.7(59) — 2026-12-17

### Fixed — Unity 6 / Nuclear Option 0.35 兼容性
- **URP 17 Render Graph 下 VISR 不绘制**：游戏 0.35 升级到 Unity 6（运行时 `6000.3.28f1`）后启用了 Render Graph，而旧插件只重写旧版 `ScriptableRenderPass.Execute`；URP 只记录 `RecordRenderGraph`，因此 pass 被静默跳过。现在 [VisrRenderer](src/NOVISR/Rendering/VisrRenderer.cs) 的三个 pass 均实现 `RecordRenderGraph`：
  - Mask（`AfterRenderingTransparents`）与 CockpitMask（`AfterRenderingOpaques`）使用 `AddUnsafePass` 写入自有 Depth/Mask/CockpitMask 渲染目标，并在结束时恢复 Render Graph 的相机颜色/深度目标。
  - Composite（`AfterRenderingPostProcessing`）使用 `AddRasterRenderPass` 绑定 `activeColorTexture`，保留场景内容并叠加合成结果。
  - [StaticDrawRenderers](src/NOVISR/Rendering/StaticDrawRenderers.cs) 的静态通道改用 Render Graph `RendererList`（`CreateRendererList` + `DrawRendererList`）替代 `ScriptableRenderContext.DrawRenderers`。
  - 投影翻转标志改由 pass 执行时的活动颜色目标 `RTHandle` 推导，不再在录制阶段调用 `UniversalCameraData.IsCameraProjectionMatrixFlipped()`（Render Graph 下 `cameraColorTargetHandle` 为空，会在录制阶段抛 `NullReferenceException` 导致每帧异常/卡死）。
- **Unity 6 编译兼容**：
  - `PhysicMaterial` 已重命名为 `PhysicsMaterial`，更新 [TargetRegistry](src/NOVISR/Targets/TargetRegistry.cs) 的地形材质字段类型。
  - 游戏 0.35 新增了全局命名空间类型 `UnitGroup`，与 `NOVISR.Targets.UnitGroup` 在 [FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs) 中冲突；用显式别名 `VisrUnitGroup` 区分。
  - `FindObjectsOfType<T>(true)` 已过时，统一迁移到 `FindObjectsByType<T>(FindObjectsInactive.Include, FindObjectsSortMode.None)`。
- **Shader bundle**：Unity 工程升级到 Unity 6 `6000.0.28f1`（`ProjectVersion.txt`、`ProjectSettings.asset`、`packages-lock.json` 随编辑器升级），用该编辑器重新构建 `novisr.shaders`（D3D11/D3D12/Vulkan 全部保留），并确认新 bundle 可在游戏实际运行时 `6000.3.28f1` 中加载。

### Changed
- 正式发布：语义版本由 `1.0.6` 递增至 `1.0.7`，内部构建号在已使用的 `58` 之后递增至 `59`，即 `1.0.7(59)`。此前的 `57` / `58` 为未单独发布的修复/测试构建；本次 GitHub Release 以 `1.0.7(59)` 发布并重新构建 `dist/`。

## 1.0.6(56) — 2026-12-16

### 版本规则 / Versioning
- **只有发布 GitHub Release 时才增加语义版本号**（`VisrInfo.Version` / csproj `<Version>`）；内部构建、开发构建、测试构建**只增加内部构建号**（`VisrInfo.BuildNumber` / `<FileVersion>` 最后一段 / `InformationalVersion` 括号内数字）。完整规则见 [docs/06-build.md](docs/06-build.md)「版本号规则」。
- 本次发布：语义版本由 `1.0.5` 递增至 `1.0.6`；内部构建号在已使用的 `55` 之后递增至 `56`，即 `1.0.6(56)`。

### Performance
- **静态地图目标改由 `ScriptableRenderContext.DrawRenderers` 绘制**（[StaticDrawRenderers](src/NOVISR/Rendering/StaticDrawRenderers.cs)）：
  - 扫描期把满足条件的静态目标（全部子网格为实体材质、Cull 模式一致、非静态合批、支持 URP forward pass、LODGroup 完整）分流到 DrawRenderers 通道；混合透明/实体材质、静态合批、局部 LOD 等回退到原有 `FrameBatcher` 逐子网格路径，不进入新通道，保证透明隔离与轮廓完整。
  - 使用 `Renderer.renderingLayerMask` 顶部保留位做白名单标签（5 种静态类别 × 2 种 Cull 模式各占一 bit），按组 `DrawRenderers` 使用对应类别的深度/mask 覆盖材质；不逐帧遍历全部静态列表、不每帧打包静态矩阵；非注册、透明、忽略层级对象不带标签，不会写入 mask/深度。
  - 深度与 mask 仍由同一次 MRT 绘制写入；Hi-Z 仍作用于剩余间接批次（单位与兜底静态目标）。
- **合并后续性能管线优化**：
  - 单位刷新改为 **0.35 ms/帧时间片**，静态单位/动态单位列表版本分离；建筑/容器/景物全局扫描降频并错峰（20 s / 30 s / 60 s）；建筑所属机场与类别缓存。
  - 静态目标/静止单位缓存扫描期矩阵与可见性，每帧分片校验；静态/地形/静止单位组空间网格视锥与距离预裁剪。
  - 批次缓冲数组化与批次代际/网格元数据缓存；`HiZCuller` 直接复用缓存的索引范围与包围盒；Hi-Z 在无间接实例或上一帧 part 数过少时跳过，mip 数上限 7；Hi-Z 关闭时清屏可限制在中心锥内。
  - Composite 材质只在配置版本变化时刷新调色板/属性，缓存纹理引用、FOV/宽高比、噪点时间与座舱参数；缓存相机/座舱模式/隐藏单位/UV 翻转与水面 submesh 数；键位轮询缓存 action id。
- **实测参考**：相比最近发布的 GitHub Release 1.0.5，同一场景约 **60 FPS → 73 FPS**（作者环境：AMD Ryzen 9 7945HX / NVIDIA GeForce RTX 4060 Laptop GPU，2560×1440，High）。

### Fixed
- **修复每几秒 VISR 画面瞬时消失又恢复（mask pass 中断）**：带缓存可见性的静态目标/静止单位在刷新周期之间被销毁后，`FrameBatcher.SubmitEntry` 仍对已销毁的 `Transform` 调用 `localToWorldMatrix`，抛出 `NullReferenceException` 并导致该帧（以及刷新移除前的若干帧）整个 mask pass 被跳过。现在 `SubmitEntry` 会先检查 `Transform` 是否存活，销毁对象直接跳过并修正缓存可见性，其余场景照常绘制。

### Added (开发版)
- 性能诊断报告：F9（或 MaskDebug 面板按钮）导出 2048 帧环形采样的 `perf-dump-*.csv` 与 `perf-dump-*-summary.txt`，包含 CPU/GPU 帧耗时、Draw/SetPass/三角面/顶点计数、Mask/Build 子阶段、空间网格、Hi-Z 与 DrawRenderers 静态分流统计；会话在 VISR 重新激活、配置变化或切换地图时重置。Release 版不包含这些诊断代码。
- MaskDebug 在中心视野限制开启时显示诊断叠层：黄色外锥/橙色羽化内界与锥外压暗（视野范围），白色矩形为正常模式 scissor 裁剪范围（剔除范围），面板同步显示矩形像素尺寸与占比。

## 1.0.5(51) — 2026-12-15

### Performance
- **在逐项目标遍历之前按主相机视锥预剔除**：`FrameBatcher` 为静态道具/建筑、地形块和静止单位组分别维护空间网格（[SpatialGrid](src/NOVISR/Rendering/SpatialGrid.cs)）。每帧先用主相机的六个视锥平面查询网格单元：单元包围盒与视锥不相交时，整格目标不进入后续遍历，也就不会触发逐项的 active/enabled、LOD、距离与打包矩阵处理。
  - 网格单元包围盒取该格内所有目标包围球（含与逐项测试一致的 1.1× 视锥填充 / 单位组 1.15×+2 m 填充）的并集，粗筛只会多保留、不会误删逐项测试本应保留的目标。
  - 浮动原点偏移会同步到查询用的视锥平面；不与地图原点共享根的少量移动/特殊目标仍走逐项测试的兜底列表。
  - 静止单位组网格在以 `UnitGroupVersion` 标记的成员变化时重建；动态单位（飞机/车辆/舰船/导弹/容器）仍逐组做视锥测试。
- 1.0.5(50) 中的其他性能修复与 `TerrainMaxDistance` 保持不变。

## 1.0.5(50) — 2026-12-15

### Performance
- **降低常态 CPU 开销与周期性尖峰**：
  - [FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs) 新增静态目标空间网格（[SpatialGrid](src/NOVISR/Rendering/SpatialGrid.cs)）。`PropMaxDistance` / `BuildingMaxDistance` 调低时，不再逐帧遍历整张地图的所有静态目标，CPU 裁剪开销随距离设置一起下降。
  - 静态地图目标（含地形、地形外静态道具/建筑）与静止单位（`Building` / `Scenery`）缓存扫描期矩阵与包围球中心，避免逐帧 `Transform.localToWorldMatrix` / `TransformPoint` 原生调用；浮动原点偏移仍按帧修正。
  - [TargetRegistry](src/NOVISR/Targets/TargetRegistry.cs) 的 4 Hz 刷新：release 版不再重建仅用于诊断的扁平 `_units` / `_unitRegistered` 列表；`_unitGroupList` 仅在成员变化时重建；不再每 0.25 s 清空 LOD 缓存；`SetCategory` 类别未变时直接返回；建筑所属机场使用短时缓存，避免每个刷新周期重复层级扫描。
  - 场景级 `FindObjectsOfType` 扫描降频并错峰：[TargetRegistry](src/NOVISR/Targets/TargetRegistry.cs) 建筑每 10 s、容器每 15 s、机场每 5 s；座舱模式下的 `Cockpit` / `UnitPart` / `Renderer` 全局扫描缓存后每 10 s 错峰刷新（原先每 0.5 s 连续三次全场景扫描），并缓存座舱材质数组，消除逐帧 `sharedMaterials` 分配。
- **让距离性能选项真正影响帧率**：
  - 新增 `6. Performance / TerrainMaxDistance`（默认 `0` = 不限制）。此前 `PropMaxDistance` / `BuildingMaxDistance` / `UnitMaxDistance` 都不影响地形，地形成为剩余的最大固定网格开销；现在可按距离裁掉远处地形。
  - 掩码/深度在不需要 Hi-Z 时仅清屏并绘制中心锥裁剪区域；没有中远景实例时跳过 Hi-Z 路径，避免无意义的清屏带宽与 compute 开销。

## 1.0.3(47) — 2026-12-09

### Fixed
- **Direct3D 12 / Vulkan 下所有着色器不可用（玩家反馈）**：`unity/ProjectSettings` 之前使用默认的 Auto Graphics API，构建出的 `novisr.shaders` 只包含 Direct3D 11 程序。玩家以 `-force-d3d12`（DLSS / NuclearOptionDLSS）或 `-force-vulkan` 启动游戏时，`Shader.isSupported` 对全部 5 个 shader 返回 false，日志出现 `Shader is not supported by the current graphics API`，VISR 完全失效。
  - [BuildShaderBundle](unity/Assets/NOVISR/Editor/BuildShaderBundle.cs) 现在在构建前显式调用 `PlayerSettings.SetGraphicsAPIs`，把 Windows 图形 API 固定为 `Direct3D11 + Direct3D12 + Vulkan`；`ProjectSettings.asset` 同步固化，后续构建不会再回退成仅 D3D11。
  - `dist/novisr.shaders` 重新构建：127,552 → 231,232 字节。已用真实设备验证：`-force-d3d11`、`-force-d3d12`、`-force-vulkan` 三种设备下 5 个 shader 均 `supported=True`。
  - [ShaderBundle](src/NOVISR/Rendering/ShaderBundle.cs) 的错误信息现在带上 `SystemInfo.graphicsDeviceType`，并在 bundle 与当前 API 不匹配时明确提示升级到 1.0.3+。

## 1.0.2(45) — 2026-12-08

### 版本方案 / Versioning
- 版本号改为 **`语义版本(构建号)`**：`1.0.2(45)` = 语义版本 `1.0.2` + 累计构建号 `45`（承接原 `0.2.45` 的序号）。此后每次发布递增语义版本，括号内构建号只增不减。
- BepInEx 元数据仍使用纯数字 `1.0.2`：`BepInPlugin` 会把版本字符串解析为 `System.Version`，带括号会导致插件被判定为“invalid version”而拒绝加载；`FileVersion` 为 `1.0.2.45`，`InformationalVersion` 与日志、文档统一显示 `1.0.2(45)`。
- 本 PR 内的 `0.2.43` / `0.2.44` 两条记录是旧方案下的内部构建，未单独发布。

### Fixed
- **`K` 键可能永久失效**：[VisrKeybind](src/NOVISR/Core/VisrKeybind.cs) 现在只在真正创建 / 找到 Rewired 绑定时才写入 `NOVISR_RewiredDefaultSeeded_v3` 标记（此前在创建之前就写入，一旦 seeding 失败就再也不会重试）；若本会话没能建立绑定，则启用 `KeyCode.K` 兜底，而不是让 `GetButtonDown("VISR")` 恒为 `false`。玩家主动解绑时（标记已存在）仍会被尊重，不会被强行重新绑定；标记从 v2 升到 v3 是为了让旧版留下“已写入标记但没有绑定”的安装重新获得一次 seeding 机会。

### Changed
- **`CenterLimitEnabled` 默认改为开启**：视野中心圆锥限制与座舱透视叠加默认生效；需要全屏叠加时可在 `5. Effects` 中关闭。
- **`Limited` 下敌方与中立建筑改为“点亮前隐藏”**：[TargetRegistry](src/NOVISR/Targets/TargetRegistry.cs) 不再把未探测的敌方建筑降级为中立色；敌方与中立建筑只有在本方数据链持有实时航迹（`FactionHQ.IsTargetBeingTracked`）时才显示，未点亮直接隐藏，我方建筑始终显示。机场静态结构（`AirbaseStructure`，无独立航迹）：我方基地保持建筑通道，非我方一律按固定基础设施（`Static`，与道路/地形附属物一致）绘制，不再带敌我识别。
- **开发版移除 debug 解锁码与多人禁用限制**：删除 `DebugGate` 与 `99. Debug / UnlockCode`；`MaskDebug` / `MaskAll` / `ForceUnits` / `ExportUnitsKey` 在开发版中直接可用，不再需要输入密码，也不再因处于多人会话而被强制关闭。发行版仍然完全不包含这些代码（`NOVISR_DEV` 不定义），因此面向玩家的公平性约束不变。
- 配置菜单不再需要在解锁前隐藏 `99. Debug` 条目；`MultiplayerGuard` 对 `Mode` 的联机锁定保持原样。

## 0.2.44 — 2026-12-08

### Changed
- **多人模式改为“全员 Limited”**：[MultiplayerGuard](src/NOVISR/Core/MultiplayerGuard.cs) 不再区分房主 / 客机，只要 `GameManager.gameState == GameState.Multiplayer` 就把 VISR 固定为 `Limited`；模式项在联机期间锁定，退出房间后恢复进房前的配置。相关地，`NetworkManagerNuclearOption` / `NetworkMode` 依赖已移除，多人判定只依赖游戏状态。
- **`Mode` 默认值改为 `Limited`**：`Boost` 变为需要手动开启的单人选项；HUD 在 `Limited` 下显示 `VISR`，在 `Boost` 下显示 `VISR-Boost`。
- **敌方建筑与机场结构纳入 `Limited`**：[TargetRegistry](src/NOVISR/Targets/TargetRegistry.cs) 在 `Limited` 下把未持有实时航迹的敌方 `Building` 与 `AirbaseStructure` 改判为中立通道——轮廓保留（本来就是肉眼可见的几何体），但不再提供敌我识别。

### Removed
- **发行版不再包含任何调试代码**：新增编译期开关 `NOVISR_DEV`（[Diag](src/NOVISR/Core/Diag.cs)）。Release 构建中 `99. Debug` 配置项、`DebugGate`、`VisrUnitDump`、`MaskReadback`、mask 调试覆盖层、`MaskAll` 绕过、`ForceUnits` 探针重绘与调试统计日志全部不参与编译。
  - 开发测试版：`tools/build.ps1 -Dev`（等价 `dotnet build -c Debug`），产物输出到 `dist-dev/`，保留全部诊断工具（仍需解锁码，且多人禁用）。
  - 经二进制检查，Release DLL 中已不存在 `MaskDebug`/`MaskAll`/`ForceUnits`/`UnlockCode`/`Latios114`/`VisrUnitDump` 等符号与字符串。
- `ExperimentalConeCulling` 从 `99. Debug` 迁移到 `6. Performance`，并保留在发行版中（属于性能选项而非作弊工具）。

## 0.2.43 — 2026-12-08

### Added
- **多人与公平性护栏（`Limited` / `Boost`）**：
  - 新增 `1. General / Mode`：`Boost` 为现有全场景叠加（单人默认）；`Limited` 只渲染本方数据链**当前仍持有实时航迹**的敌方单位。
  - [FactionResolver.IsDetectedByLocalFaction](src/NOVISR/Targets/FactionResolver.cs) 直接调用游戏自身的 `FactionHQ.IsTargetBeingTracked(unit)`：目标不在 `FactionHQ.trackingDatabase`、或航迹最后更新超出游戏 4 秒新鲜度窗口（STALE）时一律不渲染。过滤仅作用于敌方**机动单位**（飞机/导弹/舰船/地面车辆），我方、中立、建筑与静态地物不受影响。
  - [MultiplayerGuard](src/NOVISR/Core/MultiplayerGuard.cs)：`GameManager.gameState == GameState.Multiplayer` 且 `NetworkManagerNuclearOption.i.NetworkMode != Host` 时，客机强制 `Limited`，配置项不可修改，退出房间自动恢复进房前的 `Mode`。客机无法验证房主插件，因此“房主也使用 Boost”不可证明，只能采用安全默认值。
- **诊断工具上锁（`99. Debug / UnlockCode`）**：
  - [DebugGate](src/NOVISR/Core/DebugGate.cs)：`MaskDebug` / `MaskAll` / `ForceUnits` 与 `F8` 单位导出必须先在 `UnlockCode` 中输入开发者解锁码；未解锁时 [ConfigMenuPatch](src/NOVISR/UI/ConfigMenuPatch.cs) 只显示 `UnlockCode` 一项，其余选项隐藏且快捷键被忽略。解锁仅对本次会话有效，解锁后解锁码会从配置文件中清除。
  - 无论是否解锁，多人模式下诊断工具一律强制关闭，配置文件中残留的 `true` 也会被压回 `false`。

### Fixed
- **目标停止满足条件后旧批次残留**：[TargetRegistry.ProcessUnitList](src/NOVISR/Targets/TargetRegistry.cs) 在 `TryResolveCategory` 返回 `false`（单位死亡或被 `Limited` 过滤）时会立即移除旧的 `UnitGroup`，避免单位被隐藏后仍以旧类别继续绘制。

### Changed
- 版本号提升至 `0.2.43`；README / 配置文档补充 `Mode`、`UnlockCode` 与多人规则说明。

## 0.2.42 — 2026-12-07

### Changed
- **Default toggle hotkey changed from `V` to `K`**:
  - Updated [VisrKeybind](src/NOVISR/Core/VisrKeybind.cs) default keyboard binding and fallback key to `KeyCode.K`, with a one-time migration (`NOVISR_RewiredDefaultSeeded_v2`) that updates previous automatic `V` bindings to `K` while preserving any custom non-`V` user bindings.
- **Documentation & screenshots**:
  - Set English [README.md](README.md) as the default README, moved the Simplified Chinese documentation to [README.zh-CN.md](README.zh-CN.md) with bidirectional language links, embedded all 6 effect showcase screenshots under `docs/assets/screenshots/`, and added development acknowledgements for Deepseek V4.1 Flash and Gemini 4 Hydrogen.

## 0.2.41 — 2026-12-07

### Fixed
- **Fixed pre-Geometry opaque cockpit materials (`renderQueue < 2000`, e.g. `trainer_cockpit` at queue `1957`) being rejected from cockpit occlusion mask**:
  - Nuclear Option sets opaque `Universal Render Pipeline/Lit` cockpit interior materials (e.g. `cockpit_F`, `canopyframe_F`, `canopyframe_FF`, `dash`) to pre-Geometry render queues (`q=1957` < `RenderQueue.Geometry` `2000`), causing `SolidClassifier.IsSolid` (`queue >= 2000`) to silently skip them in [SolidClassifier](src/NOVISR/Targets/SolidClassifier.cs).
  - [SolidClassifier.IsOwnAircraftSolid](src/NOVISR/Targets/SolidClassifier.cs) now accepts opaque pre-Geometry render queues (`0 <= queue < Transparent`, excluding transparent/overlay/background tags and glass markers) so solid cockpit housings, canopy frames, and dashboards mask VISR consistently across cockpits.
  - [FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs) also submits nearby `PhysicsLayers.CockpitAndExternal` submeshes (`< 7m` from camera) to `ExecuteCockpitMask` (`cockpitRenderer`, `near=0.01m`, `camMask=0x4008`) alongside `RenderCockpitUnitMask` (`mainCamera`, `near=0.20m`) and compares submesh counts against `TargetRegistry` group entries so multi-material meshes with pre-Geometry cockpit submeshes are never clipped or skipped.

## 0.2.40 — 2026-12-07

### Fixed
- **Fixed missing cockpit dashboard/MFD panels in cockpit occlusion mask**:
  - [FrameBatcher.RefreshCockpitCache](src/NOVISR/Rendering/FrameBatcher.cs) previously missed `PhysicsLayers.Cockpit` parts outside `Aircraft.cockpit`/`Cockpit` subtrees (because `TargetRegistry` skips `PhysicsLayers.Cockpit` when building unit entries) as well as detached `UnitPart` / `CockpitAndExternal` panels (`dash`, `cockpit_F`, `canopyframe_F`), and [TargetBuilder.BuildOwnAircraftParts](src/NOVISR/Targets/TargetBuilder.cs) could skip custom MFD screen shaders.
  - Now scans `unit.transform`, `unit.partLookup`, `aircraft.canopies` (still excluding `glassRenderers`), `aircraft.exteriorRenderers`, `aircraft.pilots`, detached `UnitPart`s (`parentUnit == unit`), `Cockpit.tacScreenRender` (with explicit non-glass MFD material acceptance via [SolidClassifier](src/NOVISR/Targets/SolidClassifier.cs)), and nearby non-camera-rig `Cockpit` / detached `CockpitAndExternal` renderers so the entire opaque cockpit/dash/MFD masks VISR properly.

## 0.2.39 — 2026-12-07

### Fixed
- **Fixed dimmed VISR brightness in cockpit view when see-through overlay is off**:
  - Previously, `VisrCompositePass` only deferred to the `cockpitRenderer` URP overlay camera when both `CenterLimitEnabled` and `CenterLimitCockpitOverlay` were `true`; otherwise it ran on `mainCamera` (before stack tonemapping/post-processing and beneath tinted canopy glass), dimming outlines compared to third-person view.
  - [VisrRenderer](src/NOVISR/Rendering/VisrRenderer.cs) now always executes `_cockpitMaskPass` and defers `_compositePass` to the `cockpitRenderer` overlay camera in cockpit mode (`AfterRenderingPostProcessing`), using `_CockpitMaskActive` in [Composite.shader](unity/Assets/NOVISR/Composite.shader) (`_CockpitOpacity = 0` when see-through is inactive) so solid cockpit parts occlude VISR while canopy glass and exterior views keep identical brightness to third-person view.

## 0.2.38 — 2026-12-07

### Fixed
- **Fixed unstable unit rendering with default settings**: Restored safe default values `UnitMinDetailPixels = 0`, `UnitMaxDistance = 0`, and `MinDetailPixels = 1.2` in [VisrConfig](src/NOVISR/Core/VisrConfig.cs) (keep `UnitMinDetailPixels = 0` so `2–6 km` vehicles/aircraft do not pop when FOV or distance changes).
- **Fixed Hi-Z indirect args buffer stride mismatch & widened edge safety margin**: Changed `_argsCpu` in [HiZCuller](src/NOVISR/Rendering/HiZCuller.cs) to `DrawIndexedArgs[]` matching the 20-byte `GraphicsBuffer` stride 1:1 (fixing out-of-range buffer uploads when `indBatches >= 103`), widened conservative Hi-Z UV padding to `1.0` texel in [HiZCulling.compute](unity/Assets/NOVISR/HiZCulling.compute) with `DepthBiasMetres = 1.5f`, and cached `_unitMaxDist` per frame in [FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs).

## 0.2.37 — 2026-12-07

### Added & Changed
- **HSL colour picker**: Added [HslColorDrawer](src/NOVISR/UI/HslColorDrawer.cs) and attached it to every `ConfigEntry<Color>` in [VisrConfig](src/NOVISR/Core/VisrConfig.cs), replacing RGB sliders in BepInEx ConfigurationManager (F1) with Hue (`0-360°`), Saturation (`0-100%`), Lightness (`0-100%`) sliders, gradient bars, swatch preview, and hex input.
- **Updated default configuration**: Updated [VisrConfig](src/NOVISR/Core/VisrConfig.cs) default values to match the current in-game tuning (`ColorMode = FullColor`, `Width = 0.89`, `Intensity = 0.42`, `NoiseStrength = 1.0`, `CenterLimitAngle = 52.3`, `CenterLimitCockpitOpacity = 0.23`, `HiZOcclusionCulling = false`, `PropMaxDistance = 30000`, `BuildingMaxDistance = 30000`, `MinDetailPixels = 2.5`, `UnitMaxDistance = 40000`, `UnitMinDetailPixels = 2.5`).
- **Rewritten README**: Added project logo (`docs/assets/logo.jpg`), numbered effect preview placeholders, expected gameplay balance note, expected performance benchmark note, and updated feature/configuration documentation in [README.md](README.md).

## 0.2.36 — 2026-12-07

### Changed
- **Simplified FullColor unit categories**: Broad units (buildings, air, sea, ground) in FullColor mode now share three unified faction channels (`Friendly`, `Enemy`, `Neutral`) in [VisrConfig](src/NOVISR/Core/VisrConfig.cs), [Palette](src/NOVISR/Rendering/Palette.cs), and [ConfigMenuPatch](src/NOVISR/UI/ConfigMenuPatch.cs), removing the separate `4. Full Color - Buildings` sub-section and Air/Sea/Ground splits while keeping distinct silhouette outlines between buildings and vehicles.
- **Bundled VISR radial menu icon**: Embedded [visr-icon.png](src/NOVISR/Resources/visr-icon.png) directly into `NOVISR.dll` (`NOVISR.visr-icon.png`) and removed automatic `nightvis-icon.png` extraction in [VisrRadialMenu](src/NOVISR/UI/VisrRadialMenu.cs) (optional external `visr-icon.png` in the plugin folder still overrides if present).

## 0.2.35 — 2026-12-07

### Added & Changed
- **Same-frame GPU Hi-Z occlusion culling (Plan B)**: Added [HiZCulling.compute](unity/Assets/NOVISR/HiZCulling.compute), [DepthIndirect.shader](unity/Assets/NOVISR/DepthIndirect.shader), and [HiZCuller](src/NOVISR/Rendering/HiZCuller.cs). Phase 1 draws `Terrain` and near solids (`< 1500m`) into `_targets.Depth`, builds a half-res MAX depth pyramid, and culls distant (`>= 1500m`) instances on the GPU before `CommandBuffer.DrawMeshInstancedIndirect`, skipping vertices and fragments behind mountains or nearby buildings.
- **CPU batching & traversal optimizations (Plan A)**:
  - Indirect batches merge all non-terrain solid categories and `Mid/Far` distances into one batch per `(Mesh, Submesh, DoubleSided)` with per-instance `VisrCategory` passed in the structured buffer.
  - [FrameBatcher.IsUnitEntryVisible](src/NOVISR/Rendering/FrameBatcher.cs) evaluates managed `LodGroupInfo` before calling `activeInHierarchy`/`forceRenderingOff` native Unity interop.
  - Added `HiZOcclusionCulling`, `UnitMaxDistance`, and `UnitMinDetailPixels` in [VisrConfig](src/NOVISR/Core/VisrConfig.cs), adjusted distance slider upper bounds to `50000m`, and reduced `VISR cockpit cache` debug log spam.

## 0.2.34 — 2026-12-07

### Added & Changed
- **Radial menu icon extraction & custom icon loading**: [VisrRadialMenu](src/NOVISR/UI/VisrRadialMenu.cs) automatically exports the original `Nightvis` radial sprite (`iconSprite`) to `nightvis-icon.png` in the plugin folder for editing, and automatically loads `visr-icon.png` from the plugin folder (reloading on modification timestamp changes) whenever present.
- **Native Nuclear Option Controls keybinding**: Added [VisrKeybind](src/NOVISR/Core/VisrKeybind.cs) to inject a `VISR` (`Toggle VISR`) Rewired `InputAction` into Nuclear Option's own `InputManager_Base` and `ControlMapper` (`Options -> Controls -> Edit Bindings`, defaulting to `V` and persisted by Rewired's `UserDataStore`). Removed `ToggleKey` from [VisrConfig](src/NOVISR/Core/VisrConfig.cs).

## 0.2.33 — 2026-12-07

### Fixed
- **Eliminated FOV-dependent unit and building popping**:
  - Removed `Building` and `GroundVehicle` from `TargetRegistry`'s `CanSubpixelCull` (restricting `MinDetailPixels` subpixel culling to `Static` clutter props and `Scenery` only), preventing ground vehicles and buildings from popping in/out when zooming or widening FOV (especially when `MinDetailPixels` is raised).
  - Capped the subpixel reference FOV at `60°` in `FrameBatcher.Build` so widening FOV in cockpit view (`50° -> 85°`) does not hide previously visible scenery/props.
  - Restricted `EvaluateLodLevel` `allowCull` to `VisrCategory.Static` clutter props only so `Terrain` and `Building` LODGroups never cull to `-1` at wide FOV.
  - Hardened `TargetRegistry.BuildUnitGroup` (`EstimateExtentMagnitude` fallback when `renderer.bounds` is empty) and padded frustum bounding spheres (`* 1.15 + 2m` on unit groups, `* 1.1` on static entries) to prevent edge popping on close/animated/large objects.

## 0.2.32 — 2026-12-07

### Fixed
- **Fixed full-view/glass semi-transparency in cockpit mask**:
  - Removed `CameraStateManager.cameraPivot` / `cockpitCam` blind hierarchy scanning from `FrameBatcher.RefreshCockpitCache` (keeping only `followingUnit`, `Aircraft.cockpitRenderers`, `Aircraft.cockpit`, and `Cockpit` components) so camera-rig overlays cannot paint over the view.
  - Added `_Cull` (`CullMode.Back` default, `CullMode.Off` only for double-sided materials) to `Probe.shader` and `_cockpitMaskMaterial` so closed fuselage/cockpit shell backfaces are culled identically to the scene camera instead of painting over windows.
  - Added `VISR cockpit cache` diagnostic logging when `MaskDebug` is enabled in cockpit mode.

## 0.2.31 — 2026-12-07

### Fixed
- **Eliminated glass leakage into cockpit see-through mask**: Replaced blind `DrawRenderers(RenderQueueRange.opaque, 1 << PhysicsLayers.Cockpit)` in `VisrCockpitMaskPass` with per-submesh `SolidClassifier.IsOwnAircraftSolid` + `IsOwnAircraftGlassRenderer` + `Canopy.glassRenderers` filtering across `followingUnit`, `Aircraft.cockpitRenderers`, `Aircraft.cockpit`, `CameraStateManager.cockpitCam`/`cameraPivot`, and `Cockpit` components (`doorGlass`, `cockpitWindowGlass`, `windshield`, HUD/visor glass stay 100% transparent to VISR while opaque frames/seats/consoles/fuselage keep the 70% overlay).
- **Disabled unstable CPU cone culling by default**: Moved Center Limit CPU cone culling behind `99. Debug -> ExperimentalConeCulling` (default `false`) to avoid FOV/cone-edge popping on close, large, animated or LOD-switched objects; also hardened `StaticFrustumTest` unknown-bounds fallback and terrain/close-object guards when `ExperimentalConeCulling` is manually enabled.

## 0.2.30 — 2026-12-07

### Changed
- **Full own-aircraft see-through mask in cockpit view**: `FrameBatcher` and `VisrRenderer` now include all visible opaque (non-glass/non-transparent) parts of the player's own aircraft (`followingUnit` — nose, fuselage, canopy frames, wings, rotors, hardpoints/weapons, etc., explicitly excluding `Canopy.glassRenderers` and transparent materials via `SolidClassifier`) in `_VisrCockpitMask` alongside `PhysicsLayers.Cockpit`, aligned to the cockpit camera's projection orientation.
- **Collapsible F1 configuration menu**: Added `ConfigMenuPatch` to hook `BepInEx.ConfigurationManager` for `NOVISR`, turning every top-level section (`1. General` .. `99. Debug`) and nested `4. Full Color` sub-sections (`Environment`, `Buildings`, `Units`) into clickable collapsible accordions while keeping search filtering native.

## 0.2.29 — 2026-12-07

### Added
- **Monochrome & FullColor modes**: `VisrConfig.ColorMode` (`Monochrome` / `FullColor`) allows switching between the unified single-color outline/fill style and full per-faction/per-type outlines & fills (expanding `VisrCategory` from 8 to 14 categories, splitting units into Air/Sea/Ground x Friendly/Enemy plus Neutral, and updating `_MaskSchema` to 7).
- **Hierarchical BepInEx ConfigurationManager menu**: Organized settings with `Order` tags into graded sections (`1. General`, `2. Shared Style`, `3. Monochrome`, `4. Full Color - Environment`, `4. Full Color - Buildings`, `4. Full Color - Units`, `5. Effects`, `6. Performance`, `99. Debug`).
- **Center Limit Cockpit See-Through Overlay (F-35 DAS style)**: When Center Limit is active and `CenterLimitCockpitOverlay` is enabled, `VisrCockpitMaskPass` captures the cockpit layer into an R8 mask RT and `Composite.shader` (`One / OneMinusSrcAlpha`) overlays VISR onto cockpit pixels within the view cone at configurable `CenterLimitCockpitOpacity` (default `0.70`) while keeping exterior pixels purely additive (`alpha = 0`).
- **Center Limit View-Cone Culling**: `FrameBatcher` runs `SphereInCone` against the active view cone (with outline margin) on both static props and unit groups when Center Limit is active, skipping entries wholly outside the cone while preserving anything partially intersecting it (`SkippedCone` reported in `MaskDebug`).

## 0.2.28 — 2026-12-07

移除导致近处建筑自我遮挡被跳过、且未解决平视帧率问题的 `0.2.27` Hi-Z 异步回读遮挡逻辑；改为安全、零误剔除的远景城市/小道具分级距离与像素阈值控制。

### 改动

- **回退 `HiZ` 遮挡回读**：移除 `HiZ.shader`、`VisrTargets` 下采样 RT 与 `FrameBatcher.IsOccluded`（多部件建筑的子部件或偏移中心在自写深度缓冲区下会触发自我遮挡误剔除），保留 `Near / Mid / Far` Early-Z 分桶；
- **新增 `6. Performance` 可调性能裁切（[VisrConfig](src/NOVISR/Core/VisrConfig.cs) / [FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs)）**：
  - `PropMaxDistance`（默认 `12000` m，`0` = 不限）：限制静态小道具最大距离；
  - `BuildingMaxDistance`（默认 `22000` m，`0` = 不限）：限制建筑/景物最大距离（`Terrain`、空中单位、舰船与导弹不受影响）；
  - `MinDetailPixels`（默认 `1.2` px，`0` = 关闭）：跳过投影半径不足阈值的远景静态道具、建筑与地面车辆；
- `MaskDebug` 日志新增 `mode=cockpit|ext`、`fov=...` 与 `dist=` 计数，用于精确排查平视帧率。

## 0.2.27 — 2026-12-07

针对平视/座舱视角下“远处被近处建筑/山体/机身遮挡的城市与大量单位仍引发帧率暴跌”，新增保守 Hi-Z 遮挡剔除、远景单位亚像素剔除与 Early-Z 分桶绘制。

### 新增与优化

- **保守 GPU Hi-Z 遮挡剔除（[HiZ.shader](unity/Assets/NOVISR/HiZ.shader)、[VisrTargets](src/NOVISR/Rendering/VisrTargets.cs)、[VisrRenderer](src/NOVISR/Rendering/VisrRenderer.cs)、[FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs)）**：
  - 每帧末将线性深度通过 3 级 `4×4 max` 下采样到 `64×36` 保守深度网格，并通过 `AsyncGPUReadback` 无阻塞回读；
  - 结合相机角速度与位移做安全边距扩张（快速转动时自动跳过），把严格位于山体/近处建筑最大深度之后的远景静态目标与单位整组在 CPU 端直接跳过；
  - 新增 `99. Debug/OcclusionCulling` 开关（默认 `true`），可在 F1 中即时对比效果与帧率。
- **远景建筑/地面单位亚像素剔除与修复 `smallStatic`**：
  - 修复 `Static` 小道具受所属建筑群 `GroupRadius` 放大而几乎无法触发 `smallStatic` 的问题；
  - 为静止 `Building` / `Scenery` / `GroundVehicle` 单位组加入 `0.75 px` 投影半径阈值（空中 `Aircraft` / `Missile` / `Ship` 保持全距豁免），同时为静态 `LODGroup` 缓存 `StaticRefPoint`。
- **Near / Mid / Far Early-Z 分桶**：在 `Terrain` 之后按 `< 2 km` / `2–10 km` / `> 10 km` 顺序提交批处理，强化 GPU 硬件 Early-Z 遮挡剔除。
- `MaskDebug` 日志新增 `smallUnit` 与 `occl` 剔除统计。

### 验证

- `tools/build-shaders.ps1` 与 `tools/build.ps1` 重新构建 `novisr.shaders` 与 `NOVISR.dll`；待实机座舱平视场景复测。

## 0.2.26 — 2026-12-07

修复风力发电机旋转叶片轮廓冻结，并进一步压低 `FrameBatcher.Build` 主线程耗时。

### 修复

- 静态缓存 `StaticMatrix` / `StaticCenter` 改为仅对 `IsTerrainSurface` 地形块启用；风力发电机等非地形静态建筑恢复每帧读取实时 `TransformPoint` / `localToWorldMatrix`，解决旋转叶片轮廓位置与动画脱节问题；
- [TargetRegistry](src/NOVISR/Targets/TargetRegistry.cs) / [FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs) 改为直接按 `UnitGroup` 做整单位视锥裁剪（视锥外单位整组跳过），删除每帧 `ComputeUnitFrustum` 对全部数千个 `unitEntries` 的两次遍历与字典重建；静止建筑/景物单位（`Building` / `Scenery`）复用组根静态坐标加浮动原点偏移。

### 验证

- `tools/build.ps1` 构建并更新 `dist/`；未部署、未启动游戏，待实机对比 `cpu(ms): build` 与风力发电机叶片同步。

## 0.2.25 — 2026-12-07

全面降低主线程 CPU 与 GPU 开销（并加入 `MaskDebug` 分段耗时日志）。

### CPU 优化

- [FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs)：
  - 静态目标采用纯 C# 视锥前置剔除（直接用 `StaticCenter` + 单次浮动原点锚点偏移），避免对视野外对象调用 `Transform` / `Renderer` 原生属性；
  - 静态目标在地图原点共享时直接复用缓存的 `StaticMatrix` 叠加原点偏移，不再每帧访问 `localToWorldMatrix`；
  - 移除逐部件 `Matrix4x4.lossyScale`（SVD 分解），改为每个 entry 一次列向量平方和检查；
  - 预缓存 `MeshId`、`SubmeshCount`、`GameObject` 与 `LodGroupInfo.RegisteredLodMask`，跳过对单位的无用 `AccumulateLods` 扫描，并把所有调试统计/字符串拼接门控在 `MaskDebug` 内；
  - 单位不再同时绘制全部 LOD 等级，改用已缓存的 `LodGroupInfo` 屏幕高度数学选中单一注册等级；
  - 仅对 `VisrCategory.Static` 小道具启用投影像素半径阈值（`< 0.75 px` 跳过），保留 `Terrain`、`Building*` 与 `Unit*` 全覆盖。
- [TargetRegistry](src/NOVISR/Targets/TargetRegistry.cs)：5 秒扫描不再重复 `FindObjectsOfType<Scenery>`。

### GPU 优化

- [VisrRenderer](src/NOVISR/Rendering/VisrRenderer.cs)：水面合并为单次 MRT 绘制（一次同时写 `Depth` 与 `Mask`），省去第二遍全屏水面 pass；
- [Depth.shader](unity/Assets/NOVISR/Depth.shader)：支持 `_Cull` 属性，常规实体与地形使用 `Cull Back`，仅负缩放/双面材质使用 `Cull Off`；先画 `Terrain` 批次以提升硬件 Early-Z 剔除率；
- [Composite.shader](unity/Assets/NOVISR/Composite.shader)：开启 `CenterLimit` 时在邻域采样之前提前早退，跳过锥角外全部纹理采样。

### 诊断

- `MaskDebug` 每 120 帧日志新增 `cpu(ms): build=..., record=..., exec=...` 分段耗时与 `smallStatic` 剔除计数。

## 0.2.24 — 2026-12-07

修复导致“随镜头移动单位整船/多部件缺失、`MaskAll` 非地形消失、`ForceUnits` 方片在而船体不出现”的根本原因：GPU Instancing shader 变体被裁剪。

### 原因

- `unity/ProjectSettings/GraphicsSettings.asset` 中 `m_InstancingStripping` 为 `0`（Strip Unused）；
- `BuildShaderBundle` 仅打包 `.shader` 资源且包内无开启 instancing 的材质，导致 Unity 在构建 `novisr.shaders` 时把 `Depth.shader`、`Mask.shader`、`Probe.shader` 的 `INSTANCING_ON` 变体全部裁剪（解压验证每支 shader 仅剩 2 个 DXBC，不含 `UnityInstancing_PerDraw` / `unity_ObjectToWorldArray`）；
- 当某个 `(Mesh, Submesh, Category)` 批次在视锥内仅 1 个实例时，[FrameBatcher](src/NOVISR/Rendering/FrameBatcher.cs) 走 `cmd.DrawMesh`（正常）；当镜头移动使第 2 个同网格实例进入视锥（或开启 `MaskAll`）时，切换为 `cmd.DrawMeshInstanced`，因无 `INSTANCING_ON` 变体而无法读取实例矩阵，整批物体消失。

### 修复

- `unity/ProjectSettings/GraphicsSettings.asset` 将 `m_InstancingStripping` 改为 `2`（Keep All），重建 `novisr.shaders`（`Depth`/`Mask`/`Probe` 均确认包含 4 个 DXBC 及 `UnityInstancing_PerDraw` / `unity_ObjectToWorldArray`）；
- `FrameBatcher.BatchKey` 纳入 `unitOwned`，防止静态目标与单位目标共享 `(mesh, submesh, category)` 时 `UnitOwned` 粘滞影响 `ForceUnits`；
- `Mask.shader` 水面 mask pass 改为 `ZWrite Off`，避免在随后的水面线性深度 pass 前提前写入硬件深度。

### 验证

- `novisr.shaders` 解压校验：`Probe` / `Depth` / `Mask` 均含 4 个 DXBC 与 `unity_ObjectToWorldArray`。
- `tools/build.ps1` 构建并更新 `dist/`；未部署、未启动游戏，待实机测试。

## 0.2.23 — 2026-12-06

根据 ForceUnits 截图（方片在船位置、船体不出现），继续查“船体网格绘制本身”。

- dump 的逐 entry 行新增：
  - `scale=(x,y,z)`：`entry.Transform.lossyScale`（判断是否被游戏缩放到 0）；
  - `sub=子网格/子网格数`：判断 `DrawMesh` 的子网格索引是否越界。
- `FrameBatcher` 统计绘制跳过：
  - `nullMesh`：`batch.Mesh` 已销毁/为空；
  - `badSubmesh`：子网格索引 ≥ `mesh.subMeshCount`；
  - `degenerate`：矩阵 `lossyScale` ≈ 0；
  - 每 120 帧输出在 `VISR mask cull: ... drawSkips: ...`。
- `batch.Mesh`/子网格在执行绘制前显式校验，不再静默提交。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.22 — 2026-12-06

`ForceUnits` 仍不显示整船后，加入**独立位置标记**，用来区分“矩阵/坐标不对”与“网格没画出来”。

- ForceUnits 打开时，在水面之后用 `ZTest Always` 向 Mask 绘制：
  - 每个单位 pivot 上方 4 m 的 8×8 世界单位方片；
  - 每个 entry pivot 处的 3×3 方片（2 km 内，最多 96 个）；
- 方片使用与单位相同的类别色，与船体网格无关；
- MASK DEBUG 标题在 ForceUnits 开启时显示 `[FORCE]`。

判读：方片在船的位置 → 缓存位置正确，问题在船体网格/批次；
方片不在船的位置 → entry/unit 的世界坐标与画面里的船不一致；
方片完全不出现 → ForceUnits 未生效或绘制路径失败。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.21 — 2026-12-06

`ForceUnits` 之前没有真正绕过深度：它复用了 `Mask.shader`（仍是 `ZTest LEqual`），
并且在水面之前绘制，可能被水面覆盖。

- 新增 `Probe.shader`：`ZTest Always`、`ZWrite Off`、只写 mask；
- `ForceUnits` 改为在**水面之后**、用 Probe 材质把所有单位批次重画进 Mask；
- 因此这是真正的“跳过深度、最上层重绘”；
- ShaderBundle 增加 Probe，`Loaded` 要求四个 shader；
- `_MaskSchema` 升到 6。

判读不变：出现且位置正确 → 深度；位置错误 → 矩阵/mesh 过期；
仍不出现 → 批次根本没有光栅化。

### 验证

- `dotnet build`：0 警告 0 错误；Unity bundle 构建成功。
- 未部署、未启动游戏。

## 0.2.20 — 2026-12-06

新增 `ForceUnits` 诊断：跳过深度，把单位类别直接重画进 mask。

### 用途

消失时背景是地形绿/水蓝/天空色，说明**该像素没有任何 mask 片段**。只剩两种可能：

1. 片段被深度拒绝；
2. 片段没有生成（矩阵/网格/批次问题）。

`99. Debug/ForceUnits`（MASK DEBUG 面板复选框）会在实体 MRT 之后，用
`Mask.shader`（`ZTest Always`、`ZWrite Off`）把**所有 OwnerUnit != null 的批次**
再画进 Mask：

- 船出现在**正确位置** → 正常绘制被深度拒绝；
- 船出现在**别的位置/朝向** → entry 的 transform/mesh 过期；
- 船**仍然不出现** → 批次/网格从未光栅化（mesh null、DrawMesh 参数无效等）。

### 实现

- 批次与 DirectDraw 增加 `UnitOwned` 标记；
- `FrameBatcher.DrawUnitMask` 只重画这些批次；
- 仅 MaskDebug + ForceUnits 时生效，不影响正常渲染；
- 同时恢复水面绘制顺序：水面 mask 回到实体之后、`ZTest LEqual`；
  0.2.19 的“水面先画”会让海床地形覆盖水面，已废弃；
- `_MaskSchema` 升到 5。

### 验证

- `dotnet build`：0 警告 0 错误；Unity shader bundle 构建成功。
- 未部署、未启动游戏。

## 0.2.19 — 2026-12-06

修复“整艘船被 Water 类别覆盖”：水面前后顺序与深度写入。

### 证据

- dump 直方图：可见帧 `cat6 n=11398`；消失帧 `cat6 n=0`，同时 `cat9`（Water）
  增加约 9k；
- 水面 mask 在实体 MRT 之后绘制，深度比较只要有一点偏差就会盖住船体。

### 修复

- 水面 mask 改为在实体**之前**绘制，使用 `ZTest Always`、`ZWrite Off`；
- 实体 MRT（深度 + 类别）随后绘制，**永远覆盖水面类别**；
- 水面深度仍最后写入，只用于海岸线判断；
- `_MaskSchema` 升到 4，强制更新 bundle。

### 验证

- `dotnet build`：0 警告 0 错误；Unity shader bundle 构建成功。
- 未部署、未启动游戏。

## 0.2.18 — 2026-12-06

mask 诊断改为**全图直方图 + 类别包围盒**，不再依赖投影采样坐标。

- 导出时回读整张 `Mask`，统计每个类别值的像素数：
  `maskHistogram: 0=... 1=... 3=... 6=... 9=...`；
- 额外输出 `cat6`（UnitFriendly）与 `cat9`（Water）的像素包围盒：
  `cat6 n=... x=[..] y=[..]`，可直接对比舰船在屏幕上的位置；
- 单位行仍保留 `mask=(a,b)` 多点采样，仅作辅助；
- 这一版可以回答：
  - mask 里**是否存在** UnitFriendly 像素；
  - 如果存在，位置是否与舰船屏幕位置一致（判断翻转/错位）；
  - 如果不存在，是整类没画，还是被 Water 等类别覆盖。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.17 — 2026-12-06

改进 dump 的 mask 采样点，避免把“船体旁边的水面”误判成船体 mask。

- 旧版只采单位 pivot；Corvette 这类船的 pivot 在水线附近，采到的常常是 Water(9)；
- 现在对单位做**多点评测**：pivot 上方 1.5 m + 每个 entry 的包围球中心，
  逐点投影并做 3×3 邻域，取所有点中的最大值：
  - `mask=(6,*)`：船体像素是 UnitFriendly；
  - `mask=(9,*)`：采样点都在水面上或被水面覆盖；
- `mask` 仍输出 `(正常UV, 垂直翻转UV)` 两个方向。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.16 — 2026-12-06

修复 mask 回读仍报 `Texture2D.GetPixels32: texture data is either not readable`。

- `texture.Apply(false, true)` 的第二个参数是 `makeNoLongerReadable`，导致紧接着的
  `GetPixels32()` 必然失败；
- 改为 `Apply(false, false)`，保持 CPU 数据可读；
- 其余回读流程（Blit → ARGB32 → RGBA32 → 3×3 邻域最大值）不变。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.15 — 2026-12-06

修复 mask 回读失败（导出中显示 `mask=(-1,-1)`）。

- 旧实现直接把 R8 RenderTexture 读进 R8 `Texture2D`，在 D3D11 上 `ReadPixels`
  会失败并被 `catch` 吞掉，导致采样器为 null；
- 改为先 `Graphics.Blit` 到 ARGB32 临时 RT，再读进 RGBA32 `Texture2D`；
- 采样改为单位屏幕位置 3×3 邻域（±1% 屏幕）取最大值，避免正中心落在部件缝隙；
- dump 头部输出 `maskSampler=ok|unavailable`；若为 unavailable，日志中会有
  `VISR mask readback failed` 的完整异常。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.14 — 2026-12-06

在单位导出中加入 **mask 纹理回读采样**，用于区分“mask 里没有像素”与“有值但合成没显示”。

- 导出时把 `Mask` R8 读回 CPU，按单位的屏幕 UV 采样：
  - `mask=(a,b)`：`a` = 按视口 UV 采样，`b` = 垂直翻转 UV 采样（用于排除 Y 翻转）；
  - `0` = 该像素 mask 为空；`6` = UnitFriendly；`9` = Water 等。
- 仅手动导出时执行一次全屏回读，不影响正常帧。
- 0.2.13 的单位整组视锥判断保留。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.13 — 2026-12-06

修复“镜头移动时单位部件逐个缺失”（Corvette 逐部件闪烁、同场 SmallCarrier 正常）。

### 原因

- 0.2.12 已保证“提交即上色”，因此逐部件闪烁只能来自**逐 entry 的可见性判断**；
- 单位每个零件都用自己的包围球做视锥测试；零件包围球（尤其动画/蒙皮/偏移 pivot 的部件）
  与整船可见性不一致，镜头转动时被逐个剔除；
- 同场 SmallCarrier 的零件刚好都在包围球内，所以看起来正常。

### 修复

- 单位改用**整单位视锥测试**：以 `unit.transform.position` 为中心、半径覆盖该单位所有
  entry 的世界包围球（取 `GroupRadius` 与逐 entry 中心+半径的最大值），一次判断；
- 单位所有 entry（含所有 LOD 等级）共享这个结果，不再逐零件剔除；
- 静态目标仍按 entry 逐个体积测试；
- `unit-dump` 对距离 ≤1 km 的单位追加**逐 entry 行**：
  `eN '名字' lvl=.. cat=.. en=.. act=.. frust=.. draw=.. parts=.. mesh|direct`，
  其中 `draw` 来自最近一帧 `FrameBatcher` 的实际提交集合。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.12 — 2026-12-06

修复“dump 显示 `batched=29`、画面却没有 mask”的绘制/深度不一致。

### 原因

- 旧管线分两次绘制：深度预通道写 `Depth` RT 的 depth，mask 通道再以
  `LDepth.colorBuffer + Depth.depthBuffer` 组合做 `ZTest LEqual`；
- 只要两次绘制/绑定在某个 GPU/URP 状态下出现差异，就会出现“几何提交了、
  mask 却没有像素”，且表现为按对象、按距离/角度随机缺失；
- `MaskAll` 增加深度内容却不一定增加对应 mask，符合这个机理。

### 修复

- `Depth.shader` 改为 **MRT**：同一个片段同时输出
  `SV_Target0`（R32F 线性深度）与 `SV_Target1`（R8 类别）；
- 深度预通道一次绘制同时写入 `Depth` 与 `Mask`，不再有第二次 mask 实体绘制，
  不存在两次绘制/两个 RT 的深度不一致；
- 水面仍单独写 mask 与 depth；静态/单位 LOD 选择逻辑不变；
- 删除 `MaskNoDepth`（合并绘制后无意义），`MaskAll` 保留；
- `_MaskSchema` 升到 3，旧 bundle 会被 DLL 明确拒绝，避免混用。

### 验证

- `dotnet build`：0 警告 0 错误；Unity shader bundle 构建成功。
- 未部署、未启动游戏。

## 0.2.11 — 2026-12-06

单位导出现在给出“是否真正进入 mask 批次”的直接证据，并把两个诊断开关做成面板按钮。

### 改动

- 导出每行新增：
  - `batched=…`：该单位实际进入 mask 批次的 solid 部件数（由 `FrameBatcher` 在
    最近一帧统计），`0` 表示 dump 看到的 entries 并没有被提交；
  - `layer=1/0`：该单位所有 entry 的 layer 是否都在相机 cullingMask 中；
  - `cockpit=1/0`：该单位是否就是座舱视角下被隐藏的自身单位；
  - `screen=1/0 uv=(x,y)`：单位中心是否投影到屏幕内及其视口坐标；
- `MASK DEBUG` 面板新增 `MaskAll`、`MaskNoDepth` 复选框，便于当场切换验证；
- 说明：`batched` 只在 MaskDebug 打开时统计，导出前需先让 mask 跑过一帧。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.10 — 2026-12-06

把不可靠的每帧 `units skipped` 日志改成**手动一次性导出全部单位**。

### 改动

- 新增 `99. Debug/ExportUnitsKey`（默认 `F8`）与 MASK DEBUG 面板上的
  `Export unit list (near->far)` 按钮；
- 导出文件写到插件目录：`unit-dump-yyyyMMdd-HHmmss.txt`；
- 内容按相机距离从近到远排序，覆盖 `UnitRegistry.allUnits`、额外建筑/景物/容器
  以及 registry 内部组；每个单位输出：
  - 类型、名称、类别、`disabled`、`activeInHierarchy`、是否通过注册校验；
  - 已注册 entry / solid submesh / 激活 / enabled / 视锥内计数；
  - LOD 组数、等级总数、已注册等级数、enabled 等级数；
  - 有 solid 材质但未注册的 renderer 数量；
- 对有缺口的单位（无 entry、类别未知、有 solid 未注册 renderer）追加：
  `partLookup`/weapon 数量、`maxRadius`，以及最多 24 个未注册 renderer 名称，
  标记 `SOLID(unregistered)` / `transparent` / `inactive` / `disabled` / `lod`；
- 删除每 120 帧的 `VISR mask units skipped` 日志（原实现只取列表前 3 条，
  常被几十公里外的 inactive 单位占满）。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.9 — 2026-12-06

进一步消除“单位随距离/视角缺 mask”，并把注册缺口和透明剔除分开。

### 观察

- 0.2.8 的日志显示 `partial=0`（所有 LOD 等级的注册数齐全），但仍有
  `unbound=1936`（在 LODGroup 下、不在任何 LOD 槽位的 renderer）和
  `UNREGISTERED in view` 中有 `cap ... unit='trainer'` 这类**有 Unit 父级却未注册**的实体；
- 单位的不同 LOD 等级可能只有部分 submesh 通过 `SolidClassifier`，只画“首选等级”时，
  若该等级恰好只注册了次要部件，机体仍然缺 mask；
- `units skipped` 原来只列列表中最前面的条目，常被几十公里外的 inactive 卡车占满。

### 改动

- **有 `OwnerUnit` 的 LODGroup（单位/建筑单位）绘制该组所有已注册等级**：
  各等级共享同一轮廓，并集仍是同一物体；不再依赖 Unity 选中哪个等级，
  也不依赖某个等级的 submesh 分类是否完整；
- 静态地图目标仍只画一个等级，避免远景开销；
- `UNREGISTERED in view` 增加材质判定分类：
  `solid-unregistered`（有 solid 材质但没注册，真正的漏洞）、
  `transparent`（透明/decal，预期）、`no-materials`、`shadow-only`，
  并给出 solid-unregistered 示例；
- `units skipped` 改为按距离保留最近 3 个 4 km 内的条目，避免被远处 inactive 单位淹没。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.8 — 2026-12-06

修复单位/建筑 mask 随距离、镜头角度时隐时现。

### 原因

- 0.2.7 的“首选 LOD”仍依赖 `Renderer.enabled`，而 Unity 会用内部可见性标记
  按相机选择 LOD；同一 renderer 的 `enabled` 在不同距离/相机下会变化；
- 非 LOD 目标仍依赖 `Renderer.isVisible`，它是“任意相机上一帧可见”的全局状态，
  会被探针、阴影、目标相机和 LOD 切换改写；
- 当 Unity 选中的 LOD 等级没有注册（材质被判为透明/代理，或不是 MeshRenderer）时，
  该 group 没有任何 enabled 的已注册等级，mask 直接消失；
- 结果就是同一对象在近景/远景、不同机位下有时有 mask、有时没有。

### 修复

- 可见性不再读取 `Renderer.isVisible`；
- 普通目标：`enabled + activeInHierarchy + cullingMask + 主相机视锥`；
- LODGroup 目标：优先画“已注册且 enabled 的最高细节等级”；若该等级未注册，
  回退到最低索引的已注册等级（通常 LOD0）；只有整个 group 被 LOD 距离剔除
  （没有任何 `isVisible` 等级）时才跳过；
- 选中的 LOD 等级不再检查 `enabled`/`isVisible`，只用视锥判断；
- `MaskAll` 改为忽略视锥与 LOD 剔除，不再绕过 `enabled`；
- `MaskDebug` 新增 LOD 完整性统计：`lodGroups`、`fallback`、`partial`（含示例）、
  `unbound`，以及 disabled/inactive/layer/cockpit/otherLod/frustum 剔除计数；
- `UNREGISTERED in view` 改用“视锥内 + enabled”扫描，不再依赖 `isVisible`。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.7 — 2026-12-06

修复多 LOD 同时写入 mask/depth 导致的遮挡与随机缺块。

### 原因

- `Renderer.isVisible` 对同一 group 的多个等级（以及阴影 LOD）可能同时为 true
  （0.2.8 更正为：Unity 用内部可见性标记按相机选 LOD，`isVisible` 不稳定）；
- 0.2.5/0.2.6 直接按 `isVisible` 绘制，导致多个 LOD 同时进入 mask 和深度预通道；
- 非激活/低细节 LOD 可能是大包围盒、代理或地形补片，会在真实物体前面写 mask/depth，
  造成“非地形 mask 缺失”和位置相关遮挡；
- 日志里 `visible=7754`（远大于注册静态对象数）以及 `MaskAll` 下非地形 mask 几乎消失，
  都符合这个机理。

### 修复

- 每个 LODGroup 只选择一个等级：**已注册且 enabled 的最高细节等级**（通常 LOD0）；
- 其它等级不再绘制，避免代理/低细节几何污染 mask/depth；
- 选中等级用主相机 `GeometryUtility` 视锥平面判断，不依赖该 LOD renderer 的
  `isVisible`（Unity 可能正在渲染另一个等级）；
- 非 LODGroup 目标继续使用 `Renderer.isVisible`；
- `Container`（MunitionsContainer/fuelContainer 等）不再跳过，归入 `Static` 注册；
- `MaskAll` 也只画每个 group 的单一首选 LOD，避免之前“全 LOD 全画”的副作用。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.6 — 2026-12-06

新增两个 mask 诊断开关，用来区分“未注册 / isVisible=false / 深度遮挡”。

### 新增

- `99. Debug/MaskAll`：忽略 `Renderer.isVisible`，把所有已注册目标画进 mask。
  - 对象出现 → 已注册，问题在可见性或 LOD；
  - 仍不出现 → 未注册/不支持/绘制失败。
- `99. Debug/MaskNoDepth`：mask 前清空 VISR 深度，绕过 ZTest。
  - 对象出现 → 被深度预通道遮挡。
- UNREGISTERED 可见扫描增强：
  - Mesh/Skinned 之外的 renderer 类型直方图（Billboard/Sprite 等）；
  - 非灯光示例与灯光示例分开输出；
  - 每个示例标注是否属于 LODGroup；
  - 忽略场景（cloud/detail）的示例单独输出。
- 版本 0.2.6。

## 0.2.5 — 2026-12-05

可见性完全交给 Unity。

### 变更

- 删除 `FrameBatcher` 的自建可见性判断：
  - 球体视锥测试
  - `MaxTargetDistance`
  - `MinAngularSize`
  - 自定义 LODGroup 选级
- 现在只在通过 `enabled / activeInHierarchy / cullingMask / 座舱隐藏` 后使用
  Unity 的 `Renderer.isVisible`。
  - `isVisible` 已包含相机裁剪、LODGroup 当前等级/cross-fade；
  - 不再因为距离、角尺寸、LOD 近似误剔除 Unity 正在绘制的建筑/单位；
  - 代价是 mask 会绘制 Unity 认为可见的远景/小目标，并可能包含仅被阴影/探针相机看到的对象。
- 移除 `UnityRescuedCount` 与相关 HUD/日志（不再需要兜底）。
- 保留 `MaskDebug` 的“Unity 可见但未注册”扫描：注册侧仍是 mod 的唯一筛选来源。
- 移除 `VisrTuning.MaxTargetDistance` / `MinAngularSize`。

### 验证

- `dotnet build`：0 警告 0 错误。
- 注意：`Renderer.isVisible` 是“任意相机可见”且有一帧延迟；如果仍有缺口，
  下一步应查注册侧（日志中的 `UNREGISTERED` 示例）或 mask 绘制/材质，而不是可见性阈值。

## 0.2.4 — 2026-12-05

修正可见性诊断计数，并增加注册侧诊断。

### 说明

- 0.2.3 的 `unityRescued` 是累计值（没有在每帧 `Build` 开头清零），
  日志中的 2003 不是单帧数量。0.2.4 起每帧清零。
- 新增每帧救回原因：`frustum` / `lod`。
- HUD 与 mask debug 日志输出 `Unity-visible rescued: N (frustum X, lod Y)`。
- 静态扫描日志增加 `layer-skips` 直方图（哪些 layer 被跳过）。
- `MaskDebug` 下每 300 帧扫描一次“Unity 可见但未注册”的 renderer，
  输出 world/unit-owned/ignored 计数、layer 直方图与示例对象名。
  这可以直接区分：
  - 被可见性判断误剔除（`unityRescued > 0`）；
  - 根本没进 mask 目标集（`Unity-visible but UNREGISTERED > 0`）。

### 验证

- `dotnet build`：0 警告 0 错误。
- 未部署、未启动游戏。

## 0.2.3 — 2026-12-05

修复相机移动/旋转时部分建筑、单位从 mask 中消失。

### 原因

- `FrameBatcher.IsVisible` 用自定义球体视锥测试和缓存的 LODGroup 选级来判定可见性；
- Unity 的 `LODGroup` 是逐相机选择（支持 cross-fade/hysteresis），cross-fade 时可能同时渲染两个 LOD；
- 自定义 LOD 略与 Unity 实际绘制不一致时，被我们判为“非激活”的 LOD 条目会被整组隐藏；
- 自建球体测试用的 per-renderer bounds 也可能小于实际屏幕几何（skinned/静态批处理/动画部件）；
- 游戏侧没有运行时 `LODGroup`/`cullingMask`/`forceRenderingOff` 操作，因此掉落来自 mod 自己的逐帧筛选。

### 修复

- 增加 Unity `Renderer.isVisible` 兜底：Unity 认为可见的 renderer 不会再被视锥或 LOD 判断隐藏；
  - 距离/最小角尺寸仍是硬上限（成本控制），不会因兜底而无限绘制；
  - 兜底条目计入 `UnityRescuedCount`。
- 首次 mask 日志和 `99. Debug/MaskDebug` HUD 增加 `unityRescued` 计数，
  用于确认是否仍有被我们错误剔除的 Unity 可见对象。
- `MASK DEBUG` 模式下每 120 帧输出一次救援计数日志。

### 验证

- `dotnet build`：0 警告 0 错误。
- Unity batchmode：Composite vp/fp 编译通过，无 shader error。
- 未部署、未启动游戏；视觉仍未验收。

## 0.2.2 — 2026-12-05

新增 mask 调试视图。

### 新增

- `99. Debug/MaskDebug`：把 VISR 叠加层替换成按 mask 类别着色的半透明覆盖层。
  - Terrain / Static / Building F,E,N / Unit F,E,N / Water 各有独立颜色；
  - “有深度但没有 mask 条目”的区域显示品红，便于发现遮罩漏洞；
  - HUD 显示 `MASK DEBUG` 与颜色图例；
  - 调试视图忽略噪点和中心角度限制。
- 合成 shader 的混合状态改为材质属性 `_SrcBlend/_DstBlend`：
  正常 `One One` 加法，调试 `SrcAlpha OneMinusSrcAlpha` 覆盖。
- `_DebugMode/_SrcBlend/_DstBlend` 加入 DLL/bundle 属性校验。

### 验证

- `dotnet build`：0 警告 0 错误。
- Unity batchmode：Composite 的 vp/fp 编译通过，无 shader error。
- 未部署、未启动游戏；视觉仍未验收。

## 0.2.1 — 2026-12-05

修复“深度跳变不足时建筑/单位轮廓消失”。

### 修复

- 恢复区分 **Static / Building F/E/N / Unit F/E/N** 的 mask 通道：
  - 无阵营静态建筑与原地图设施不再并入 `Terrain`，潮湿地形的山脊阈值不再决定它们有没有轮廓；
  - 建筑与机动单位、不同阵营之间始终是不同的 mask 值。
- `SampleSolidRing` 移除 `(nd - depth) > max(4, depth * 5%)` 的深度兜底：
  建筑/单位/静态设施的轮廓现在**只来自 mask 类别边界**，
  不会因为深度接近而整条消失。
- `FrameBatcher` 的最小角尺寸筛选改为只作用于 `Static` 道具，
  不影响阵营建筑/单位。
- 水面海岸线检测把 `Static` 也视为陆地侧。
- 版本号与 dist 重建。

### 已知取舍

- mask 只编码类别、不编码对象 ID，因此**同类别相邻对象**（两辆同阵营坦克、
  两栋 Static 建筑）仍会合并成一个轮廓；这条限制现在从“深度相关、会闪烁”
  变成“确定性的合并”。要彻底拆开需要逐对象 ID 和额外的 mask 通道。

## 0.2.0 — 2026-12-05

最简功能版。

### 新增

- **统一轮廓**：地形边缘、海岸线、单位/建筑轮廓共用一组
  `Outline.Color / Width / Intensity`。
- **两种填充**：`ObjectFill`（地形/建筑/单位内部）与 `SkyFill`，
  删除地形/静态设施/海岸线的独立填充与配色。
- **夜视仪风格噪点**：`4. Noise/Enabled`、`Strength`；30 Hz 动态颗粒，加法叠加。
- **中心角度限制**：`5. Center limit/Enabled`、`Angle`；
  以相机垂直 FOV + 宽高比把像素还原为视角方向，整个叠加层在锥角外平滑淡出。

### 移除

- 8 组独立阵营/工种配色与 Simple mode。
- 地形山脊灵敏度/强度/开关、海岸线颜色/宽度/强度等独立配置。
- `MaxDistance`、`MinAngularSize`、`IncludeMissiles`、`IncludeStatics`、
  `MinPropSize`、`VerboseLogging` 配置项；固定值移入 `VisrTuning` 和 shader 常量。
- `Log.Info` / 每 120 帧的 verbose 帧日志。

### 保留

- 透明材质剔除（`SolidClassifier`）与基于透明剔除结果生成的单一深度预通道。
- 双 pass 管线、mask 二值边界轮廓、实例化批处理、水面海岸线来源、径向菜单/HUD。

### 验证

- `dotnet build`（Release）：0 警告 0 错误。
- Unity batchmode：`novisr.shaders` 由 2022.3.62f2c1 构建，
  日志中 Composite/Mask/Depth 的 vp/fp 均编译成功。
- `dist/` 重新生成 DLL + bundle + `SHA256SUMS`。
- 未部署、未启动游戏；视觉仍未验收。

## 0.1.1 — 2026-12-03

- **健壮性**：mask pass 异常时先恢复相机 color/depth 目标，再记录错误，
  避免 URP 后续 pass 继续渲染到 VISR 私有 RT。
- 版本号同步到 `VisrInfo` / csproj / dist。
- 视觉仍未验收；没有 `visual/NNNN` 标签。

## 0.1.0 — 2026-12-03

从零重写，替换旧 `NOBNV` 原型。

### 新增

- 单程序集 `NOVISR.dll`：Core / Targets / Rendering / UI 分层。
- URP 双 pass：
  - `AfterRenderingTransparents`：非 MSAA 线性深度预通道 + 单通道 R8 分类 mask；
  - `AfterRenderingPostProcessing`：加法全屏合成。
- 一个目标集合：地图静态扫描（地形 + Statics 设施）+ 4Hz 单位刷新
  （`Building` / `Aircraft` / `Missile` / `Ship` / `GroundVehicle`）。
- `SolidClassifier`：按材质缓存不透明性；透明对象不写深度、不进 mask。
- `FrameBatcher`：视锥/距离/角尺寸筛选 + `DrawMeshInstanced` + 持久批次。
- Mask 二值边界轮廓：建筑/单位上下左右完整；地形与天空交界线。
- 单通道 R8 mask，通道值 = `VisrCategory` 索引，点采样。
- 水面只作为海岸线来源：`Water` 通道不填充、不描边；陆地/水边界输出海岸线。
- 天空填充、地形填充、静态设施填充；8 组独立配色 + Simple mode。
- 独立按键（默认 `V`）、主径向菜单 `VISR` 项、左上角 HUD。
- 三个 shader（Depth / Mask / Composite）+ Unity 2022.3.62f2c1 工程与 batchmode 构建脚本。
- `dist/` 发布 DLL + `novisr.shaders`；`tools/build.ps1`、`tools/build-shaders.ps1`。

### 移除（相对旧原型）

- 三张 ARGB32 mask、三次清屏、三套批处理；
- 深度梯度轮廓（只在上缘出线）；
- 以 mask alpha 判断海岸线；
- 水面全屏代理参与填充/描边；
- 任何地形预构建、CPU 深度采样、`renderer.isVisible` 作为唯一可见性判据。

### 已知问题

- 视觉尚未验收；没有 `visual/NNNN` 标签。
- 天空判定依赖“没有不透明几何”；星空/太阳若为全屏 opaque 会影响天空填充。
- opaque 队列里的伪透明材质仍会写 VISR 深度。
- 同通道相邻建筑合并轮廓；合并城市网格无法拆单栋。
- 静态 LOD 可能重复绘制，需在测试中评估。

### 验证

- `dotnet build`：0 警告 0 错误。
- Unity batchmode：`novisr.shaders` 96,608 字节，包含 `Hidden/NOVISR/Depth`、`Mask`、`Composite` 三个 shader。
- `dist/NOVISR.dll` 0 警告 0 错误；bundle 由 AssetStudio 验证恰好包含 3 个 Shader 资源。
- `dist/SHA256SUMS` 记录本次发布文件的 SHA256。
- 在干净 clone 中验证：`dotnet build` 与 `tools/build-shaders.ps1` 都能从仓库内容重建。
- 未部署、未启动游戏。
