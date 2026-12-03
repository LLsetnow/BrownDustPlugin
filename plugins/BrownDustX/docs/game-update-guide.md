# 游戏版本更新后的 BrownDustX 维护与发布指南

当 BrownDust2（棕色尘埃 2）PC 客户端发布新版本后，按本指南检查、更新、验证并发布新版 `BrownDustX`，确保游戏正常加载 Mod 且 **BD2ModManager** 能够通过 GitHub 一键下载安装。

## 1. 确认游戏版本与是否需要更新

1. 记录目标客户端路径与新旧游戏版本（独立 PC 版示例：`F:\Neowiz\Browndust2\BrownDust2_10000002`）。
2. 查看当前游戏版本与已有插件版本：

```powershell
$gameRoot = 'F:\Neowiz\Browndust2\BrownDust2_10000002'
$bdxDll = Join-Path $gameRoot 'BepInEx\plugins\BrownDustX\lynesth.bd2.browndustx.dll'
$fi = Get-Item -LiteralPath $bdxDll
[pscustomobject]@{
    FileVersion     = $fi.VersionInfo.FileVersion
    ProductVersion  = $fi.VersionInfo.ProductVersion
    AssemblyVersion = [Reflection.AssemblyName]::GetAssemblyName($fi.FullName).Version.ToString()
    VersionTxt      = (Get-Content -Raw (Join-Path (Split-Path $bdxDll) 'version.txt')).Trim()
}
```

3. 启动客户端检查 `BepInEx\LogOutput.log`：
   - 若游戏仅热更资源、`Assembly-CSharp.dll` 未变且游戏版本号前三位一致，通常无需重做适配。
   - 若客户端主版本升级（例如 `2.39.10` → `2.40.15`），`Assembly-CSharp.dll` 中的混淆类型/方法名通常会重新生成，必须更新 `lynesth.bd2.browndustx.dll` 并同步版本号。

## 2. 更新插件文件（两条路径）

> 无论走哪条路径，请保持本仓库 `BepInEx/plugins/BrownDustX/` 目录只包含干净的运行时文件，**不要**把 `mods/`、`config.json`、`BD2ModManager.exe`、`uninstall.exe` 等用户或旧版残留文件提交进仓库。

### 路径 A：直接同步社区已发布的适配版（优先）

若 BrownDustX 社区（Discord）已发布对应新游戏版本的压缩包：

1. 解压新版压缩包，核对核心文件清单：
   - `BepInEx/plugins/BrownDustX/lynesth.bd2.browndustx.dll`
   - `BepInEx/plugins/BrownDustX/K4os.Compression.LZ4.dll`
   - `BepInEx/plugins/BrownDustX/resources/`（检查是否有新增或变更的图标资源）
   - `BepInEx/plugins/BrownDustX/volumes/`（若有更新一并同步）
2. 将上述文件覆盖到本仓库的 `BepInEx/plugins/BrownDustX/`。
3. 核对 `lynesth.bd2.browndustx.dll` 的 Windows `FileVersion`，并将其写入 `BepInEx/plugins/BrownDustX/version.txt`（例如 `2.41.0.1`）。

### 路径 B：基于上一版 DLL 本地迁移适配

若社区尚未发版，可基于上一版可用的 `lynesth.bd2.browndustx.dll` 与新旧两份 `BrownDust II_Data\Managed\Assembly-CSharp.dll` 进行迁移：

1. **备份上一版程序集**：更新游戏前先保留旧版的 `Assembly-CSharp.dll` 与 `lynesth.bd2.browndustx.dll`。
2. **生成新旧类型映射表**：对比新旧 `Assembly-CSharp.dll` 中 `BrownDustX` 引用的混淆类型，产出制表符分隔的 `type\t<OldType>\t...\t<NewType>` 映射文件。
3. **调整并运行 `tools/Port.cs`**：
   - 更新 [tools/Port.cs](../tools/Port.cs) 中的 `OldGame`、`NewGame`、`LocalVersion` 常量（以及针对新版本移除/变更补丁的处理逻辑）。
   - 使用 `csc.exe` 搭配游戏 `BepInEx\core\Mono.Cecil.dll` 编译并执行：

```powershell
$csc = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$cecil = 'F:\Neowiz\Browndust2\BrownDust2_10000002\BepInEx\core\Mono.Cecil.dll'
& $csc /nologo /out:Port.exe "/reference:$cecil" tools\Port.cs
.\Port.exe <oldPluginDll> <oldAssemblyCSharp> <newAssemblyCSharp> <typeMapFile> <outputDll>
```

   - 检查控制台输出，确保没有 `unresolved` 错误；将完整映射输出保存为 `docs/port-map-<gameVersion>.txt` 以便追溯（参考 [port-map-2.40.15.txt](port-map-2.40.15.txt)）。

4. **同步 Windows PE 版本资源（关键步骤）**：
   - `Mono.Cecil` 重写 DLL 后只会更新 .NET 的 `AssemblyVersion`、`[BepInPlugin]` 和自定义特性，**不会**同步 Win32 `.rsrc` 节里的 `VS_VERSIONINFO`（`FileVersion` / `ProductVersion`）。
   - **BD2ModManager 的「模组加载器」是通过读取 DLL 的 Windows `FileVersion` 判断版本的**。如果漏改这一项，即使游戏内实际加载了新版，ModManager 仍会显示旧版本号并标为「版本过旧」。
   - 更新 `.rsrc` 中的 `VS_FIXEDFILEINFO`（高/低 16 位版本号）以及 `StringFileInfo` 的 `FileVersion`、`ProductVersion` 字符串后，务必用第 1 节的 PowerShell 命令确认 `FileVersion`、`AssemblyVersion` 与 `version.txt` 三者完全一致。
5. 将校验通过的新 DLL 复制到本仓库 `BepInEx/plugins/BrownDustX/lynesth.bd2.browndustx.dll`，并同步更新 `BepInEx/plugins/BrownDustX/version.txt`。

## 3. 本地客户端实测验收

1. **退出游戏**，将仓库中的 `BepInEx/plugins/BrownDustX/` 同步到目标游戏安装目录。
2. 启动游戏，检查 `BepInEx\LogOutput.log`：
   - 确认 `[Info   :   BepInEx] Loading [BrownDustX <新版本>]`。
   - 确认立绘、过场动画与约会 Spine 替换钩子均已正常挂载，无 `Harmony` / `MissingMethodException` / `TypeLoadException` 报错。
   - 确认游戏加载画面右上角版本号显示正确，且已启用的 Mod 能正常生效。
3. 打开 **BD2ModManager** → 「模组加载器」→ 点击「刷新」：
   - 确认 BrownDustX 显示为新版本号且状态为「已安装」（非「版本过旧」）。

## 4. 打包发布压缩包

在仓库根目录执行打包脚本：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/package.ps1
```

脚本会读取 `BepInEx/plugins/BrownDustX/version.txt`，在 `dist/` 下生成 `BrownDustX-<version>.zip`。

打包后确认压缩包满足 **BD2ModManager** 的校验要求（见 `BD2ModManager` 的 `BDX_COMMON_FILES`）：
- 路径分隔符全部为正斜杠 `/`；
- 必须包含以下 3 个条目（含显式目录项 `resources/`）：
  - `BepInEx/plugins/BrownDustX/lynesth.bd2.browndustx.dll`
  - `BepInEx/plugins/BrownDustX/K4os.Compression.LZ4.dll`
  - `BepInEx/plugins/BrownDustX/resources/`

可用以下命令快速核验压缩包条目：

```powershell
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::OpenRead("dist\BrownDustX-$(Get-Content -Raw BepInEx\plugins\BrownDustX\version.txt | ForEach-Object Trim).zip")
try {
    $zip.Entries | Select-Object -ExpandProperty FullName
} finally {
    $zip.Dispose()
}
```

## 5. 提交代码并发布 GitHub Release

1. 提交本次更新到 `main` 并推送：

```powershell
git status --short
git add -A
git commit -m "release: BrownDustX <version> for game <gameVersion>"
git push origin main
```

2. 发布 GitHub Release（标签格式 `v<version>`，例如 `v2.40.15.1`，**不要**勾选 Pre-release，否则 BD2ModManager 的 GitHub 安装列表会过滤掉该版本）：

```powershell
$ver = (Get-Content -Raw BepInEx\plugins\BrownDustX\version.txt).Trim()
gh release create "v$ver" `
    --repo LLsetnow/BrownDustPlugin `
    --target main `
    --title "BrownDustX v$ver" `
    --notes "适配 BrownDust2 <gameVersion> 客户端。" `
    "dist\BrownDustX-$ver.zip"
```

3. 验证 BD2ModManager 下载源可用：
   - 访问 `https://api.github.com/repos/LLsetnow/BrownDustX/releases`，确认最新一条正式 Release 的 `tag_name` 为 `v<version>`，且 `assets` 中包含 `BrownDustX-<version>.zip`（文件名必须匹配 `/BrownDustX/i` 且以 `.zip` 结尾）。
   - 在 BD2ModManager「模组加载器」中打开 BrownDustX 的「从 GitHub 安装」，确认新版本显示为「推荐」并可正常下载安装。

## 6. 联动检查

游戏大版本升级后，除了更新 BrownDustX，通常还需同步检查配套项目：
- **资产仓库**：先更新 `Brown-Dust-2-Asset`（服装目录、约会场景 JSON、音频与 `catalog-manifest.json`）。
- **BD2ModManager**：按 [BD2ModManager 维护指南](https://github.com/LLsetnow/BD2ModManager/blob/main/docs/game-update-modmanager-guide.md) 同步新皮肤映射、约会场景以及 `BD2PreviewInteractions` 的原生约会奖励钩子。
