# NO-VISR

Nuclear Option 的 **VISR 热融合轮廓** 客户端 Mod（BepInEx 5 + URP）。

在 VISR 模式下，用 GPU 着色器为地形、建筑、地面/海上/空中单位叠加**类似热融合的轮廓与增强填充**；
轮廓的遮挡关系由一份非 MSAA 深度预通道统一决定：**云雾/烟雾/透明特效不能遮挡轮廓，而模型、建筑、地形必须正常遮挡**。

> **状态：0.1.1 重写版，代码与构建已验证，视觉尚未验收。**
> 旧原型 `NOBNV` 已归档在 [`archive/proto-0044-approx/`](archive/proto-0044-approx/)，标签 `proto/0044-approx`。
> 新实现没有沿用旧管线的三 mask / 深度梯度轮廓 / 全屏水代理。
> 首次测试请严格按 [`docs/05-test-and-release.md`](docs/05-test-and-release.md) 的 5 个场景截图；
> 通过验收后再打 `visual/NNNN` 标签。

---

## 功能

- **地形轮廓**：视角相关的山脊/地形与天空交界线；不是等高线、不是网格线；连续完整。
- **建筑与单位轮廓**：上/下/左/右完整轮廓 + 内部增强填充；友方/敌方/中立建筑与单位都处理。
- **地面增强**：低强度地形填充，夜视下更易读。
- **天空填充**：蓝色增强。
- **海岸线**：只画陆地与水面交界的一条线；海面与水下地形不发光。
- **遮挡**：轮廓被模型/建筑/地形正常遮挡；不被云雾/烟雾/透明特效遮挡。
- **透明材质**：灯光贴图、玻璃、透明特效不参与 VISR 的填充、描边与深度。
- **模式**：VISR 独立开关，可与夜视同时开启；合成在夜视之后，不被绿色滤镜/曝光改色。
- **交互**：独立按键（默认 `V`）、主径向菜单 `VISR` 项、左上角状态提示（可关）。
- **配置**：8 组独立配色 + Simple mode + 中立/地形/静态设施/天空/海岸/线宽/强度/距离；F1 可调。

## 环境

| 组件 | 版本 |
| --- | --- |
| Nuclear Option | 当前 Steam 版（build `3f729f837227`，Unity `2022.3.62f2c1`，URP） |
| BepInEx | 5.4.23+（**5.x，不是 6.x**） |
| 系统 | Windows x64 / Direct3D 11 |
| 可选 | BepInEx.ConfigurationManager（F1 配置界面） |

## 安装

1. 游戏目录安装 BepInEx 5，先运行一次生成 `BepInEx/plugins`。
2. **删除旧插件**（如果存在），避免两套 VISR 同时注入：
   `BepInEx/plugins/NOBNV/`
3. 把 `dist/` 里的文件复制到新的插件目录：

   ```text
   Nuclear Option/BepInEx/plugins/NOVISR/
   ├── NOVISR.dll
   └── novisr.shaders
   ```

4. 启动游戏。日志里应出现：

   ```text
   [Info   :NO-VISR] VISR shaders loaded from ...\novisr.shaders.
   [Info   :NO-VISR] VISR renderer ready.
   ```

5. 进入任务，按 `V` 或使用主径向菜单的 `VISR` 项。

> 本项目**不自动部署、不自动启动游戏**；构建脚本只写 `dist/`。

## 使用

| 操作 | 说明 |
| --- | --- |
| `V` | 切换 VISR（可在 F1 中改键） |
| 主径向菜单 | 新增 `VISR` 项，选择后切换 |
| 左上角 | `VISR` 状态提示（`General/ShowHud=false` 可关） |
| F1 | BepInEx ConfigurationManager 配置 |
| 配置文件 | `BepInEx/config/com.astervolans.novisr.cfg` |

## 配置速查

完整表格见 [`docs/04-configuration.md`](docs/04-configuration.md)。

- `1. General`：总开关、启动时开启、按键、HUD、VerboseLogging。
- `2. Simple mode`：开启后 8 个独立配色统一为“友方一对 / 敌方一对”。
- `3. Buildings` / `4. Air units` / `5. Sea units` / `6. Ground units`：
  各含 `FriendlyOutline` / `FriendlyFill` / `EnemyOutline` / `EnemyFill`，共 8 组独立配色。
- `7. Neutral units`：中立单位；`3. Buildings` 里另有中立建筑。
- `8. Terrain` / `9. Static facilities`：地面与静态设施的 Outline / Fill / FillStrength。
- `10. Sky`：天空填充颜色 / 强度。
- `11. Coastline`：海岸线颜色 / 强度。
- `12. Rendering`：线宽、整体强度、最大距离、最小角尺寸。
- `13. Targets`：是否包含导弹、静态设施、最小道具尺寸。

## 构建

前置：.NET SDK、BepInEx 5、Unity **2022.3.62f2c1**（中国版）且许可证有效。

```powershell
# 1. 构建 shader AssetBundle（输出 unity/Build/novisr.shaders）
.\tools\build-shaders.ps1

# 2. 构建插件并复制 bundle 到 dist/
.\tools\build.ps1
```

产物：

```text
dist/
├── NOVISR.dll
├── NOVISR.pdb
├── NOVISR.deps.json
└── novisr.shaders
```

详细说明（含 Unity 许可证、路径覆盖、排错）见 [`docs/06-build.md`](docs/06-build.md)。

## 架构

核心不变量：

1. 每帧只有一个目标集合（`TargetRegistry` → `FrameBatcher`）。
2. 只有一个深度来源（`NOVISR Depth`，非 MSAA RFloat + 24-bit depth，`Geometry..Transparent-1` 队列）。
3. 只有一个透明判定（`SolidClassifier`，按材质缓存）。
4. 轮廓来自 **mask 二值边界**，不来自深度梯度。
5. 合成是 **加法**，在 `AfterRenderingPostProcessing`，不采样相机颜色。

```text
AfterRenderingTransparents
  clear depth → DrawRenderers(opaque, depth material) → clear mask
  → FrameBatcher.Draw(mask) → water(mask) → restore camera targets
AfterRenderingPostProcessing
  full-screen additive composite(mask, depth) → screen
```

通道表、合成数学、性能策略、已知限制见 [`docs/03-architecture.md`](docs/03-architecture.md)。

## 目录

```text
.
├── src/NOVISR/                 插件源码（单程序集，按命名空间分层）
├── unity/                      Unity 2022.3.62f2c1 shader 工程
├── tools/                      构建脚本（不自动部署）
├── dist/                       发布产物（DLL + shader bundle）
├── docs/                       需求/复盘/架构/配置/测试/构建
├── archive/proto-0044-approx/  旧原型只读快照（tag proto/0044-approx）
├── testshots/                  新基线截图（验收后提交）
├── LICENSE                     MIT
└── README.md
```

## 版本与基线

- `proto/0044-approx`：旧原型快照，**不是**视觉基线。
- `v0.1.1`：当前代码+构建基线（异常恢复修复），**视觉未验收**。`v0.1.0` 为首次重写基线。
- `visual/NNNN`：按 `docs/05-test-and-release.md` 通过 5 场景截图验收后打标签。

回退：

```powershell
git checkout <tag>
.\tools\build-shaders.ps1
.\tools\build.ps1
```

## 已知限制

1. 天空判定基于“没有不透明几何”；如果星空/太阳被画成全屏 opaque，天空填充会受影响（测试场景 1/2 验证）。
2. opaque 队列里伪装的透明材质会写 VISR 深度（`DrawRenderers` 无法逐材质过滤）。
3. 同通道相邻建筑会合并外轮廓，不画接缝；合并的城市网格无法拆成单栋。
4. 静态扫描包含 LOD 级别，可能重复绘制；城市掉帧时优先做 LOD 去重。
5. 不使用相机深度纹理，因此与 MSAA 深度相关的特性不参与 VISR（这是规避 MSAA 问题的手段）。

## 许可与归属

- 项目代码与 shader：MIT，见 [`LICENSE`](LICENSE)。
- Nuclear Option © Shockfront Studios；本仓库不包含游戏资产或反编译代码。
- BepInEx © BepInEx team（LGPL-2.1）；只做编译期引用，不重新分发。
- 旧原型思路参考 [Boscali Summer](https://github.com/GrabowMar/Boscali-Summer)（MIT）；未包含其代码或资产。
