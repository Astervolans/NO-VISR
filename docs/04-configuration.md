# 04 — 配置

配置文件：`BepInEx/config/com.astervolans.novisr.cfg`。
安装 [BepInEx.ConfigurationManager](https://github.com/BepInEx/BepInEx.ConfigurationManager) 后可在游戏内按 **F1** 修改。

颜色使用 `RRGGBBAA` 十六进制（sRGB）。插件在写入 GPU 前转换为线性空间（Linear 色彩空间工程）。

## 1. General

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Enabled` | `true` | 总开关；关闭时零渲染开销 |
| `StartEnabled` | `false` | 进入单人/多人任务时自动开启 |
| `ToggleKey` | `V` | VISR 独立开关；径向菜单也可切换 |
| `ShowHud` | `true` | 左上角 `VISR` 指示 |
| `99. Debug/VerboseLogging` | `false` | 输出目标数/批次数/地图扫描细节 |

## 2. Simple mode

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Enabled` | `false` | 开启后，下面 8 个独立配色全部改为“友方一对 / 敌方一对” |
| `FriendlyOutline` | `(0.30, 0.90, 1.00)` | 所有友方类别的描边 |
| `FriendlyFill` | `(0.06, 0.28, 0.45)` | 所有友方类别的填充 |
| `EnemyOutline` | `(1.00, 0.35, 0.18)` | 所有敌方类别的描边 |
| `EnemyFill` | `(0.42, 0.08, 0.03)` | 所有敌方类别的填充 |

Simple mode **不影响**中立、地形、静态设施、天空、海岸线。

## 3–6. 八个独立配色

每节两个阵营，每个阵营 `Outline` + `Fill`：

| 节 | 键 |
| --- | --- |
| `3. Buildings` | `FriendlyOutline` / `FriendlyFill` / `EnemyOutline` / `EnemyFill` |
| `4. Air units` | 同上 |
| `5. Sea units` | 同上 |
| `6. Ground units` | 同上 |

附加：

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `3. Buildings/NeutralOutline` | `(0.80, 0.85, 0.90)` | 中立建筑描边 |
| `3. Buildings/NeutralFill` | `(0.22, 0.25, 0.28)` | 中立建筑填充 |
| `3. Buildings/FillStrength` | `0.12` | 所有建筑填充强度 |
| `7. Neutral units/Outline` | `(0.80, 0.85, 0.90)` | 中立单位描边 |
| `7. Neutral units/Fill` | `(0.22, 0.25, 0.28)` | 中立单位填充 |
| `7. Neutral units/FillStrength` | `0.14` | 所有单位填充强度 |

## 7–11. 地形 / 设施 / 天空 / 海岸

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `8. Terrain/Outline` | `(0.35, 1.00, 0.65)` | 地形与天空交界的山脊线 |
| `8. Terrain/Fill` | `(0.10, 0.45, 0.25)` | 地面增亮 |
| `8. Terrain/FillStrength` | `0.10` | 建议保持低值 |
| `9. Static facilities/Outline` | `(0.35, 0.85, 1.00)` | 静态设施轮廓 |
| `9. Static facilities/Fill` | `(0.08, 0.25, 0.40)` | 静态设施填充 |
| `9. Static facilities/FillStrength` | `0.08` | 静态设施填充强度 |
| `10. Sky/Fill` | `(0.05, 0.16, 0.52)` | 天空蓝色增强 |
| `10. Sky/FillStrength` | `0.12` | 天空填充强度 |
| `11. Coastline/Color` | `(0.30, 0.95, 1.00)` | 海岸线颜色 |
| `11. Coastline/Strength` | `1.0` | 海岸线强度 |

## 12. Rendering

| 键 | 默认 | 范围 | 说明 |
| --- | --- | --- | --- |
| `Width` | `1.2` | 0.5–6 | 描边半径（屏幕像素）；可见线宽约为 2× |
| `Intensity` | `1.0` | 0.1–5 | 所有描边颜色乘数 |
| `MaxDistance` | `20000` | 500–60000 | 建筑/单位/设施的最大绘制距离；地形不受限 |
| `MinAngularSize` | `0.0012` | 0–0.02 | 小于该角尺寸的目标跳过（城市性能） |

## 13. Targets

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `IncludeMissiles` | `true` | 导弹按空中单位处理 |
| `IncludeStatics` | `true` | 绘制 Statics 层静态设施 |
| `MinPropSize` | `1.5` | 小于该半径（米）的静态道具跳过 |

## 调参建议

- **地形轮廓太亮/太暗**：调 `Intensity` 或 `Terrain/Outline`；不要靠 `FillStrength` 提亮轮廓。
- **地面不够清楚**：先小幅提高 `Terrain/FillStrength`（0.10 → 0.15），仍不够再改 `Fill` 颜色。
- **城市掉帧**：先降 `MinAngularSize` 的阈值（提高数字，例如 0.002），再降 `MaxDistance`，
  最后才考虑关闭 `IncludeStatics`。不要先降分辨率。
- **海岸线太粗**：降低 `Width`；海岸线使用同一半径。
- **天空没变色**：确认视野里确实是没有几何的天空；见 `docs/03-architecture.md` §8 已知限制 1。
