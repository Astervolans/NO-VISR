# 04 — 配置（最简版）

配置文件：`BepInEx/config/com.astervolans.novisr.cfg`。
安装 [BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager) 后可在游戏内按 **F1** 修改。

颜色使用 `RRGGBBAA` 十六进制（sRGB）。插件在写入 GPU 前转换为线性空间（Linear 色彩空间工程）。

> 最简版删除了旧版的 8 组独立配色、距离、角尺寸、静态设施、山脊灵敏度等配置。
> 这些值现在固定在 `VisrTuning` / shader 常量里。
> 升级时建议删除旧 cfg，让 BepInEx 重新生成干净配置。

## 1. General

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Enabled` | `true` | 总开关；关闭时零渲染开销 |
| `StartEnabled` | `false` | 进入单人/多人任务时自动开启 |
| `ToggleKey` | `V` | VISR 独立开关；径向菜单也可切换 |
| `ShowHud` | `true` | 左上角 `VISR` 指示 |
| `Mode` | `Limited` | `Limited` = 只渲染本方数据链当前仍持有实时航迹的敌方目标（默认）；`Boost` = 渲染场景内全部目标（仅单人）。多人一律强制 `Limited`，详见下节 |

## 1.1 多人公平性（Limited / Boost）

多人任务中，**所有玩家（含房主）**都会被强制切换为 `Limited`，配置菜单中的 `Mode` 置灰不可改；退出房间后自动恢复进房前的配置。

- 判定条件只有一条：`GameManager.gameState == GameState.Multiplayer`。不再区分房主 / 客机，任何人都不享有豁免。
- `Limited` 的敌方目标过滤直接调用游戏自身的 `FactionHQ.IsTargetBeingTracked(unit)`：
  - 目标不在本方 `FactionHQ.trackingDatabase`（从未被探测到）→ 不渲染；
  - 航迹最后更新超过游戏自身的 4 秒新鲜度窗口（STALE）→ 不渲染；
  - 我方与中立目标不受影响。
- 敌方**建筑 / 机场结构**同样受 `Limited` 约束：轮廓保留（它本来就是玩家肉眼可见的几何体），但敌我识别改用中立颜色，除非本方数据链对该建筑持有实时航迹。
- HUD：`Limited` 显示 `VISR`，`Boost` 显示 `VISR-Boost`。
- `99. Debug` 下的全部诊断工具在多人模式下强制关闭，且发行版根本不包含这些代码。

## 2. Outline（统一轮廓）

地形边缘、海岸线、单位轮廓、建筑轮廓全部使用这一组设置。

| 键 | 默认 | 范围 | 说明 |
| --- | --- | --- | --- |
| `Color` | `(0.30, 0.90, 1.00)` | — | 统一轮廓颜色（sRGB） |
| `Width` | `1.5` | 0.5–6 | 轮廓半径（屏幕像素）；可见线宽约为 2× |
| `Intensity` | `1.1` | 0–5 | 所有轮廓（含海岸线）的亮度乘数 |

## 3. Fill（只有两种填充）

### 物体填充

| 键 | 默认 | 范围 | 说明 |
| --- | --- | --- | --- |
| `ObjectColor` | `(0.06, 0.28, 0.45)` | — | 地形、建筑、单位的内部填充颜色 |
| `ObjectStrength` | `0.18` | 0–1 | 物体填充强度；建议保持低值 |

### 天空填充

| 键 | 默认 | 范围 | 说明 |
| --- | --- | --- | --- |
| `SkyColor` | `(0.05, 0.16, 0.52)` | — | 没有不透明几何的像素填充颜色 |
| `SkyStrength` | `0.16` | 0–1 | 天空填充强度 |

水面没有填充，只参与海岸线检测。

## 4. Noise（夜视仪风格噪点）

| 键 | 默认 | 范围 | 说明 |
| --- | --- | --- | --- |
| `Enabled` | `false` | — | 是否在叠加层上叠加动态颗粒噪点 |
| `Strength` | `0.35` | 0–1 | 噪点强度；0 等同关闭 |

实现细节：

- 每个屏幕像素一个颗粒，每秒重播种 30 次，产生类似夜视仪的闪烁颗粒。
- 噪点属于 VISR 叠加层：只有在 VISR 激活时出现，并受中心角度限制约束。

## 5. Center limit（视野中心角度限制）

| 键 | 默认 | 范围 | 说明 |
| --- | --- | --- | --- |
| `Enabled` | `false` | — | 是否只保留视野中心一定角度内的叠加层 |
| `Angle` | `90` | 10–180 | **完整锥角**（度）：`90` = 中心 ±45°；`180` = 全屏 |

实现细节：

- 使用相机垂直 FOV 和渲染目标宽高比，把屏幕像素还原为视角方向，再计算与视线前方的夹角。
- 边缘有 6° 的羽化过渡，避免硬边。
- 整个叠加层（物体/天空填充、轮廓、海岸线、噪点）都会随角度淡出。
- 角度为 `180` 时等价于关闭限制；镜头位移或非常规投影下是近似值。

## 99. Debug（仅开发版）

本分组**只存在于开发测试版**：`tools/build.ps1 -Dev`（等价于 `dotnet build -c Debug`，定义 `NOVISR_DEV`）。发行版 `dist/NOVISR.dll` 不包含这些配置、诊断覆盖层、ForceUnits 重绘与单位导出代码。

开发版中，诊断工具需要先在 `UnlockCode` 中填入开发者解锁码（见 `DebugGate`）。未解锁时，本分组在配置菜单中只显示 `UnlockCode` 一项，其余选项不显示、不生效；快捷键同样被忽略。多人模式下无论是否解锁，这些工具都不会生效。

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `UnlockCode` | *(空)* | 开发者解锁码；输入正确后本分组的其余选项才会出现 |
| `MaskDebug` | `false` | 用半透明彩色覆盖显示 VISR mask 的类别；需要 VISR 激活 |
| `MaskAll` | `false` | 诊断：忽略视锥和 LOD 剔除，把所有已注册目标画进 mask；需 MaskDebug |
| `ForceUnits` | `false` | 诊断：水面后用 `ZTest Always` 重画单位批次，并在单位/entry 位置画方片标记；需 MaskDebug |
| `ExportUnitsKey` | `F8` | 手动导出完整单位列表（按距离从近到远）；MASK DEBUG 面板也有按钮 |

诊断流程：

1. 正常 MaskDebug：缺失对象无色 → 看日志的 `UNREGISTERED in view` 与 `F8` 导出的
   `batched/layer/cockpit`；若示例就是该对象，问题在注册。
2. 开 `MaskAll`：对象出现 → 已注册，问题在视锥/LOD 剔除；
   仍不出现 → 未注册/不支持/绘制失败。

开启后：

- 正常 VISR 叠加层被替换为 **mask 类别覆盖色**（不是叠加在轮廓上，而是整屏半透明覆盖）。
- 左上角显示 `MASK DEBUG` 和图例（图例独立于 `ShowHud`；只要 VISR 激活就显示）。
- 可见性由“主相机视锥 + LOD 注册状态”决定；`MASK DEBUG` 的日志会定期扫描
  “视锥内、enabled 但未注册”的 renderer（含 layer 直方图与示例名），用于发现注册侧遗漏。
- 噪点与中心角度限制在调试视图中不生效，便于看完整 mask。
- 每 120 帧输出两行统计：
  - `VISR mask debug`：可见数、部件数、批次数、条目数、按类别分布；
  - `VISR mask cull`：LOD group 数、无 enabled 等级的 fallback 数、注册等级不全的
    partial 数及示例、LODGroup 下但无绑定的 unbound 数，以及 disabled/inactive/
    layer/cockpit/otherLod/frustum 各剔除计数。
- 每 300 帧扫描一次“视锥内、enabled 但未注册”的 renderer，输出 world/unit-owned/ignored、
  layer 直方图与示例对象名；并给出材质分类计数：
  - `solid-unregistered`：有 solid 材质但没进 registry，真正的注册漏洞（附示例）；
  - `transparent` / `no-materials` / `shadow-only`：预期不注册的情况。
  若这些示例就是缺 mask 的对象，问题在注册侧而不是剔除。
- `VISR mask units skipped` 不再每帧输出。改用 **手动单位导出**：
  - `MASK DEBUG` 面板新增 `MaskAll` 复选框与
    `Export unit list (near->far)` 按钮，可直接在游戏内切换/导出；
  - 按 `ExportUnitsKey`（默认 `F8`），或点 MASK DEBUG 面板上的
    `Export unit list (near->far)`；
  - 文件写到插件目录：`unit-dump-yyyyMMdd-HHmmss.txt`；
  - 覆盖 `UnitRegistry.allUnits`、额外建筑/景物/容器以及 registry 内部组，
    **按相机距离从近到远**排序；
  - 每行含：类型、名称、类别、`disabled`、`activeInHierarchy`、注册校验、
    entries/parts/激活/enabled/视锥内/`forceOff` 计数、**实际进入 mask 批次的
    部件数 `batched`**、`layer`（是否在相机 cullingMask）、`cockpit`（是否座舱自身）、
    `screen`/`uv`（单位中心是否在屏幕内及视口坐标）、
    LOD 组/等级/注册等级/enabled 等级、solid 未注册 renderer 数；
  - `batched=0` 但 `entries>0`：dump 看到条目，mask 批次却没提交（层/座舱/视锥）；
  - `batched>0` 仍看不到颜色：问题在绘制/合成；0.2.12 起深度与类别已合并为
    同一次 MRT 绘制，可再用导出的 `screen/uv` 看是否在屏幕内。
  - 对有缺口的单位追加 `partLookup`/weapon 数量、`maxRadius`，以及最多 24 个
    未注册 renderer 名称（`SOLID(unregistered)` / `transparent` / `inactive` /
    `disabled` / `lod`）；
  - dump 头部输出 `maskHistogram:`（每个类别值的像素数）与
    `maskBounds:`（`cat6` UnitFriendly / `cat9` Water / `cat1` Terrain 的像素包围盒），
    用于直接判断 mask 里是否存在该类别、位置是否与舰船屏幕位置一致；
  - 每行末尾的 `mask=(a,b)` 是把 `Mask` 回读后按单位屏幕位置采样的类别值：
    对 pivot 上方与每个 entry 包围球中心投影，各做 3×3 邻域并取所有点最大值；
    `a` 为正常 UV、`b` 为垂直翻转 UV。`0` 表示空，`6` = UnitFriendly，
    `9` = Water；若 `a`/`b` 有任一为 6 但画面仍无色，问题在合成而不是 mask。
  - 距离 ≤1 km 的单位额外输出**逐 entry 行**：
    `eN '名字' lvl=.. cat=.. en=.. act=.. frust=.. draw=.. parts=.. mesh|direct`，
    `draw=1` 表示该 entry 在最近一帧确实进入了 mask 批次。
- 颜色对应：

  | 颜色 | 含义 |
  | --- | --- |
  | 深蓝 | 无几何/天空（mask = 0 且 depth > SkyDepth） |
  | 品红 | 有深度但没有 mask 条目（潜在漏洞，mask = 0 且 depth ≤ SkyDepth） |
  | 绿 | Terrain |
  | 黄褐 | Static |
  | 蓝 / 红 / 灰 | Building Friendly / Enemy / Neutral |
  | 亮绿 / 橙 / 米白 | Unit Friendly / Enemy / Neutral |
  | 深蓝偏亮 | Water |

## 调参建议

- **轮廓太亮/太暗**：调 `2. Outline/Intensity`，不要靠填充提亮轮廓。
- **轮廓太粗/太细**：调 `2. Outline/Width`；海岸线与地形共用同一线宽。
- **地面/建筑内部太亮**：降低 `3. Fill/ObjectStrength`（0.18 → 0.10）。
- **夜视颗粒太强**：降低 `4. Noise/Strength` 或直接关闭。
- **只想看中央区域**：开启 `5. Center limit`，把 `Angle` 调到 60–90。
- **城市掉帧**：最简版没有暴露距离/角尺寸；性能常量只剩
  `src/NOVISR/Core/VisrTuning.cs` 的 `MinPropSize`（静态扫描过滤）。
  可见性已交给 Unity，不再有 `MaxTargetDistance`/`MinAngularSize`。
