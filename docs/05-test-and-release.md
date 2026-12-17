# 05 — 测试与发布

> **原则：没有截图证据的视觉状态，不算基线。**
> 每次改动后按同一组机位重新截图；通过验收后打 `visual/NNNN` 标签。

## 1. 部署（手动）

本项目**不自动部署、不自动启动游戏**。测试前手动执行：

```powershell
# 1. 关闭游戏
# 2. 删除旧插件（如果还装着 NOBNV，避免同时注入）
Remove-Item "E:\SteamLibrary\steamapps\common\Nuclear Option\BepInEx\plugins\NOBNV" -Recurse -Force -ErrorAction SilentlyContinue

# 3. 部署新插件
$dst = "E:\SteamLibrary\steamapps\common\Nuclear Option\BepInEx\plugins\NOVISR"
New-Item -ItemType Directory -Force $dst | Out-Null
Copy-Item dist\NOVISR.dll, dist\novisr.shaders $dst -Force
```

启动游戏后检查 `BepInEx/LogOutput.log`：

```text
[Info   :   BepInEx] Loading [NO-VISR 0.2.23]
[Info   :NO-VISR] VISR shaders loaded from ...\novisr.shaders.
[Info   :NO-VISR] VISR renderer ready.
[Info   :NO-VISR] Static scan '...': N terrain, M props; ...
```

如果出现 `Shader bundle missing` / `did not contain all three`，不要继续测试，先查构建。

## 2. 固定测试场景（每次改动都跑）

| # | 场景 | 机位 | 重点 |
| --- | --- | --- | --- |
| 1 | 夜间城市 | 低空/街区上方，尽量多建筑 | 建筑完整轮廓、填充、帧率 |
| 2 | 海岸线/大片水面 | 海岸线正上方/斜视 | 只有一条海岸线；海面不亮；水下地形不亮 |
| 3 | 机库/座舱 | 座舱视角 + 机库外 | 透明玻璃/座舱不被染色；帧率 |
| 4 | 透明特效/黑物体 | 烟雾、火焰、灯光贴图附近 | 轮廓不被遮挡；透明物不填充；无黑洞 |
| 5 | 飞机/地面单位特写 | 10–50 m 近距，俯视 + 仰视 | 上下左右完整轮廓；单位填充 |
| 6 | 距离扫描 | 同一单位/建筑从 50 m 连续拉到 2 km 再拉回，并左右转动镜头 | mask 覆盖连续，不随 LOD 切换或视角变化出现缺口 |

每个场景至少两张：**VISR 关闭 / 开启**，同一机位、同一时刻、同一天气。

命名：

```text
testshots/2026-12-03/
├── 01_city_off.png
├── 01_city_on.png
├── 02_coast_off.png
├── 02_coast_on.png
├── 03_cockpit_off.png
├── 03_cockpit_on.png
├── 04_smoke_off.png
├── 04_smoke_on.png
├── 05_unit_off.png
└── 05_unit_on.png
```

## 3. 验收清单

### 视觉

- [ ] 地形：山脊/地形与天空的交界连续、完整；**没有**等高线或网格线；没有断裂。
- [ ] 建筑：上、下、左、右都有轮廓；不是只有顶部。
- [ ] 建筑：友方、敌方、中立都处理；共用同一套轮廓颜色/线宽。
- [ ] 静态建筑/设施：轮廓来自 mask 类别边界；与地形/其它类别相邻时，深度接近也不会消失。
- [ ] 同类相邻对象（两辆同阵营坦克、两栋 Static 建筑）合并外轮廓是预期行为；
      不应出现随距离/深度变化的闪烁。
- [ ] 单位：空中/海上/地面都有轮廓 + 物体填充。
- [ ] 地形：有物体填充，不是只有线。
- [ ] 天空：有独立填充。
- [ ] 轮廓：地形边缘、海岸线、单位/建筑使用同一个 `2. Outline/Color`。
- [ ] 海岸线：只有陆地与水面交界的一条线；海面不发光；水下地形不被点亮。
- [ ] 云雾/烟雾/透明特效**不遮挡**轮廓。
- [ ] 模型/建筑/地形**正常遮挡**轮廓。
- [ ] 透明灯光贴图、玻璃、透明特效不被填充/描边，也不遮挡 VISR（透明剔除始终启用）。
- [ ] VISR 单独开、和夜视同时开都正确；同时开时 VISR 不被绿色滤镜改色。
- [ ] 噪点关闭时画面与最简版一致；开启后只有 VISR 叠加层出现颗粒。
- [ ] 中心角度限制关闭时全屏；开启 60°/90°/180° 时可见范围随角度变化，边缘平滑。
- [ ] 中心角度限制开启后，噪点同样被限制在锥角内。
- [ ] `99. Debug/MaskDebug=true` 时出现彩色 mask 覆盖与图例；
      地形、Static、建筑、单位、水面颜色可区分；品红区域表示有深度但无 mask 条目。
- [ ] MaskDebug 开关实时生效；关闭后恢复正常轮廓/填充。
- [ ] MASK DEBUG 日志中的 `UNREGISTERED visible` 应只包含灯光/透明特效；
      若出现建筑/单位主体，记录其 layer、parent、type 供注册侧修复。
- [ ] `MaskAll=true` 时缺失对象若出现，说明已注册但被视锥/LOD 剔除；
- [ ] `F8` 导出的 `unit-dump-*.txt` 中，最近单位应满足
      `batched>0`（进入 mask 批次）、`layer=1`、`cockpit=0`、`forceOff=0`。
      0.2.23 起深度与类别由同一次 MRT 绘制写入，`batched>0` 即应出现 mask 颜色。

### 交互

- [ ] `V` 可切换；改键后生效。
- [ ] 主径向菜单有 `VISR` 项，可切换。
- [ ] 左上角有 `VISR` 指示；`ShowHud=false` 时消失。
- [ ] F1 配置界面能看到 5 组最简配置并实时生效。
- [ ] 旧版 cfg 升级后，新配置能正常生成（旧键不再读取）。

### 性能

- [ ] 进入地图没有地形预构建卡顿/掉帧。
- [ ] 场景 1（城市）：VISR 开/关的帧率差可接受；记录数字。
- [ ] 镜头平视前方时，CPU 不应随地图背后/侧后方的大量静态目标数量线性上升（静态地形/道具/静止单位组已按主相机视锥单元预剔除）；转动镜头后进入视野的目标应正常出现，无边缘缺口。
- [ ] 把 `6. Performance` 的三个距离（`PropMaxDistance` / `BuildingMaxDistance` / `UnitMaxDistance`）同时调到很近时，帧率与 CPU 占用应有明显改善（静态目标不再逐帧全量遍历）。
- [ ] 再把 `TerrainMaxDistance` 调低（如 1000 m）时，地形网格开销应明显下降；该选项默认 0（不限制），不会改变默认画面。
- [ ] 机库/座舱/透明特效附近没有明显掉帧。
- [ ] 座舱视角持续飞行时，CPU 不应每 0.5 s 出现固定尖峰（全局 Cockpit/UnitPart/Renderer 扫描已降频并错峰）。
- [ ] 没有“假物体/洞”导致的重复全量渲染。

### 日志

- [ ] 无 `NullReferenceException`、`ArgumentException`、`Shader property not found`。
- [ ] 没有每帧刷屏的错误。
- [ ] 首帧日志里的 visible/parts/batches 数量合理（城市 < 1000 批，视具体地图）。

## 4. 视觉基线标签

通过一次完整验收后：

```powershell
git add testshots/2026-12-03
git commit -m "visual: baseline NNNN (city/coast/cockpit/smoke/unit)"
git tag -a visual/NNNN -m "Visual baseline NNNN: all 5 scenes pass"
```

回退：

```powershell
git checkout visual/NNNN
# 重新构建
.\tools\build-shaders.ps1
.\tools\build.ps1
```

标签规则：

- `visual/NNNN` 只在**截图验收通过**后打。
- 代码重构但视觉未验收：打 `code/NNNN`，不要打 `visual/`。
- `v0.x.y` 是发布版本，必须指向一个 `visual/` 基线或明确标注未验收。

## 5. GitHub Release 与版本号

- **只有发布 GitHub Release 时才增加语义版本号**（`VisrInfo.Version` / csproj `<Version>`）；**内部构建、开发构建、测试构建只增加内部构建号**（`VisrInfo.BuildNumber`、`<FileVersion>` 最后一段、`InformationalVersion` 括号内数字）。
- 发布顺序：更新 `VisrInfo` / csproj / `CHANGELOG.md` / README；若 shader 有改动先执行 `tools/build-shaders.ps1`；执行 `tools/build.ps1 -NoDeploy` 生成非开发版 `dist/`；将 `dist\NOVISR.dll` 与 `dist\novisr.shaders` 打包为 `NOVISR.zip`；提交并推送 `main`，打 `vX.Y.Z` 标签并创建 GitHub Release。
- 详细规则见 `docs/06-build.md`「版本号规则」。

## 6. 诊断表

| 现象 | 优先检查 |
| --- | --- |
| 完全没有 VISR，但日志显示 `VISR renderer ready`（Unity 6 / URP 17） | 游戏已启用 Render Graph，旧版仅重写 `ScriptableRenderPass.Execute` 的 pass 不会执行。Nuclear Option 0.35+ 须使用 1.0.7(59)+（已实现 `RecordRenderGraph`），且日志在进入任务后应出现 `VISR first mask` |
| 完全没有 VISR | 日志是否加载 bundle；`Enabled`/`StartEnabled`；主相机是否为 Base；`HasAnyTargets` |
| 日志出现 `Shader is not supported by the current graphics API` | 游戏图形 API 与 bundle 不匹配。1.0.2 及更早的 `novisr.shaders` 只含 Direct3D 11 程序；以 `-force-d3d12`（DLSS）或 `-force-vulkan` 启动时必须升级到 1.0.3+（bundle 同时包含 D3D11/D3D12/Vulkan）。可用 `unity/Assets/NOVISR/Editor` 下的验证脚本在真实设备上确认 `supported=True` |
| MaskDebug 没有颜色 | VISR 是否激活；是否已更新配套 bundle（`_DebugMode`/`_MaskSchema`）；材质 blend 是否切换 |
| 只有天空变蓝，没有地形线 | terrain 扫描数量；`terrainMaterial` 是否拿到；depth 是否被天空物体写满 |
| 建筑只有上缘 | 是否误用了旧 shader；确认 bundle 是新的 `Composite` |
| 建筑底部缺线 | 邻居分类是否把地形误判为同通道；`Mask` 的 ZWrite 是否打开 |
| 建筑/单位时隐时现 | 已不再读取 `Renderer.isVisible`；单位/建筑单位画该组所有已注册等级；按 `F8` 导出 `unit-dump-*.txt`，先看最近单位的 `reg/entries/act/en/frustum/unreg` 与未注册 renderer 明细 |
| 远景单位/建筑缺 mask | 单位/建筑单位会画所有已注册等级；静态目标看 `partial` 与 `fallback`；若 dump 中 `unreg>0` 或 `entries=0`，是注册问题 |
| 城市掉帧 | 批次数量、LOD 重复；每个 LODGroup 只画一个等级，但远景画 LOD0，顶点开销高于 Unity 当前 LOD |
| 静态建筑/设施没有轮廓 | 是否仍被归到 `Terrain`；检查 `Static` 通道与 `SampleSolidRing` |
| 同类对象接缝没有线 | 预期限制：mask 只到类别级；需要逐对象 ID 才能拆开 |
| 海面整片发亮 | `Water` 通道是否被填了颜色；检查 `Palette`/shader 的 water 分支 |
| 水下地形发亮 | 水面没有写进 mask；`WaterSource` 是否解析成功 |
| 透明物遮挡轮廓 | 该材质是否在 opaque 队列；`SolidClassifier` 是否判为 solid |
| 轮廓颜色不对/分工种失效 | 是否误装了旧版 DLL 或旧 bundle；最简版所有轮廓共用一个 `OutlineColor` |
| 轮廓发绿/被夜视染色 | 合成是否在 `AfterRenderingPostProcessing`；是否误采样相机颜色 |
| 噪点不出现 | `4. Noise/Enabled`；`Strength` 是否为 0；是否在 VISR 激活且 HasAnyTargets |
| 中心限制无效/全黑 | `5. Center limit/Angle`；相机 FOV 是否异常；shader 是否收到 `_CenterLimit*` |
| 城市掉帧 | 批次数量、LOD 重复；可见性现在跟随 Unity，mask 会绘制更多远景/小目标 |
| 黑洞/重复渲染 | 是否出现两套深度来源；检查是否还有旧 NOBNV 同时加载 |
