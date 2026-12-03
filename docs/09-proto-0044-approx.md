# 09 — proto/0044-approx 存档说明

`archive/proto-0044-approx/` 是旧项目 `E:\Workspace\NOBNV` 在 2026-12-03 的只读快照，
由标签 **`proto/0044-approx`** 指向。它是**参考**，不是可接受基线。

## 1. 它是什么

- 旧插件的完整 C# 源码（`src/NOBNV/`）；
- 旧 Unity 2022.3.62f2c1 着色器工程（`unity/`）；
- 旧构建脚本（`tools/`）；
- 旧构建产物（`artifacts/dist/`，2026-12-03 11:53，与当时游戏内安装版本 SHA256 一致）；
- 旧诊断截图（`testshots/`，**不是**视觉基线）。

## 2. 它不是什么

- 不是 release；不保证能加载、不保证不崩溃。
- 不是视觉基线；没有一张截图达到本项目的验收标准。
- 不是 API 稳定性的证明；旧代码大量依赖反射和私有字段。
- 不是游戏资源的分发渠道；未包含任何 Nuclear Option 资产。

## 3. 怎么用

只读参考以下内容：

| 文件 | 用途 |
| --- | --- |
| `src/NOBNV/Plugin.cs` | 旧配置项全集，新配置规范的主要参考 |
| `src/NOBNV/Runtime/VisrMode.cs` | URP pass 注入 + 径向菜单 Harmony 注入的可行性证明 |
| `src/NOBNV/Runtime/TerrainFusionOutline.cs` | 旧管线全貌，用于理解失败机理（不要复用） |
| `unity/Assets/NOBNV/*.shader` | 旧的深度/轮廓 shader，用于对照 |
| `tools/build*.ps1` | Unity batchmode 构建 AssetBundle 的入口 |

不要：

- 把 `artifacts/` 复制到游戏目录；
- 用 `testshots/` 做像素级回归基准；
- 在新代码里引用旧命名空间或旧类。

## 4. 旧管线为什么被替换

见 [`docs/02-findings.md`](02-findings.md)。一句话：

> 旧实现同时使用两套深度/筛选条件，用深度梯度画轮廓，并用三张 mask 和水面代理补洞；
> 这必然产生“洞”、只有上缘的轮廓、整片海发亮和重复渲染。

新实现用**一个目标集合、一个深度来源、一个透明判定、mask 二值边界、加法合成**替换了它们。

## 5. 哈希

旧存档 README 记录了逐文件 SHA256；需要校验时：

```powershell
Get-ChildItem archive/proto-0044-approx -Recurse -File | Get-FileHash -Algorithm SHA256
```

## 6. 归属

- Nuclear Option © Shockfront Studios。
- BepInEx © BepInEx team（LGPL-2.1）；存档只包含编译期引用。
- 旧项目代码与 shader 为 MIT（见 `NOBNV-LICENSE`）。
