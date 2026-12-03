# 03 — 架构

## 1. 设计不变量

这五条是后续任何改动都不能破坏的约束：

1. **一个目标集合**：每帧进入 VISR 的 renderer 只在 `TargetRegistry` 中分类一次，
   深度、mask、填充、描边使用同一份结果。
2. **一个深度来源**：`NOVISR Depth`（非 MSAA，RFloat + 24-bit depth）。
   mask 对它做 `ZTest LEqual`，合成用它的 R 通道判定天空。绝不混用 `_CameraDepthTexture`。
3. **一个透明判定**：`SolidClassifier` 按材质缓存 `isSolid`。
   透明对象不进入 mask，也不进入 VISR 深度。
4. **轮廓 = mask 边界**：不使用深度梯度生成建筑/单位轮廓；
   深度梯度不参与任何轮廓判定。
5. **合成 = 加法**：`Blend One One`，不采样相机颜色，放在 `AfterRenderingPostProcessing`。

## 2. 模块

单程序集 `NOVISR.dll`，按命名空间分层。BepInEx 只需部署一个 DLL + 一个 bundle。

```text
src/NOVISR/
├── Plugin.cs                 BepInEx 入口：配置、状态、注册表、渲染器生命周期
├── Core/
│   ├── VisrInfo.cs           GUID / 名称 / 版本 / bundle 文件名
│   ├── VisrConfig.cs         全部 ConfigEntry
│   ├── VisrState.cs          VISR 开关（独立于夜视）
│   ├── VisrCategory.cs       mask 通道枚举 + 判定扩展
│   ├── Log.cs                日志门面
│   └── ColorUtil.cs          sRGB -> linear
├── Targets/
│   ├── TargetRegistry.cs     地图静态扫描 + 4Hz 单位刷新 + 水来源
│   ├── TargetBuilder.cs      renderer -> solid submesh 列表
│   ├── SolidClassifier.cs    材质不透明性缓存
│   ├── FactionResolver.cs    友方/敌方/中立
│   ├── WaterSource.cs        水面 mesh + matrix（优先游戏水面，缺失时用代理 quad）
│   └── TargetEntry.cs        renderer 条目
├── Rendering/
│   ├── VisrRenderer.cs       相机钩子 + 两个 ScriptableRenderPass
│   ├── FrameBatcher.cs       视锥/距离/角尺寸筛选 + 实例化批次
│   ├── VisrTargets.cs        Depth / Mask RenderTexture
│   ├── ShaderBundle.cs       AssetBundle 加载
│   ├── Palette.cs            配置 -> 每通道最终颜色
│   └── ShaderIds.cs          PropertyToID 常量
└── UI/
    ├── VisrController.cs     按键、输入门控、左上角 HUD
    └── VisrRadialMenu.cs     径向菜单 Harmony 注入
```

> 为什么不是五个 DLL：BepInEx 的插件发现、依赖解析和升级都以文件夹为单位。
> 一个 55KB 的 DLL 比五个需要同步版本的 DLL 更容易部署与回滚；
> 分层通过命名空间与文件夹保持，渲染/目标/配置之间没有环形引用。

## 3. 每帧流程

```text
CameraStateManager.mainCamera (Base camera, VISR active)
│
├─ beginCameraRendering
│    registry.Tick()                        // 地图变化检测 + 单位 4Hz 刷新
│    renderer.EnqueuePass(VisrMaskPass)     // AfterRenderingTransparents (500)
│    renderer.EnqueuePass(VisrCompositePass)// AfterRenderingPostProcessing (600)
│
├─ VisrMaskPass
│    1. targets.Ensure(w, h)                // 全分辨率、非 MSAA
│    2. depth.Clear(FAR=1e6, depth=1)
│    3. context.DrawRenderers(cull, depthMaterial, opaque queue)
│       ShaderTagId: UniversalForward / UniversalForwardOnly /
│                    SRPDefaultUnlit / LightweightForward
│    4. mask.Clear(0) ; bind(mask.color, depth.depth)
│    5. FrameBatcher.Draw(mask容量)          // 实例化 + DrawRenderer(skinned)
│    6. water.Draw(mask, Water)             // ZWrite On，最后画
│    7. restore(cameraColor, cameraDepth)
│
└─ VisrCompositePass
     material.SetTextures(mask, depth)；设置颜色/宽度/强度
     cmd.DrawMesh(fullscreenQuad, additive material)
```

### 3.1 为什么 mask 在 `AfterRenderingTransparents`

- 此时不透明、天空盒、透明都已写入相机颜色；我们只写自己的 RT，不会打乱 URP 的 transparent 状态。
- 合成在 post 之后，因此夜视的滤镜/曝光/Bloom 已经完成，VISR 不会被改色。
- 云雾/烟雾/透明特效不写 VISR 深度，所以不会遮挡轮廓。

### 3.2 深度预通道覆盖范围

- 相机 `cullingMask` + 队列 `Geometry(2000) .. Transparent-1(2999)`。
  **Background(1000) 被排除**：星空/天空穹顶/太阳精灵通常在该队列，
  如果把它们写进深度，整片天空都会被判定为实体。
- 四个 `ShaderTagId` 覆盖 URP 的 forward/only/unlit/legacy pass。
- 材质使用 `Hidden/NOVISR/Depth`：`Cull Off`、`ZWrite On`、颜色 = `-viewPos.z`（线性米）。
- 不使用 MSAA（RT `antiAliasing = 1`），避免 URP 深度纹理的 MSAA/解析问题。

如果某个不透明渲染器没有这四个 tag 中的任何一个，它不会写 VISR 深度，
从而不会遮挡 VISR——这是已知边界，见 §8。

## 4. Mask 通道

| 值 | 通道 | 来源 | 填充 | 描边 |
| ---: | --- | --- | --- | --- |
| 0 | None | 无 | 天空填充（仅 depth == FAR） | 邻接实体的天空侧 |
| 1 | Terrain | 地图地形 tile | Terrain Fill | 地形/天空边界 |
| 2 | Static | Statics 层静态设施 | Static Fill | 设施/天空边界 |
| 3–5 | Building F/E/N | `Building` 单位，按阵营 | Building Fill | 与任何不同通道相邻 |
| 6–7 | Air F/E | `Aircraft`（可选 `Missile`） | Unit Fill | 同上 |
| 8–9 | Sea F/E | `Ship` | Unit Fill | 同上 |
| 10–11 | Ground F/E | `GroundVehicle` | Unit Fill | 同上 |
| 12 | UnitNeutral | 无阵营的空中/海上/地面单位 | Unit Fill | 同上 |
| 13 | Water | 水面 mesh（或代理 quad） | **无** | **无**（只参与海岸线） |

- 值以 `index / 255` 写入 R8，点采样；shader 侧 `round(r * 255)` 还原。
- R8 不支持时回退 ARGB32，逻辑不变。
- `VisrCategory` 与 `Composite.shader` 的 `CAT_*` 常量必须同步修改。

## 5. 合成数学

设 `c = Mask(uv)`，`d = Depth(uv)`，`sky = c == 0 && d > SkyDepth`。

**填充**

```text
fill = sky              ? SkyFill * SkyFillStrength
     : c is solid       ? FillColor(c) * FillStrength(c)
     : 0                                  // 水、树木等非目标实体不填充
```

**轮廓**（8 邻域，半径 `Width` 像素）

| 中心 | 条件 | 结果 |
| --- | --- | --- |
| 水 | 邻居是 Terrain/Static | 海岸线 |
| Terrain | 邻居是天空 | 地形颜色描边 |
| Terrain | 邻居是水 | 海岸线（不画地形线） |
| Static | 邻居是天空 / 不同通道 | 设施颜色描边（含底边） |
| Static | 邻居是水 | 海岸线 |
| Building/Unit | 邻居通道 != 中心通道 | 中心颜色描边 |
| 天空 | 邻居是实体（Terrain/Static/Building/Unit） | 用邻居颜色描边（把线加宽到天空侧） |
| 其他 | — | 无 |

- 建筑/单位底部与地形相接时，中心是 Building、邻居是 Terrain，通道不同 → 完整底边。
- 建筑顶部与天空相接时，中心是 Building、邻居是 None → 同样出线。
- 因此上/下/左/右完整，不再依赖深度阈值。
- 海岸线在“陆地侧 + 水侧”各画一次，形成跨边界的一条线；水面本身没有 fill。

**输出**

```text
color = fill + OutlineColor(cat) * Intensity + CoastColor * CoastStrength * Intensity
```

## 6. 目标分类

### 6.1 静态地图

`LevelInfo.LoadedMapSettings` 变化时扫描一次 `map.GetComponentsInChildren<MeshRenderer>(true)`：

- 地形：`MeshCollider.sharedMaterial == GameAssets.i.terrainMaterial`（同旧原型，已验证 369 tiles）。
- 静态设施：`layer == PhysicsLayers.Statics`、父级有 `Collider`、包围盒半径 ≥ `MinPropSize`、
  不在 `Unit` 之下。
- 跳过 Water 层与水面 shader；跳过没有 mesh/material 的 renderer。

### 6.2 单位

每 0.25s（4Hz）遍历 `UnitRegistry.allUnits`：

- 跳过 `disabled`、非激活、`Scenery/Container/Observer/PilotDismounted`。
- 类型 → 通道：`Building`、`Aircraft`、`Missile`（可关）、`Ship`、`GroundVehicle`。
- 阵营：`GameManager.GetLocalHQ` 的 `faction` vs `unit.NetworkHQ.faction`；
  HQ/faction 为空 → Neutral。
- renderer 缓存：`unit.transform` + `unit.partLookup` 的 `GetComponentsInChildren<Renderer>`，
  只保留 `MeshRenderer`/`SkinnedMeshRenderer`，每个 submesh 用 `SolidClassifier` 过滤一次。
- `partLookup.Count` 变化时重建该单位的部件缓存（部件分离/销毁）。
- 每帧只做视锥、距离、角尺寸与矩阵打包。

### 6.3 可见性

- `renderer.enabled && gameObject.activeInHierarchy`
- `(camera.cullingMask & (1 << layer)) != 0`，与深度预通道一致；
  座舱专用层/HUD 层不会在外部视角被错误描边。
- `GeometryUtility.TestPlanesAABB(frustum, bounds)`
- 距离：非地形 > `MaxDistance` 跳过；地形不设距离上限（山脊要一直可见）。
- 角尺寸：`radius / distance < MinAngularSize` 跳过（城市性能）。

## 7. 性能

| 项 | 策略 |
| --- | --- |
| 地形预构建 | 无 |
| 静态扫描 | 每次地图加载一次，约 2k renderer |
| 单位分类 | 4Hz，renderer/材质结果缓存 |
| 材质判定 | 每个 `Material` 只算一次，字典缓存 |
| mask 绘制 | 按 (mesh, submesh, category) 实例化，每批 ≤1023 |
| CPU | 每帧只做视锥/打包；无 `GetComponentsInChildren`、无 `GetTag`、无 `Shader.Find` |
| GPU | 深度预通道只写 R + depth；mask 单通道 R8 一次清屏 |
| 分辨率 | 全分辨率（跟随 `cameraTargetDescriptor`，与 render scale 一致） |
| 透明 | 不写深度、不进 mask，不产生额外 pass |

### 7.1 水面来源

`WaterSource` 按优先级解析：

1. `LevelInfo.waterPlane`（私有序列化字段，反射读取）对应的 `MeshRenderer`；
2. `LevelInfo.ocean` 子树里“Water 层或 water/ocean shader”评分最高的 renderer；
3. `LevelInfo` 子树里同样条件的 renderer；
4. 以上都失败时，用一个跟随相机 XZ、位于 `Datum.LocalSeaY` 的代理 quad。

水面只写 mask 的 `Water` 通道，合成侧对它没有 fill/outline；
它存在的唯一目的是让“陆地/设施 ↔ 水”的边界可被检测到。

## 8. 已知限制（需要在测试中确认）

1. **天空判定依赖“没有不透明几何”**。如果游戏把星空/太阳等画成 opaque 且覆盖全屏，
   天空填充会失效。当前假设它们位于透明队列/天空盒；需要测试场景 1/2 验证。
2. **opaque 队列里伪装的透明材质**会写 VISR 深度（`DrawRenderers` 无法逐材质过滤）。
   若发现玻璃/灯牌遮挡轮廓，需要改为自有 occluder 列表或运行时材质队列修正。
3. **同通道相邻物体合并轮廓**：两栋同为敌方的建筑贴在一起时，只画外轮廓，不画接缝。
   这是 mask 边界法的固有限制；网格合并的地图建筑同理。
4. **LOD**：静态扫描包含所有 LOD 级别；mask 可能重复绘制同一物体的多个 LOD，
   视觉上形状一致但增加 GPU 开销。若城市掉帧，优先加 LOD 去重。
5. **合并网格**：地图上合并的整片城市网格无法拆成单栋，只能得到合并轮廓。
6. **相机深度不使用**：因此水下、后处理深度相关特性不参与 VISR；这也是 MSAA 问题的规避手段。
