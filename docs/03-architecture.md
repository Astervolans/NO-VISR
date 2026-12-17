# 03 — 架构

## 1. 设计不变量

这七条是后续任何改动都不能破坏的约束：

1. **一个目标集合**：每帧进入 VISR 的 renderer 只在 `TargetRegistry` 中分类一次，
   深度、mask、填充、描边使用同一份结果。
2. **一个深度来源**：`NOVISR Depth`（非 MSAA，RFloat + 24-bit depth）。
   mask 对它做 `ZTest LEqual`，合成用它的 R 通道判定天空。绝不混用 `_CameraDepthTexture`。
3. **一个透明判定**：`SolidClassifier` 按材质缓存 `isSolid`。
   透明对象不进入 mask，也不进入 VISR 深度。
4. **建筑/单位/静态设施轮廓 = mask 类别边界**：`SampleSolidRing` 只比较类别，
   不再用深度跳变兜底；深度只用于天空判定、海岸线接触和地形内部山脊。
5. **合成 = 加法**：`Blend One One`，不采样相机颜色，放在 `AfterRenderingPostProcessing`。
6. **一套样式**：地形边缘、海岸线、单位/建筑轮廓共用同一个颜色/线宽/强度；
   填充只有物体填充与天空填充两种。
7. **可选效果不破坏基本层**：夜视噪点与中心角度限制都只作用于最终加法输出；
   关闭时输出与最简行为一致。

## 2. 模块

单程序集 `NOVISR.dll`，按命名空间分层。BepInEx 只需部署一个 DLL + 一个 bundle。

```text
src/NOVISR/
├── Plugin.cs                 BepInEx 入口：配置、状态、注册表、渲染器生命周期
├── Core/
│   ├── VisrInfo.cs           GUID / 名称 / 版本 / bundle 文件名
│   ├── VisrConfig.cs         最简配置（总开关/统一轮廓/两种填充/噪点/中心角度）
│   ├── VisrTuning.cs         最简版固定调参（道具尺寸/天空深度/羽化/噪点帧率）
│   ├── VisrState.cs          VISR 开关（独立于夜视）
│   ├── VisrCategory.cs       mask 通道枚举 + 判定扩展
│   ├── MultiplayerGuard.cs   多人检测 / 全员强制 Limited / 退出恢复配置
│   ├── Diag.cs               编译期开关：发行版无诊断代码
│   ├── VisrPerfMonitor.cs    环形性能采样与 CSV/摘要导出（仅开发版）
│   ├── Log.cs                日志门面
│   └── ColorUtil.cs          sRGB -> linear
├── Targets/
│   ├── TargetRegistry.cs     地图静态扫描 + 分帧限时单位刷新 + 水来源
│   ├── TargetBuilder.cs      renderer -> solid submesh 列表
│   ├── SolidClassifier.cs    材质不透明性缓存
│   ├── FactionResolver.cs    友方/敌方/中立 + 数据链探测判定（trackingDatabase）
│   ├── WaterSource.cs        水面 mesh + matrix（优先游戏水面，缺失时用代理 quad）
│   └── TargetEntry.cs        renderer 条目
├── Rendering/
│   ├── VisrRenderer.cs       相机钩子 + 两个 ScriptableRenderPass
│   ├── FrameBatcher.cs       兜底静态目标/单位空间网格 + 视锥/LOD 筛选 + 实例化批次
│   ├── StaticDrawRenderers.cs 静态目标 DrawRenderers 白名单分组通道
│   ├── SpatialGrid.cs        静态目标/地形/静止单位组 XZ 空间网格
│   ├── HiZCuller.cs          Hi-Z 深度金字塔 + GPU 间接裁剪
│   ├── VisrTargets.cs        Depth / Mask RenderTexture
│   ├── ShaderBundle.cs       AssetBundle 加载
│   ├── Palette.cs            配置 -> 统一轮廓/两种填充的最终颜色
│   └── ShaderIds.cs          PropertyToID 常量
└── UI/
    ├── VisrController.cs     按键、输入门控、左上角 HUD（含 LIMITED 标识）、mask 调试图例
    ├── ConfigMenuPatch.cs    可折叠分组 + 未解锁时隐藏 99. Debug + 联机锁定 Mode
    ├── HslColorDrawer.cs     颜色项 HSL 取色器
    ├── VisrUnitDump.cs       诊断单位导出（仅开发版）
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
│    3. mask.Clear(0)
│    4. MRT: depth+mask 一次绘制实体          // ZTest LEqual / ZWrite On
│    5. water.Draw(mask, Water)             // 实体之后，ZTest LEqual，盖住海床
│    6. water.Draw(depth, Water)            // 水面线性深度，最后写
│    7. restore(cameraColor, cameraDepth)
│
└─ VisrCompositePass
     material.SetTextures(mask, depth)；设置统一轮廓/两种填充/噪点/中心角度
     cmd.DrawMesh(fullscreenQuad, additive material)
```

### 3.1 为什么 mask 在 `AfterRenderingTransparents`

- 此时不透明、天空盒、透明都已写入相机颜色；我们只写自己的 RT，不会打乱 URP 的 transparent 状态。
- 合成在 post 之后，因此夜视的滤镜/曝光/Bloom 已经完成，VISR 不会被改色。
- 云雾/烟雾/透明特效不写 VISR 深度，所以不会遮挡轮廓。

### 3.2 深度预通道覆盖范围

- 深度和 mask 来自**同一个** `FrameBatcher` 实体集合：`SolidClassifier` 判为 solid 的
  submesh 才写深度；透明、粒子、水面等不进入深度。
- `SolidClassifier` 的判定：队列在 `Geometry(2000)..Transparent-1(2999)`、
  `RenderType` 不含 transparent/overlay、shader/材质名不含透明标记、
  `_Surface/_Mode/_ZWrite/_DstBlend/_SrcBlend` 与透明关键字检查通过。
  **Background(1000) 被排除**：星空/天空穹顶/太阳精灵通常在该队列，
  如果把它们写进深度，整片天空都会被判定为实体。
- 材质使用 `Hidden/NOVISR/Depth`：`Cull Off`、`ZWrite On`、颜色 = `-viewPos.z`（线性米）。
- 不使用 MSAA（RT `antiAliasing = 1`），避免 URP 深度纹理的 MSAA/解析问题。

如果某个不透明渲染器没有被 `TargetRegistry` 收录（没有 mesh、层级被跳过等），
它不会写 VISR 深度，从而不会遮挡 VISR——这是已知边界，见 §8。

### 3.3 静态目标 DrawRenderers 通道（1.0.6）

- 满足全部准入条件的静态地图目标由 [StaticDrawRenderers](src/NOVISR/Rendering/StaticDrawRenderers.cs) 通过
  Render Graph `RendererList` + `CommandBuffer.DrawRendererList` 分组绘制（Unity 6 / URP 17）：全部子网格为实体材质、Cull 模式统一、非静态合批、
  原 shader 具备 URP forward pass、LODGroup 完整且类别受支持。
- 在 `Renderer.renderingLayerMask` 的最高 10 位（22..31）中按「5 种静态类别 × 2 种 Cull 模式」各保留 1 bit 做白名单；
  每组一次 `DrawRendererList`，使用该类别的 `NOVISR Depth` 覆盖材质并限定在 `Geometry..Transparent-1` 队列。
  保留位在扫描/类别变化时写入，地图卸载或插件销毁时清除；若场景已有对象/灯光占用保留位则整体回退旧路径。
- 混合透明/实体材质、静态合批、LOD 不完整等目标继续由 `FrameBatcher` 旧路径逐子网格绘制；
  `MaskAll` 调试模式也整体绕过新通道以保持“强制全画”语义。
- 两种路径仍写入同一组 Depth/Mask MRT 目标，保持单次 MRT 深度+类别来源；Hi-Z 只裁剪剩余的间接批次。

## 4. Mask 通道

```text
0 None / 1 Terrain / 2 Static /
3 Building F / 4 Building E / 5 Building N /
6 Unit F / 7 Unit E / 8 Unit N / 9 Water
```

| 值 | 通道 | 来源 | 最简版样式 |
| ---: | --- | --- | --- |
| 0 | None | 无几何 | 天空填充；邻接实体时在天空侧补线 |
| 1 | Terrain | 地图地形 tile、Scenery | 物体填充 + 统一轮廓（含山脊） |
| 2 | Static | 无阵营静态设施/建筑 | 物体填充 + 统一轮廓 |
| 3–5 | Building F/E/N | 阵营建筑、机场设施 | 物体填充 + 统一轮廓 |
| 6–8 | Unit F/E/N | 空中/海上/地面机动单位 | 物体填充 + 统一轮廓 |
| 9 | Water | 水面 mesh（或代理 quad） | **无填充/无独立描边**，只参与海岸线 |

- 值以 `index / 255` 写入 R8，点采样；shader 侧 `round(r * 255)` 还原。
- R8 不支持时回退 ARGB32，逻辑不变。
- `VisrCategory` 与 `Composite.shader` 的 `CAT_*` 常量必须同步修改。
- 最简版里 1–8 共用同一套颜色/线宽/强度；保留分类只是为了区分 mask 边界：
  - `SampleSolidRing` 只比较“邻居通道是否不同”，**不再用深度跳变兜底**；
  - 地形/建筑/单位/静态设施互不相同，因此它们的交界都始终有轮廓；
  - 同类对象（例如两辆同阵营坦克）在 mask 中同值，会合并为一个轮廓——
    这是 mask 边界法的固有限制，需要逐对象 ID 才能拆开。
- 水面通道不填充、不描边，只用于找陆地/水面交界。

## 5. 合成数学

设 `c = Mask(uv)`，`d = Depth(uv)`，`sky = c == 0 && d > SkyDepth`。

**填充（只有两种）**

```text
fill = sky        ? SkyFill * SkyFillStrength
     : c is solid ? ObjectFill * ObjectFillStrength
     : 0                                  // 水不填充
```

**轮廓**（8 邻域，半径 `Outline.Width` 像素）

| 中心 | 条件 | 结果 |
| --- | --- | --- |
| 水 | 邻居是 Terrain/Static 且深度接近 | 海岸线 |
| 水 | 邻居是 Terrain/Static 且在近处 | 地形/设施轮廓 |
| 地形 | 邻居是天空 | 地形轮廓（山脊/天际线） |
| 地形 | 邻居是水 | 海岸线（不画地形线） |
| 地形 | 邻居也是地形且有凸起 | 内部山脊轮廓（固定灵敏度 0.025） |
| 建筑/单位/静态设施 | 邻居通道不同 | 统一轮廓（含底边） |
| 天空 | 邻居是实体 | 在天空侧补统一轮廓 |
| 其他 | — | 无 |

- 建筑/单位/静态设施的轮廓**只来自 mask 通道边界**，不会因为深度跳变不足而消失。
- 同类对象相邻时 mask 同值，不画接缝；见 §4 的固有限制。
- 建筑/单位底部与地形相接时通道不同 → 完整底边；顶部接天空 → 同样出线。
- 海岸线在“陆地侧 + 水侧”各画一次，形成跨边界的一条线；水面本身没有填充。

**输出**

```text
color = fill
      + OutlineColor * OutlineIntensity * (outline + ridge * 0.85)
      + OutlineColor * OutlineIntensity * coast
color += noise(uv) * NoiseEnabled * NoiseStrength * 0.10
color *= centerLimitMask(uv)
```

### 5.1 夜视噪点

- 每个 mask 像素一个颗粒：`hash(floor(uv * _VisrMask_TexelSize.zw) + frameSeed)`。
- 时间由 CPU 按 30 Hz 量化（`VisrTuning.NoiseFrameRate`），避免跟随高刷新率闪烁过快。
- `n * n` 让大部分颗粒偏暗、少量亮斑，接近传感器噪声。
- 噪点是加法叠加，只提亮；强度 0 或关闭时完全不影响输出。

### 5.2 中心角度限制

- CPU 每帧传入：垂直半 FOV 的正切、渲染目标宽高比、半锥角（弧度）、羽化（固定 6°）。
- shader 把像素 NDC 还原为视空间方向：

  ```text
  dir = float2(ndc.x * aspect, ndc.y) * tanHalfFovY
  angle = atan(length(dir))
  mask = 1 - smoothstep(max(0.002, halfAngle - feather), halfAngle, angle)
  ```

- 圆锥绕视线前方旋转对称，因此 UV 的 V 翻转不影响结果。
- 整个叠加层（填充、轮廓、海岸线、噪点）都乘以该 mask；角度 180° 时 mask 恒为 1。

### 5.3 Mask 调试视图

`99. Debug/MaskDebug=true` 时，合成 shader 在正常填充/轮廓之前提前返回：

```text
debugColor(center, sky)
  center == 0 && sky      -> 深蓝（天空）
  center == 0 && !sky     -> 品红（有深度但无 mask 条目，提示漏洞）
  center == 1             -> 绿（Terrain）
  center == 2             -> 黄褐（Static）
  center == 3/4/5         -> 蓝/红/灰（Building F/E/N）
  center == 6/7/8         -> 亮绿/橙/米白（Unit F/E/N）
  center == 9             -> 深蓝偏亮（Water）
```

- 材质在调试模式把 `_SrcBlend/_DstBlend` 从 `One/One` 切成 `SrcAlpha/OneMinusSrcAlpha`，
  所以看到的是**半透明覆盖层**，场景仍可辨认。
- 调试视图不应用噪点、中心角度限制、填充和轮廓。
- HUD 图例在 `VisrController.OnGUI` 中绘制；颜色与 shader 的线性调色板近似对应。
- `_SrcBlend/_DstBlend/_DebugMode` 与 `_MaskSchema` 一起做 DLL/bundle 兼容检查。
- `99. Debug/MaskAll=true`：忽略视锥和 LOD 剔除，把**所有已注册**目标画进 mask。
  用于区分“已注册但被剔除”与“根本没注册”。
- 深度与 mask 在**同一次 MRT 绘制**中写入（`SV_Target0` = 线性深度，
  `SV_Target1` = 类别），不存在“深度预通道有几何、mask 通道没有”的可能；
  因此不再提供 `MaskNoDepth` 诊断开关。
- `MaskDebug` 每 300 帧扫描一次“视锥内、enabled 但未注册”的 renderer：
  - 非灯光示例、灯光示例、ignored-scene 示例分开输出；
  - 额外输出 Billboard/Sprite 等非 Mesh/Skinned 类型直方图；
  - 对未注册的 Mesh/Skinned 用 `SolidClassifier` 再判一次材质，输出
    `solid-unregistered`（有 solid 材质却没进 registry，真正的注册漏洞）、
    `transparent`（透明/decal，预期）、`no-materials`、`shadow-only` 计数与示例；
  - 示例带 `lod` 标记，便于发现某 LOD 等级的 renderer 未注册。


## 6. 目标分类

### 6.1 静态地图

`LevelInfo.LoadedMapSettings` 变化时扫描一次 `map.GetComponentsInChildren<MeshRenderer>(true)`：

- 地形：`MeshCollider.sharedMaterial == GameAssets.i.terrainMaterial`（同旧原型，已验证 369 tiles）→ `Terrain`。
- 静态设施/建筑：`layer` 允许、父级有 `Collider`、包围盒半径 ≥ `VisrTuning.MinPropSize`、
  不在 `Unit` 之下；属于机场的 → `Building F/E/N`，其余 → `Static`。
- 跳过 Water 层与水面 shader；跳过没有 mesh/material 的 renderer。

### 6.2 单位

每 0.25s（4Hz）遍历 `UnitRegistry.allUnits`：

- 跳过 `disabled`、非激活、`Container/Observer/PilotDismounted`；`Scenery` 归 `Terrain`。
- 类型 → 通道：`Building` → `Building F/E/N`；
  `Aircraft` / `Missile` / `Ship` / `GroundVehicle` → `Unit F/E/N`。
- 阵营：`GameManager.GetLocalHQ` 的 `faction` vs `unit.NetworkHQ.faction`；
  HQ/faction 为空 → 对应的 Neutral 通道（仍是实体，不会并入地形）。
- renderer 缓存：`unit.transform` + `unit.partLookup` 的 `GetComponentsInChildren<Renderer>`，
  只保留 `MeshRenderer`/`SkinnedMeshRenderer`，每个 submesh 用 `SolidClassifier` 过滤一次。
- `partLookup.Count` 变化时重建该单位的部件缓存（部件分离/销毁）。
- 每帧只读取 `Renderer.enabled`、视锥平面与打包矩阵（仅诊断日志读取 `isVisible`）。

### 6.3 可见性

- `forceRenderingOff == false`、`gameObject.activeInHierarchy`、
  `(camera.cullingMask & (1 << layer)) != 0`，与深度预通道一致；
  座舱专用层/HUD 层不会在外部视角被错误描边。
- **不读取 `Renderer.isVisible`**。它是“任意相机上一帧可见”的全局状态，
  会随探针/阴影/目标相机以及 LOD 选择变化，且可能晚一帧；用它会让 mask
  随镜头距离和角度时隐时现。
- **普通目标**：只要求 `renderer.enabled`，再用主相机 `GeometryUtility`
  视锥平面判断（MeshRenderer 用扫描时缓存的网格包围球，Skinned/静态合批
  用 `Renderer.bounds`）。
- **LODGroup 目标**：
  - **有 `OwnerUnit` 的单位/建筑单位**：绘制该组**所有已注册且激活的等级**。
    各等级共享同一轮廓，并集仍是同一物体；这样不依赖 Unity 选中哪个等级，
    也不依赖某个等级的部分 submesh 是否被 `SolidClassifier` 接受。
  - **静态地图目标**：每个 group 只画**一个**等级：
    优先用“已注册且当前 `enabled` 的最高细节等级”，与 Unity 当前渲染的等级一致；
    若 Unity 选择的等级未被注册，回退到已注册的最低索引等级（通常 LOD0）；
    若整个 group 被 LOD 距离剔除（所选 renderer 未 enabled 且组内没有任何
    `isVisible` 等级），跳过，避免把远景已剔除的几何画回来。
  - 单位等级不再逐 entry 判断视锥：以 `unit.transform.position` 为中心、覆盖该单位
    所有 entry 的半径做**整单位视锥测试**，整船在视锥内时所有部件/等级一起提交，
    避免镜头转动时部件逐个消失；静态等级仍逐 entry 判断。
- 代价：远景也会画 LOD0 几何，mask 顶点开销高于 Unity 当前 LOD；
  但保证覆盖，且不会让非激活 LOD 污染深度。
- 注册仍由 `TargetRegistry` 决定；未注册的对象不会被画。
  `MaskDebug` 会定期扫描“视锥内、enabled、但未注册”的 renderer。
- `MaskDebug` 日志额外输出 LOD 完整性统计：group 数、没有 enabled 等级的
  group 数（fallback）、注册等级数少于总等级数的 group 数（partial）及示例、
  以及“在 LODGroup 下但不在任何 LOD 槽位”的 renderer 数（unbound）。

## 7. 性能

| 项 | 策略 |
| --- | --- |
| 地形预构建 | 无 |
| 静态扫描 | 每次地图加载一次，约 2k renderer |
| 单位分类 | 4Hz，renderer/材质结果缓存 |
| 材质判定 | 每个 `Material` 只算一次，字典缓存 |
| mask 绘制 | 按 (mesh, submesh, category) 实例化，每批 ≤1023 |
| CPU | 每帧只收集 Unity 可见目标与打包矩阵；无 `GetComponentsInChildren`、无 `GetTag`、无 `Shader.Find` |
| 静态遍历 | 静态目标与地形块按 XZ 进入 [SpatialGrid](src/NOVISR/Rendering/SpatialGrid.cs)，每帧先用主相机视锥（并按配置距离）查询单元，视锥外整格跳过，不进入逐项遍历；调试 `MaskAll` 才整表遍历 |
| 静止单位组 | `Building` / `Scenery` 组进入单位组网格，同样先按视锥/建筑距离粗筛；动态单位仍逐组做视锥测试，组内部件只有整组可见时才处理 |
| 静态矩阵 | 扫描期缓存矩阵与包围球中心；只有与地图原点共享根的目标按浮动原点偏移修正，静止单位同样缓存 |
| 增量刷新 | release 不重建诊断用的扁平单位列表；单位组列表仅在成员变化时重建；LOD 缓存不再按 4Hz 清空；建筑机场归属短时缓存 |
| 场景扫描 | 建筑/容器/机场扫描使用不同周期并错峰；座舱全局 `Cockpit`/`UnitPart`/`Renderer` 扫描缓存，每 10s 错峰刷新 |
| GPU | 深度 + 类别由同一次 MRT 绘制写入（R32F + R8），无独立 mask 实体 pass；mask 单通道 R8 一次清屏 |
| 距离 | `TerrainMaxDistance` 可裁地形网格；`PropMaxDistance`/`BuildingMaxDistance`/`UnitMaxDistance` 裁各自类别；距离之外不再提交 CPU 遍历 |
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
2. **opaque 队列里伪装的透明材质**会通过 `SolidClassifier` 判定并写 VISR 深度。
   若发现玻璃/灯牌遮挡轮廓，需要补充材质判定规则。
3. **同通道相邻物体合并轮廓**：mask 只编码“类别”，不编码“对象 ID”。
   两辆同阵营坦克、两栋同为 Static 的建筑贴在一起时只画外轮廓，不画接缝；
   这是 mask 边界法的固有限制。轮廓本身**不再依赖深度跳变**，
   因此不会再出现“深度接近时整条轮廓消失”的闪烁。
4. **LOD**：静态扫描包含所有 LOD 级别。静态目标每个 LODGroup 只画**一个**已注册的
   等级（优先 Unity 当前 enabled 的等级，缺失时回退到最低索引等级）；单位/建筑单位
   画该组**所有已注册且激活的等级**，以消除“Unity 选中的等级只有部分 submesh 被注册”
   造成的机体缺块。远景使用高细节等级会增加顶点/批次开销，但避免非激活 LOD
   写入深度遮挡真实物体。
5. **合并网格**：地图上合并的整片城市网格无法拆成单栋，只能得到合并轮廓。
6. **相机深度不使用**：因此水下、后处理深度相关特性不参与 VISR；这也是 MSAA 问题的规避手段。
7. **中心角度限制是透视近似**：按相机垂直 FOV + 宽高比重建方向，不处理镜头位移、
   非对称投影或全景相机；正交相机会退化为屏幕中心圆形范围。
8. **噪点是加法**：只能提亮，不能压暗；在明亮天空上不如暗处明显。
9. **噪点按屏幕像素生成**：分辨率变化时颗粒大小会变化；30 Hz 刷新在极高刷新率下仍算颗粒动画。
10. **要拆开同类对象需要逐对象 ID**：当前 R8 mask 只存 0–9 的类别；
    如果后续需要“两辆同阵营坦克各自独立描边”，需要扩展 mask（第二通道或逐对象 ID）
    并放弃部分实例化合批。
11. **不使用 `Renderer.isVisible`**：该标志是“任意相机上一帧可见”的全局状态，
    会随探针/阴影相机和 LOD 切换变化。可见性改由主相机视锥 + LOD 注册状态决定，
    因此远处但仍在视锥内的物体会画进 mask（这正是本项目的预期）。
12. **未注册的可见 renderer 不会被画**：层过滤（例如 Cockpit/CockpitAndExternal）、
    透明材质、非 MeshRenderer 类型仍可能不在 registry；用 `MaskDebug` 的
    `UNREGISTERED` 日志定位。
