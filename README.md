# NO-VISR（最简版）

Nuclear Option 的 **VISR 轮廓叠加** 客户端 Mod（BepInEx 5 + URP）。

`0.2.22` 起本项目为**最简功能版**：只保留一套统一轮廓、两种填充和透明材质剔除，
并额外提供两个可选效果（夜视仪噪点、视野中心角度限制）。

> **状态：0.2.22 最简版，代码与构建已验证，视觉尚未验收。**
> 完整配色/分工种配置的版本保留在原分支历史（`v0.1.1`）中。
> 首次测试请按 [`docs/05-test-and-release.md`](docs/05-test-and-release.md) 的场景截图验收。

---

## 功能

- **统一轮廓**：地形边缘（山脊/地形与天空交界）、海岸线、建筑与单位轮廓使用同一套
  颜色、线宽与强度；上/下/左/右完整。
- **两种填充**：只有 `物体填充`（地形、建筑、单位内部）与 `天空填充`；水面不填充。
- **遮挡**：轮廓被模型、建筑、地形正常遮挡；云雾/烟雾/透明特效不遮挡 VISR。
- **透明材质剔除**：灯光贴图、玻璃、透明特效不参与 VISR 的填充、描边与深度（始终启用）。
- **夜视噪点（可选）**：类似原版夜视仪的动态颗粒噪点，可调强度。
- **中心角度限制（可选）**：把整个叠加层限制在视野中心的一个圆锥内，可调角度。
- **Mask 调试视图（可选）**：把 VISR 叠加层替换成按 mask 类别着色的半透明覆盖层，HUD 带图例。
- **交互**：独立按键（默认 `V`）、主径向菜单 `VISR` 项、左上角状态提示（可关）。
- **配置**：5 组基础配置 + `99. Debug`（总开关/轮廓/填充/噪点/中心角度/调试），F1 可调。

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
   `BepInEx/plugins/NOBNV/`。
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
| 左上角 | `VISR` 状态提示（`1. General/ShowHud=false` 可关） |
| F1 | BepInEx ConfigurationManager 配置 |
| 配置文件 | `BepInEx/config/com.astervolans.novisr.cfg` |

## 配置速查

完整表格见 [`docs/04-configuration.md`](docs/04-configuration.md)。

| 节 | 键 | 默认 | 说明 |
| --- | --- | --- | --- |
| `1. General` | `Enabled` | `true` | 总开关 |
| | `StartEnabled` | `false` | 任务开始时自动开启 |
| | `ToggleKey` | `V` | 独立开关按键 |
| | `ShowHud` | `true` | 左上角提示 |
| `2. Outline` | `Color` | 青色 | 统一轮廓颜色（地形/海岸/单位） |
| | `Width` | `1.5` | 轮廓半径（像素） |
| | `Intensity` | `1.1` | 轮廓亮度乘数 |
| `3. Fill` | `ObjectColor` / `ObjectStrength` | 深蓝 / `0.18` | 物体填充 |
| | `SkyColor` / `SkyStrength` | 深蓝 / `0.16` | 天空填充 |
| `4. Noise` | `Enabled` | `false` | 夜视仪风格噪点 |
| | `Strength` | `0.35` | 噪点强度 |
| `5. Center limit` | `Enabled` | `false` | 只保留视野中心叠加层 |
| | `Angle` | `90` | 完整锥角（90 = 中心 ±45°；180 = 全屏） |
| `99. Debug` | `MaskDebug` | `false` | 彩色 mask 覆盖视图（需 VISR 激活） |

> 旧版配置文件中的配色/距离/分工种键不再读取；升级后删掉旧 cfg 即可得到干净的最简配置。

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
  clear depth → FrameBatcher.DrawDepth(depth) → clear mask
  → FrameBatcher.Draw(mask) → water(mask/depth) → restore camera targets
AfterRenderingPostProcessing
  full-screen additive composite(mask, depth) → screen
      + unified outline / object fill / sky fill / coastline
      + optional noise
      + optional view-centre cone
      + optional mask debug overlay (99. Debug/MaskDebug)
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
- `v0.1.1`：完整配置版本（8 组配色 / 距离 / 分工种配置）。
- `v0.2.22`：当前**最简版**代码+构建基线（纯 mask 边界轮廓、mask 调试视图、单位/建筑画全部已注册 LOD 等级、静态目标单一 LOD、视锥可见性、Container 单位纳入注册），**视觉未验收**。
- `visual/NNNN`：按 `docs/05-test-and-release.md` 通过截图验收后打标签。

回退：

```powershell
git checkout <tag>
.\tools\build-shaders.ps1
.\tools\build.ps1
```

## 已知限制

1. 天空判定基于“没有不透明几何”；如果星空/太阳被画成全屏 opaque，天空填充会受影响。
2. opaque 队列里伪装的透明材质会写 VISR 深度（`DrawRenderers` 无法逐材质过滤）。
3. 同类别相邻物体（如两辆同阵营坦克、两栋 Static 建筑）会合并外轮廓，不画接缝；
   轮廓只来自 mask 类别边界，不再用深度跳变兜底。合并的城市网格无法拆成单栋。
4. 静态扫描包含 LOD 级别，可能重复绘制；城市掉帧时优先做 LOD 去重。
5. 不使用相机深度纹理，因此与 MSAA 深度相关的特性不参与 VISR。
6. 中心角度限制按相机垂直 FOV + 宽高比重建视角方向；镜头位移/非常规投影下是近似值。
7. 噪点是加法叠加（只能提亮），在 HDR 目标上表现为颗粒状亮斑。

## 许可与归属

- 项目代码与 shader：MIT，见 [`LICENSE`](LICENSE)。
- Nuclear Option © Shockfront Studios；本仓库不包含游戏资产或反编译代码。
- BepInEx © BepInEx team（LGPL-2.1）；只做编译期引用，不重新分发。
- 旧原型思路参考 [Boscali Summer](https://github.com/GrabowMar/Boscali-Summer)（MIT）；未包含其代码或资产。
