# Changelog

本项目遵循“每个可回退状态都有提交/标签”的原则。
`visual/NNNN` 标签只在 5 场景截图验收通过后创建。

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
