# proto/0044-approx — NOBNV 原型存档

> **状态：只读参考，不是可接受基线。**
>
> 本目录是旧项目 `E:\Workspace\NOBNV` 在 2026-12-03 的完整代码/着色器/二进制快照。
> 它对应需求方记忆中的“近似 00:44”状态，但**没有**通过视觉验收；现有截图也未能证明
> 地形/建筑/单位轮廓曾经正确工作。保留它的目的只有一个：在从头重建 NO-VISR 时，
> 可以查看着色器、构建脚本和已验证可行的 URP 注入方式，而不是把它的实现当作正确解。

- 存档标签：`proto/0044-approx`
- 源项目路径（快照时）：`E:\Workspace\NOBNV`
- 快照时间：2026-12-03 12:16 (+08:00)
- 旧插件版本：`NOBNV 0.5.0`（`Plugin.Version`），但 csproj/README 分别写着 0.1.0/0.2.0，版本号本身不可信
- 旧插件 GUID：`com.astervolans.nobnv`
- 游戏：Nuclear Option build `3f729f837227`，Unity `2022.3.62f2c1`，BepInEx `5.4.23.5`
- 本存档**不**自动部署、不自动启动游戏；不要把 `artifacts/` 复制到游戏目录。

---

## 1. 为什么归档

旧项目没有 Git 历史，`dist/`、源码、Unity 工程、日志和截图散落在文件系统里；一次大改之后
“00:44 的可用视觉状态”无法找回。这个目录把当时能恢复的全部内容冻结在一个只读快照中，
并由仓库标签 `proto/0044-approx` 指向。后续所有实现都从仓库根目录的 `src/`、`shaders/`
重新开始，本目录不再修改。

它明确**不是**：

- 不是 release，不保证能加载、不保证不崩溃；
- 不是视觉基线，`testshots/` 里没有一张图达到需求文档的验收标准；
- 不是 API 稳定性的证明，旧代码大量依赖反射和私有字段；
- 不是游戏资源的分发渠道，未包含任何 Nuclear Option 资产。

---

## 2. 内容清单

```text
proto-0044-approx/
├── src/NOBNV/                  # 旧 C# 插件源码（不含 obj/bin）
│   ├── NOBNV.csproj
│   ├── Plugin.cs
│   └── Runtime/
│       ├── NvgState.cs
│       ├── TerrainFusionOutline.cs
│       └── VisrMode.cs
├── unity/                      # 旧 Unity 2022.3.62f2c1 着色器工程
│   ├── Assets/NOBNV/*.shader   # TerrainOutline / TerrainMask / DepthWrite / DepthCopy
│   ├── Assets/NOBNV/Editor/BuildShaderBundle.cs
│   ├── Packages/
│   └── ProjectSettings/
├── tools/
│   ├── build.ps1               # dotnet build + 复制 bundle 到 dist
│   └── build-shaders.ps1       # Unity batchmode 构建 AssetBundle
├── artifacts/
│   ├── dist/                   # 旧项目 11:53 构建产物（与当时安装到游戏的版本一致）
│   │   ├── NOBNV.dll
│   │   ├── NOBNV.pdb
│   │   ├── NOBNV.deps.json
│   │   └── nobnv.shaders
│   └── recovered-0204/         # 2026-12-03 01:47–01:54 的恢复产物，与当前源码不保证对应
│       ├── NOBNV.dll
│       └── nobnv.shaders
├── testshots/                  # 旧原型诊断截图（含第三方服务器玩家名，见 §5）
├── NOBNV-README.md             # 旧 README（版本描述已过时）
├── NOBNV-LICENSE               # 旧项目 MIT 许可证
└── README.md                   # 本文件
```

**未纳入**（原因）：

| 路径 | 原因 |
| --- | --- |
| `NOBNV/ref/` | ILSpy 反编译的游戏源码，约 5.5 MB，版权归 Shockfront Studios；不进入公开仓库 |
| `NOBNV/.tools/` | ILSpy/AssetStudio/dotnet 工具缓存，约 236 MB，可重新下载 |
| `NOBNV/unity/Library/`、`Temp/`、`Logs/`、`Build/`、`UserSettings/` | Unity 生成物/日志，可由工程重建 |
| `NOBNV/src/NOBNV/obj/`、`bin/` | 构建中间产物 |
| 游戏安装目录 | 不属于项目，且体积/许可都不允许 |

---

## 3. 哈希与时间戳

`artifacts/dist/` 是旧项目最后一次构建（2026-12-03 11:53），其 DLL 与当时游戏目录
`BepInEx/plugins/NOBNV/NOBNV.dll` 的 SHA256 完全一致，说明它是“当时实际在跑”的版本。
`artifacts/recovered-0204/` 是更早的恢复产物，DLL 大小同为 44,032 字节但哈希不同，
不能假定它由本目录的源码构建。

### 3.1 二进制

| 文件 | 大小 | SHA256 |
| --- | ---: | --- |
| `artifacts/dist/NOBNV.dll` | 44,032 | `BCB47B0E77B3626C5CC7C53A08E5C926C907B5DADF1A82CAB1EFEAC8294A3EE0` |
| `artifacts/dist/NOBNV.pdb` | 16,920 | `C22E0D10828763AFE54B8A9DFDFF0D5D47B91077A35721D01366155415BC62C3` |
| `artifacts/dist/NOBNV.deps.json` | 449 | `8907A45E5009D39678CF022F0E35552795EE2B3B2F18F8EAEA78AA1CE0B73F5E` |
| `artifacts/dist/nobnv.shaders` | 96,496 | `76580507486405BA2698EF1C8772347AF0BD222054F55A3D2C692A47C100DE9E` |
| `artifacts/recovered-0204/NOBNV.dll` | 44,032 | `6EF57FE4EAA25F332CF0170B160428D4F357F5A4AD9C3F6BAC5B2732C17A6B98` |
| `artifacts/recovered-0204/nobnv.shaders` | 96,528 | `C45263E6FC2889FCAC29237690E2E0C2707D83A22D52A97591CF9012AFADB1A1` |

### 3.2 源码/工程

| 文件 | SHA256 |
| --- | --- |
| `src/NOBNV/Plugin.cs` | `E0CCC460EE6BFB0E5FF0577016A05C31EFBEB32959C56C92DA7311C4616F39D8` |
| `src/NOBNV/Runtime/TerrainFusionOutline.cs` | `35E826D9597A7B1D35D42BBED7C8C26736AB489A67853391D4B58436DAFD58C7` |
| `src/NOBNV/Runtime/VisrMode.cs` | `3AE1B4726C3E1A121FCFC8FF7C9F65C813175D7883F81AD0B2BE484D90B55115` |
| `src/NOBNV/Runtime/NvgState.cs` | `1769DEB9192A551A41637AE8D49D48B531BD590A7CC78AC39A6BCA60063AB937` |
| `src/NOBNV/NOBNV.csproj` | `329E94851DD6916FB8B39E11B1C137DBD1F035B34C7D521405CF7EC2812A89CD` |
| `unity/Assets/NOBNV/TerrainOutline.shader` | `1B2E4D7537402E862EF9C275763609DA91E9DFA054E65162086964745E78B9A5` |
| `unity/Assets/NOBNV/TerrainMask.shader` | `DC4D10A1F5F01A304291B31C21A04C7E9633BE5C5C1C3A97689344683790DAB4` |
| `unity/Assets/NOBNV/DepthWrite.shader` | `102B386D75FF5CBABE344189E1575472B1126819C5727942BEB02FEF7C775B3D` |
| `unity/Assets/NOBNV/DepthCopy.shader` | `E80E26DF94B3A03AADA4184193BBA231C8261DA19A6FFECA2EBB74660434B8A0` |
| `unity/Assets/NOBNV/Editor/BuildShaderBundle.cs` | `D3F015813C2411423B8D8C21DED203128BB7A50D7FB7E23C7EC651F144085DAB` |
| `tools/build.ps1` | `945327AFEB946993C4D5B975791330DE51471A730A2E5C8B64B38A3E553B428D` |
| `tools/build-shaders.ps1` | `9690C4F92385186D3C544BA994EA53F023322BF0A90F07179E9A5B314A5E9623` |
| `unity/ProjectSettings/ProjectVersion.txt` | `A0B539D00856D5EFB273114CD789A37783233784464DBEA6D23F2C4B0FD59D36` |

> 完整逐文件哈希可用 PowerShell 重新生成：
> `Get-ChildItem archive/proto-0044-approx -Recurse -File | Get-FileHash -Algorithm SHA256`。

### 3.3 时间线

| 时间（2026-12-03） | 事件 |
| --- | --- |
| 00:15 | `dist/NOBNV.deps.json` 时间戳；可能是用户记忆中的 00:44 附近构建 |
| 01:47–01:54 | `.recovered/0204` 恢复产物 |
| 10:36–11:53 | 最后一轮源码修改（`VisrMode.cs`、`TerrainFusionOutline.cs`、`Plugin.cs`）与构建 |
| 11:53 | `dist/` 与游戏内安装版本一致 |

“00:44”是需求方的近似记忆，无法从现有时间戳精确重建；本存档以 **11:53 源码 + 11:53 二进制**
为代码主版本，同时保留 01:54 二进制，两者都**不作为**视觉验收基线。

---

## 4. 如何只读使用

### 4.1 查看代码

直接用编辑器打开 `src/NOBNV/` 与 `unity/Assets/NOBNV/`。重点关注：

- `Runtime/TerrainFusionOutline.cs`：旧管线（深度预通道、3 张分类 mask、全屏合成）；
- `unity/Assets/NOBNV/TerrainOutline.shader`：旧的深度梯度轮廓、天空填充、海岸线采样；
- `Plugin.cs`：配置项全集（新配置规范的主要参考来源）；
- `VisrMode.cs`：URP `ScriptableRenderPass` 注入、径向菜单 Harmony 注入；
- `tools/build*.ps1`：构建入口。

### 4.2 重新构建（可选，仅在本机）

旧 C# 工程：

```powershell
dotnet build src/NOBNV/NOBNV.csproj -c Release -p:GameDir="E:\SteamLibrary\steamapps\common\Nuclear Option" -o out
```

旧 shader bundle（必须使用 Unity `2022.3.62f2c1`，中国版；普通 `2022.3.62f2` 不保证 bundle 可加载）：

```powershell
powershell -File tools/build-shaders.ps1 -UnityExe "C:\Program Files\Unity\Hub\Editor\2022.3.62f2c1\Editor\Unity.exe"
```

注意：

- 旧工程默认 `GameDir` 写死在 csproj 里，路径可能不同；
- Unity 构建需要有效许可证；旧日志里有 license 失败记录；
- 构建产物只用于对照，不要自动复制到游戏目录。

### 4.3 对照新基线

新项目从仓库根目录开始，旧实现的问题清单见：

- `docs/02-findings.md` — 旧管线失效机理与可复用点；
- `docs/03-architecture.md` — 新管线设计；
- `docs/09-proto-0044-approx.md` — 本存档的工程说明与限制。

---

## 5. 截图警告

`testshots/` 是旧原型的诊断截图，**不是通过验收的视觉基线**。它们：

- 大多只有夜视（NVG）画面，没有可见的连续地形/建筑轮廓；
- `diff_04_05.png` 近似全黑，说明该机位下 VISR 开关几乎没有画面差异；
- 包含第三方服务器玩家名（例如 “UNSClaties joined the game”）和第三方 mod 名称；
- 可能包含与当前源码不一致的旧构建画面。

保留它们只用于复盘“当时看到了什么”，不要把它们当作“效果应该长这样”的参考，
也不要用它们做像素级回归基准。新的视觉基线必须按 `docs/05-test-and-release.md`
的协议重新采集并打 `visual/NNNN` 标签。

---

## 6. 法律与归属

- Nuclear Option © Shockfront Studios；本存档不包含游戏资产或反编译代码。
- BepInEx © BepInEx team（LGPL-2.1）；本存档只包含对 DLL 的编译期引用，不重新分发 BepInEx。
- 旧项目代码与着色器为 MIT（见 `NOBNV-LICENSE`）。
- 旧 README 提到 Boscali Summer 的思路参考；本存档未包含其代码或资产。
