# 06 — 构建

## 1. 前置条件

| 组件 | 版本 / 路径 | 说明 |
| --- | --- | --- |
| Nuclear Option | 0.35（Unity 运行时 `6000.3.28f1`） | 只用于编译引用，不随仓库分发 |
| BepInEx | 5.4.23.4+（5.x） | 编译引用 `BepInEx/core/BepInEx.dll` |
| .NET SDK | 8+ / 10 | 构建 `netstandard2.1` 插件 |
| Unity Editor | **6000.0.28f1**（`E:\Unity\Editor\Unity.exe`） | 构建 Unity 6 shader bundle；生成的 bundle 已在实际游戏运行时 `6000.3.28f1` 中加载成功 |
| Unity 许可证 | 已激活 | batchmode 构建 shader 需要 |

默认路径：

```text
游戏：E:\SteamLibrary\steamapps\common\Nuclear Option
Unity：E:\Unity\Editor\Unity.exe
```

可用 `-GameDir` / `-UnityExe` 或环境变量 `NUCLEAR_OPTION_DIR` 覆盖。

## 2. 构建 shader bundle

```powershell
.\tools\build-shaders.ps1
# 或指定 Unity
.\tools\build-shaders.ps1 -UnityExe "E:\Unity\Editor\Unity.exe"
```

产物：

```text
unity/Build/novisr.shaders          # 未压缩 AssetBundle
dist/novisr.shaders                 # 自动复制
unity/build-shaders.log             # Unity 日志（不提交）
```

Unity 工程只包含三个 shader 与一个 Editor 构建脚本，不包含任何游戏资产：

```text
unity/Assets/NOVISR/
├── Depth.shader          Hidden/NOVISR/Depth
├── Mask.shader           Hidden/NOVISR/Mask
├── Composite.shader      Hidden/NOVISR/Composite
└── Editor/BuildShaderBundle.cs
```

## 3. 构建插件

```powershell
.\tools\build.ps1
# 或
dotnet build src\NOVISR\NOVISR.csproj -c Release -p:GameDir="E:\...\Nuclear Option" -o dist
```

产物：

```text
dist/
├── NOVISR.dll
├── NOVISR.pdb
├── NOVISR.deps.json
└── novisr.shaders
```

`tools/build.ps1` 会打印 DLL 与 bundle 的 SHA256，便于记录发布。

### 发布版 vs 开发版

诊断工具（`99. Debug`、MaskDebug 覆盖、ForceUnits 重绘、单位导出）只在 **开发版** 中编译。`tools/build.ps1` 默认构建 Release，产物不含任何调试代码；需要开发测试版时：

```powershell
.\tools\build.ps1 -Dev
# 等价于：dotnet build src\NOVISR\NOVISR.csproj -c Debug -p:GameDir="..."
```

开发版产物输出到 `dist-dev/`（已加入 `.gitignore`），不会覆盖发布用的 `dist/`；未找到 `unity/Build/novisr.shaders` 时会自动复用 `dist/novisr.shaders`。

| 构建 | 宏 | 输出 | 包含 `99. Debug` |
| --- | --- | --- | --- |
| Release（默认） | — | `dist/` | 否 |
| Debug / `-Dev` | `NOVISR_DEV` | `dist-dev/` | 是（无需解锁码） |

### 版本号规则

自 1.0.6 起：

- **只有正式发布 GitHub Release 时才增加语义版本号**（`VisrInfo.Version` / csproj `<Version>`，例如 `1.0.5` → `1.0.6`）。
- **内部构建 / 开发构建 / 测试构建只增加内部构建号**（`VisrInfo.BuildNumber`、csproj `<FileVersion>` 最后一段、`InformationalVersion` 括号内数字），不得在内部构建时预先增加语义版本号。
- 发布 GitHub Release 时：语义版本号进位一次，内部构建号在最近一次已使用的内部构建号基础上继续 +1（例如 `1.0.5(51)` 发布后内部构建到 `1.0.5(55)`，下一次 GitHub Release 为 `1.0.6(56)`）。
- `[BepInPlugin]` 仍然只接收纯数字语义版本（不带括号构建号）；日志/文档使用 `语义版本(内部构建号)` 文本。

## 4. 一键构建

```powershell
.\tools\build-shaders.ps1
.\tools\build.ps1
```

顺序不能反：`build.ps1` 只复制已存在的 bundle。

## 5. 自动部署

`tools/build.ps1` 默认在构建成功、更新 `dist/`（或 `dist-dev/`）后，把 `NOVISR.dll` 与 `novisr.shaders` 复制到
`<GameDir>\BepInEx\plugins\NOVISR`，但**不会启动游戏**，也不会删除插件目录里的其它文件。

- `-NoDeploy`：只构建并写入 `dist/` / `dist-dev/`，不复制到游戏目录。
- `-DeployDir <path>`：覆盖部署目录（默认 `<GameDir>\BepInEx\plugins\NOVISR`）。
- `-Dev`：构建开发诊断版到 `dist-dev/`，部署行为相同。

手动部署与测试流程见 `docs/05-test-and-release.md` §1。

## 6. 常见问题

### Unity 退出但没生成 bundle

查看 `unity/build-shaders.log` 末尾：

- `No valid Unity Editor license found`：先在 Unity Hub 激活许可证。
- `Shader error`：看具体 shader 与行号；本工程只依赖 `UnityCG.cginc`，不需要 URP 包。
- `executeMethod` 找不到：确认脚本编译通过（`Library/ScriptAssemblies`），以及命名空间是 `NOVISR.Editor`。

### 游戏日志报 bundle 缺失

`novisr.shaders` 必须与 `NOVISR.dll` 在同一个插件文件夹：

```text
BepInEx/plugins/NOVISR/
├── NOVISR.dll
└── novisr.shaders
```

### 游戏日志报 bundle 不包含 shader

- 检查 bundle 是否由 Unity 6（本机 `6000.0.28f1`）构建；
- 检查 shader 名是否仍是 `Hidden/NOVISR/Depth`、`Hidden/NOVISR/Mask`、`Hidden/NOVISR/Composite`；
- 可用 AssetStudio 打开 `novisr.shaders` 确认资源列表。

### 编译引用失败

`NOVISR.csproj` 会校验：

```text
$(GameDir)\NuclearOption_Data\Managed\Assembly-CSharp.dll
$(GameDir)\BepInEx\core\BepInEx.dll
```

缺任意一个都会在构建前给出明确错误。BepInEx 必须是 5.x，不是 6.x。

### `System.IO.Compression` 版本冲突警告

来自 Mirage 的引用，`MSB3277` 警告不影响插件运行；运行时使用游戏自带的程序集。
