# 02 — 旧原型失效机理与可复用结论

> 旧实现归档在 `archive/proto-0044-approx/`，标签 `proto/0044-approx`。
> 本文只记录**为什么重写**，以及哪些已验证的结论被新架构继承。

## 1. 已验证可行（新项目继承）

| 结论 | 新项目如何使用 |
| --- | --- |
| BepInEx 5 + URP 运行时 `ScriptableRenderPass` 可注入 | `VisrRenderer` 订阅 `RenderPipelineManager.beginCameraRendering`，向主相机的 `ScriptableRenderer` 入队两个 pass |
| 自定义 shader 的 AssetBundle 可被游戏加载 | `novisr.shaders` 与 DLL 同目录，`ShaderBundle` 从插件目录加载 |
| Unity 2022.3.62f2c1（中国版）编译的 bundle 可加载 | `unity/ProjectSettings/ProjectVersion.txt` 固定该版本 |
| `AfterRenderingTransparents` 渲染 mask、`AfterRenderingPostProcessing` 合成 | 新管线沿用这两个事件 |
| 8 配色 + SimpleMode + 天空 + 径向菜单 + 按键的框架 | 保留配置模型，重写数据通路 |
| `DrawMeshInstanced` + 持久批次 + 材质不透明性缓存 | `FrameBatcher` + `SolidClassifier` |
| 相机深度纹理在 URP + MSAA 下不可靠 | 新管线不使用 `_CameraDepthTexture`，改为自己的非 MSAA 深度预通道 |

## 2. 旧管线的六个结构性失败

### 2.1 两个筛选条件，两套深度来源

旧 `TerrainFusionOutline` 的深度预通道用 `context.DrawRenderers` 绘制**全部 opaque**，
而 mask 只绘制 registry 里的 terrain/props/units，并且每个 submesh 单独做 `IsOpaqueSubmesh`。
两边的集合、材质判定、时机都不完全一致。结果是：

- 某个 renderer 在深度里存在、在 mask 里缺失 → 它背后的轮廓被错误剔除；
- 某个 renderer 在 mask 里存在、在深度里缺失 → mask 直接画到最前面，看起来像“黑色物体/洞”；
- 为了补洞又叠加更多 pass，造成重复全量渲染与卡顿。

**新规则：一个 `TargetSet`、一套 `SolidClassifier`、一个深度来源。**
mask 的深度测试与合成的天空判定都读取同一张 `NOVISR Depth`。

### 2.2 用深度梯度当轮廓

旧 shader 的 `DepthEdge` 只检测“邻居比中心更远”，且阈值是 `max(MinStep, depth * DepthScale)`。
这天然只会点亮物体朝屏幕外侧/上侧的一圈：

- 建筑底部与地面相接处深度差很小，低于阈值 → 只有顶部轮廓；
- 地形上任何深度跳变都会出线 → 看起来像等高线/地形网格线；
- 远处阈值增大 → 轮廓断裂。

**新规则：轮廓来自 mask 的二值边界，不来自深度梯度。**
只要一个像素属于目标、半径内有像素不属于它（或属于天空），就出线；
上下左右、远近、朝向完全对称。深度只负责两件事：遮挡测试、天空判定。

### 2.3 三张 mask、三次清屏、三套批处理

旧实现为 12 个通道分配了 3 张 ARGB32 mask，每个 mask 一次
`SetRenderTarget + ClearRenderTarget + 遍历批次`。这带来：

- 3 倍的全屏 clear 与 3 倍的 bandwidth；
- 三套 `MaskKey` 字典、三种绘制顺序，分类一变就要同步三处；
- 通道增加时只能继续加 RT。

**新规则：单通道 R8 mask，像素值就是 `VisrCategory` 索引（0–13）。**
一次清屏、一次批次遍历、一次绘制。分类数量只影响 shader 里的 if 链，不影响 RT 数量。

### 2.4 水面全屏代理参与 mask 与填充

旧实现把 `Datum.LocalSeaY` 上的大 quad 画进 `GroundUnit` mask，并且：
- `Center/CoastEdge` 的判据依赖这个 mask 的 alpha；
- 填充计算没有把水单独排除；
- 水下地形与整片海都可能进入 fill 通路。

**新规则：水只有一个用途——海岸线。**
水画进 mask 的 `Water` 通道，但合成 shader 对 `Water` 的 fill 恒为 0，
只有“陆地/设施 ↔ 水”的边界才输出海岸线颜色。天空填充要求 mask 为空且深度为远平面。

### 2.5 透明材质只在部分环节被过滤

旧代码在 mask 批次里调用 `IsOpaqueSubmesh`，但：
- 深度预通道不知道这个分类；
- 填充与描边共用 mask，没有独立的透明判定；
- 灯光贴图/玻璃如果落在 Geometry 队列，会写深度。

**新规则：`SolidClassifier` 是唯一判定。**
它在扫描/刷新阶段对每个材质求值一次并缓存；mask 只包含 classifier 判为 solid 的 submesh。
深度预通道使用 `RenderQueueRange.opaque`，与 classifier 的“非透明”语义保持一致。
透明对象既不写 mask，也不写 VISR 深度；它们的像素只会被最终加法合成覆盖。

### 2.6 合成时机与 NVG

旧实现把合成放在 `AfterRenderingPostProcessing`，这一点是对的。
新项目保留该事件，并确保合成是**加法**（`Blend One One`），不读取相机颜色，
因此夜视的绿色滤镜、曝光、Bloom 不会给 VISR 染色；同时 VISR 也不会被后续 tonemap 处理。

## 3. 旧代码中值得保留的小技巧

- `GameAssets.i.terrainMaterial` 与 `MeshCollider.sharedMaterial` 比对，是当前版本识别地形 tile 的可靠办法。
- `PhysicsLayers.Statics == 6`、`Water == 4`、`Cockpit == 3` 用于扫描过滤。
- `UnitRegistry.allUnits` + `Unit.partLookup` 能覆盖单位的所有可渲染部件。
- `Canvas` 外的 `OnGUI` 足以显示左上角状态。
- 克隆 `RadialMenuAction`（ActionType.Nightvis）注入主径向菜单，再在 `TriggerAction` 前缀拦截，是可行的。

## 4. 明确不再使用

- `TerrainFusionOutline.cs` 的三 mask / 深度梯度 / 全屏水代理实现；
- 任何地形预构建、Mesh 读写、CPU 深度采样；
- `renderer.isVisible` 作为唯一可见性判据（改用相机视锥 + 距离 + 角尺寸）；
- 在 `AfterRenderingPostProcessing` 之前读取相机颜色做合成。
