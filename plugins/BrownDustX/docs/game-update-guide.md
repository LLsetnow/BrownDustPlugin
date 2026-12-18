# 游戏版本更新后的 BrownDustX 维护与发布指南

当 BrownDust2（棕色尘埃 2）PC 客户端发布新版本后，按本指南完成基线备份、版本检查、插件适配、PE 版本同步、客户端实测与 Release 发布，确保游戏正常加载 Mod 且 **BD2ModManager** 能通过 GitHub 正确识别与一键安装。

> **仓库目录约定（`LLsetnow/BrownDustPlugin`）**
>
> - 本地仓库根目录：`F:\Neowiz\BrownDustPlugin`（远程：`https://github.com/LLsetnow/BrownDustPlugin`）
> - BrownDustX 子目录：`plugins/BrownDustX/`
>   - 运行时文件：`plugins/BrownDustX/BepInEx/plugins/BrownDustX/`
>   - 迁移工具与脚本：`plugins/BrownDustX/tools/Port.cs`、`plugins/BrownDustX/scripts/package.ps1`
>   - 映射与维护文档：`plugins/BrownDustX/docs/`
> - 本地构建产物与基线备份：`dist/` 与 `dist/backups/game-<gameVersion>/`（已被 `.gitignore` 忽略，**不要**提交进 Git）

---

## 2.41.13 本地复跑

使用下节的命令模板，旧程序集取 game-2.41.12，输入插件和新程序集取 game-2.41.13（替换前备份，插件 2.41.12.1）。使用当前 Port.cs 和 update-pe-24113.py，审计脚本路径沿用下节。输出版本应为 2.41.13.1，映射记录见 [port-map-2.41.13.txt](port-map-2.41.13.txt)。回退只恢复替换前的 DLL 和 version.txt，旧插件需配套旧客户端。

## 本地复跑 2.40.16 → 2.41.12（BrownDustX 2.41.12.1）

以下命令在 PowerShell 7 的 BrownDustPlugin 仓库根目录执行。使用本次适配的 `tools/Port.cs` 和 `tools/update-pe-24112.py`，先确认本地有这两个版本的工具。后文的旧版本示例仅供追溯。约会插件另见[本地更新步骤](../../BD2PreviewInteractions/README.md#本地更新与验证)。

### 1. 分清输入和输出

本机 `dist/backups/game-2.41.12/` 保存的是升级插件时的现场。无版本前缀的 DLL 和 version.txt 是替换前的 **2.40.16.1**，同目录 Assembly-CSharp.dll 已是 **2.41.12**。旧游戏程序集要从 game-2.40.16 取。不要把已安装的 2.41.12.1 再当迁移输入。下次升级前另存当前游戏程序集和配套插件，避免覆盖这两套基线。

```powershell
$ErrorActionPreference = 'Stop'
$game = 'F:\Neowiz\Browndust2\BrownDust2_10000002'
$core = "$game\BepInEx\core"
$src = "$PWD\plugins\BrownDustX"
$rel = 'BepInEx\plugins\BrownDustX'
$dll = 'lynesth.bd2.browndustx.dll'
$base = "$PWD\dist\backups\game-2.41.12"
$old = "$PWD\dist\backups\game-2.40.16\Assembly-CSharp.dll"
$new = "$game\BrownDust II_Data\Managed\Assembly-CSharp.dll"
$audit = 'F:\Neowiz\releases\BrownDustX_2.41.12_Compatibility\Test-BrownDustXCompatibility.ps1'
$out = (New-Item -ItemType Directory -Path "dist\port-$([guid]::NewGuid())").FullName
if ((Get-FileHash $new).Hash -ne (Get-FileHash "$base\Assembly-CSharp.dll").Hash) { throw '客户端已变化' }
if ([Reflection.AssemblyName]::GetAssemblyName("$base\$dll").Version.ToString() -ne '2.40.16.1') { throw '基线不符' }
Copy-Item "$core\Mono.Cecil.dll" $out
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$out\Port.exe" "/reference:$out\Mono.Cecil.dll" "$src\tools\Port.cs"
if ($LASTEXITCODE) { throw '编译失败' }
& "$out\Port.exe" "$base\$dll" $old $new $core "$out\$dll" | Tee-Object -FilePath "$out\port-map.txt"
if ($LASTEXITCODE) { throw '检查映射日志' }
python "$src\tools\update-pe-24112.py" "$out\$dll"
if ($LASTEXITCODE) { throw 'PE 版本写入失败' }
(Get-Item "$out\$dll").VersionInfo | Select-Object FileVersion,ProductVersion
[Reflection.AssemblyName]::GetAssemblyName("$out\$dll").Version.ToString()
pwsh -NoProfile -File $audit -GameRoot $game -PluginPath "$out\$dll"
if ($LASTEXITCODE) { throw '引用审计未通过' }
```

第四个参数是依赖目录。工具自动匹配类型，检查输出中类型候选分数、Harmony 目标、反射字符串及成员映射。本次写入 11 个类型引用、13 个成员名和 12 个字符串，记录在 `docs/port-map-2.41.12.txt`。本地版移除了 LobbyDecorationsLimit 和 Minigame_SlapSlapPop，旧版的 152/150 个引用与本版的 146/127 个不能直接比较。新报告两项 unresolved 均应为 0。文件及程序集版本均应为 2.41.12.1，产品版本为 2.41.12.1+local.pc02。

下次迁移需重新核对 Port.cs 的 OldGame、NewGame、LocalVersion、诊断文本及匹配结果。PE 脚本写死了本次新旧版本及等长字符串，不能原样用于下一版。审计脚本在本机 releases 目录，未随仓库分发。

### 2. 打包、安装与回退

检查映射和版本后，在任务目录替换 `$src\$rel` 下的 DLL，把 version.txt 写成 2.41.12.1，将本次输出日志保存为对应版本的映射记录。核对原目录分支和差异，仅同步本次文件。回到原仓库根目录，在同一会话继续执行，重新指定原目录路径。

```powershell
Set-Location F:\Neowiz\BrownDustPlugin
$src = "$PWD\plugins\BrownDustX"
& "$src\scripts\package.ps1"
if (Get-Process 'BrownDust II' -ErrorAction SilentlyContinue) { throw '请先退出游戏' }
$backup = (New-Item -ItemType Directory -Path "dist\backup-bdx-$([guid]::NewGuid())").FullName
Copy-Item "$game\$rel\$dll","$game\$rel\version.txt",$new $backup
Copy-Item "$src\$rel\$dll","$src\$rel\version.txt" "$game\$rel"
pwsh -NoProfile -File $audit -GameRoot $game
if ($LASTEXITCODE) { throw '安装后引用审计失败' }
Start-Process "$game\BrownDust II.exe" -WorkingDirectory $game
```

包位于 `plugins/BrownDustX/dist/BrownDustX-2.41.12.1.zip`。核对本次 BepInEx/LogOutput.log 中的 `Loading [BrownDustX 2.41.12.1]`、`mod discovery started` 和 `standing, special and dating Spine hooks installed`，再实际打开已启用 Mod 的角色和约会场景。回退时退出游戏，从本次 $backup 仅还原 DLL 和 version.txt，保留 mods、resources 和配置。旧插件在新客户端有已知引用错误，恢复旧文件只能还原现场。


## 0. 升级前 / 每次适配后强制备份基线

官方启动器会直接覆写客户端目录。**每次启动客户端更新前，以及每次刚完成新版本适配后**，都必须备份当前已适配版本的 `Assembly-CSharp.dll` 与已安装插件，避免下次升级时失去旧版程序集基线。

```powershell
$gameVersion = '2.40.16' # 改为当前已适配的游戏版本
$gameRoot = 'F:\Neowiz\Browndust2\BrownDust2_10000002'
$backupDir = "F:\Neowiz\BrownDustPlugin\dist\backups\game-$gameVersion"

New-Item -ItemType Directory -Force -Path $backupDir | Out-Null
Copy-Item -LiteralPath (Join-Path $gameRoot 'BrownDust II_Data\Managed\Assembly-CSharp.dll') `
          -Destination (Join-Path $backupDir 'Assembly-CSharp.dll') -Force
Copy-Item -LiteralPath (Join-Path $gameRoot 'BepInEx\plugins\BrownDustX\lynesth.bd2.browndustx.dll') `
          -Destination (Join-Path $backupDir 'lynesth.bd2.browndustx.dll') -Force
Copy-Item -LiteralPath (Join-Path $gameRoot 'BepInEx\plugins\BrownDustX\version.txt') `
          -Destination (Join-Path $backupDir 'version.txt') -Force
```

> 若本次未及时备份导致旧版 `Assembly-CSharp.dll` 已被覆写，见下文「[2.3 应急恢复：上一版 `Assembly-CSharp.dll` 丢失时](#23-应急恢复上一版-assembly-csharpdll-丢失时)」。

---

## 1. 确认游戏版本、程序集变化与是否需要更新

1. 记录目标客户端路径（独立 PC 版：`F:\Neowiz\Browndust2\BrownDust2_10000002`）。
2. 同时检查客户端版本号、`Assembly-CSharp.dll` 哈希，以及已安装 BrownDustX 的四项版本字段：

```powershell
$gameRoot = 'F:\Neowiz\Browndust2\BrownDust2_10000002'
$asmPath  = Join-Path $gameRoot 'BrownDust II_Data\Managed\Assembly-CSharp.dll'
$ggmPath  = Join-Path $gameRoot 'BrownDust II_Data\globalgamemanagers'
$bdxDll   = Join-Path $gameRoot 'BepInEx\plugins\BrownDustX\lynesth.bd2.browndustx.dll'

# 从 globalgamemanagers 提取游戏版本号（形如 2.40.16）
$ggmText = [System.Text.Encoding]::GetEncoding('ISO-8859-1').GetString([System.IO.File]::ReadAllBytes($ggmPath))
$gameVer = [regex]::Matches($ggmText, '\b2\.\d+\.\d+\b') | Select-Object -First 1 -ExpandProperty Value

$fi = Get-Item -LiteralPath $bdxDll
[pscustomobject]@{
    GameVersion     = $gameVer
    AssemblySha256  = (Get-FileHash -LiteralPath $asmPath -Algorithm SHA256).Hash.ToLowerInvariant()
    FileVersion     = $fi.VersionInfo.FileVersion
    ProductVersion  = $fi.VersionInfo.ProductVersion
    AssemblyVersion = [Reflection.AssemblyName]::GetAssemblyName($fi.FullName).Version.ToString()
    VersionTxt      = (Get-Content -Raw (Join-Path (Split-Path $bdxDll) 'version.txt')).Trim()
} | Format-List
```

3. 启动客户端检查 `BepInEx\LogOutput.log`，判断是否需要重新适配：
   - **无需重做适配**：仅资源热更、`Assembly-CSharp.dll` SHA-256 未变化、游戏版本前三位未变且日志零异常。
   - **必须重新适配**：客户端发布新版本（例如 `2.39.10` → `2.40.15` 或 `2.40.15` → `2.40.16`），`Assembly-CSharp.dll` 哈希变动且混淆符号重新生成。常见失效信号包括：
     - `BepInEx\LogOutput.log` 出现 `MissingMethodException`、`TypeLoadException`、`Could not find method` 或 `[Error`；
     - `GearExport` 启动时报告 `InventoryManageUI` 混淆方法/字段未命中警告；
     - 未出现 `[Info   :BrownDustX] Standalone PC <version>: standing, special and dating Spine hooks installed.`；
     - 配套约会插件 `BD2PreviewInteractions` 出现 `Dating native-reward hooks unavailable: System.MissingMethodException: Spine interaction point reward helper`（说明约会插件也需要同步新版本的混淆方法名）。

---

## 2. 更新插件文件

> 无论走哪条路径，请保持 `plugins/BrownDustX/BepInEx/plugins/BrownDustX/` 目录只包含干净的运行时文件，**不要**把 `mods/`、`config.json`、`BD2ModManager.exe`、`uninstall.exe` 等用户或旧版残留文件提交进仓库。

### 2.1 路径 A：直接同步社区已发布的适配版（优先）

若 BrownDustX 社区（Discord）已发布对应新游戏版本的压缩包：

1. 解压新版压缩包，核对核心文件清单：
   - `BepInEx/plugins/BrownDustX/lynesth.bd2.browndustx.dll`
   - `BepInEx/plugins/BrownDustX/K4os.Compression.LZ4.dll`
   - `BepInEx/plugins/BrownDustX/resources/`（检查是否有新增或变更的图标资源）
   - `BepInEx/plugins/BrownDustX/volumes/`（若有更新一并同步）
2. 将上述文件覆盖到本仓库的 `plugins/BrownDustX/BepInEx/plugins/BrownDustX/`。
3. 核对 `lynesth.bd2.browndustx.dll` 的 Windows `FileVersion`、`AssemblyVersion` 是否一致，并将其写入 `plugins/BrownDustX/BepInEx/plugins/BrownDustX/version.txt`（例如 `2.41.0.1`）。

### 2.2 路径 B：基于上一版 DLL 本地迁移适配

若社区尚未发版，可基于上一版可用的 `lynesth.bd2.browndustx.dll` 与新旧两份 `Assembly-CSharp.dll` 在本地完成迁移。

#### 步骤 1：生成新旧类型映射表（Type Map）

对比旧版 `Assembly-CSharp.dll` 与新版 `Assembly-CSharp.dll` 中 `BrownDustX` 引用的所有混淆类型，生成制表符分隔的 `type` 映射文件：

```text
type	<OldTypeFullName>	<OldRid>	<FeatureCount>	<NewType1>;<NewRid1>;<Score1>|<NewType2>;<NewRid2>;<Score2>|...
```

生成与复核要点：
- **必须同时扫描两处引用源**：
  1. `ModuleDefinition.GetTypeReferences()` 中 `Scope == "Assembly-CSharp"` 的混淆类型；
  2. 所有 `[HarmonyLib.HarmonyPatch(typeof(...), ...)]` 特性构造参数中的混淆类型。
  > 仅扫描 `GetTypeReferences()` 会遗漏只在 `[HarmonyPatch]` 特性里声明的混淆目标类型，导致 `RetargetHarmony` 在迁移时找不到对应的新类型。
- **配置 `DefaultAssemblyResolver`**：使用 `Mono.Cecil` 读取插件 DLL 与自定义特性时，务必向解析器添加旧客户端 `BrownDust II_Data\Managed` 以及 `BepInEx\core` 目录，否则解析 `[HarmonyPatch]` 会抛出 `AssemblyResolutionException: Failed to resolve assembly: '0Harmony'`。
- **核验匹配置信度**：按成员归一化签名、属性、接口、嵌套类型构造特征袋计算相似度（Dice 系数）。正常情况下首选候选分数在 `0.98 ~ 1.00` 且与第二候选明显拉开差距；若某条分数偏低或并列，需人工反编译确认后再写入映射表。

#### 步骤 2：调整并运行 `plugins/BrownDustX/tools/Port.cs`

1. 检查并更新 [tools/Port.cs](../tools/Port.cs) 中的版本与文案常量：
   - `OldGame`：上一版游戏版本号（如 `"2.40.15"`）
   - `NewGame`：目标游戏版本号（如 `"2.40.16"`）
   - `LocalVersion`：本次产出插件版本号（如 `"2.40.16.1"`）
   - `ConvertVersion(...)`：旧插件补丁号后缀（如 `OldGame + ".1"` 或 `OldGame + ".2"`）
   - `AddDiagnostics(...)`：日志中的游戏版本号文案（`Standalone PC <NewGame>: ...`）
2. 了解 `Port.cs` 的核心改写机制（便于排错）：
   - **类型引用改写（`typeRewrites`）**：按 `type` 映射表重命名所有引用的 `Assembly-CSharp` 混淆类型。
   - **成员引用改写（`memberRewrites`）**：依次按 ① 归一化签名唯一匹配 → ② 方法体 IL 形状精确匹配 → ③ 非混淆调用方内上下文字段使用特征匹配（`MatchFieldByUse`） → ④ 同类型同签名顺序位置回退（`ordered`）解析；任意引用无法唯一消歧都会输出 `unresolved` 并中止写出。
   - **字符串字面量改写（`literalRewrites`）**：替换版本号字面量，以及 `SpineReplacer`、`LobbyDecorationsLimit` 中通过反射引用的混淆方法/字段名。
   - **Harmony 特性改写（`RetargetHarmony`）**：同步改写 `[HarmonyPatch]` 中的混淆方法/属性名，**并同时改写混淆声明类型**（`decl -> module.ImportReference(current)`），解决类本身也带混淆名时钩子失效的问题。
   - **独立 PC 适配与幂等保护**：移除已停用的 `NoToCensorship` / `SlapSlapPopNetworkBypass` 补丁；若输入 DLL 已包含 `ReportPc02`（即基于上一版已本地化 DLL 连续迁移），自动跳过重复调用 `AddDiagnostics` 与 `HideRetiredSetting`。
   - **.NET 版本元数据更新**：同步 `[BepInPlugin]`、`AssemblyFileVersionAttribute`、`AssemblyInformationalVersionAttribute`（`<LocalVersion>+local.pc02`）、字段版本常量、`Assembly.Name.Version` 并刷新 `Mvid`。
3. 在仓库根目录使用 `csc.exe` 搭配游戏自带的 `Mono.Cecil.dll` 编译并运行：

```powershell
$csc   = 'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$cecil = 'F:\Neowiz\Browndust2\BrownDust2_10000002\BepInEx\core\Mono.Cecil.dll'
$work  = New-Item -ItemType Directory -Force -Path "$env:TEMP\bdx-port"

Copy-Item -LiteralPath $cecil -Destination (Join-Path $work 'Mono.Cecil.dll') -Force
& $csc /nologo "/out:$work\Port.exe" "/reference:$work\Mono.Cecil.dll" 'plugins\BrownDustX\tools\Port.cs'

& "$work\Port.exe" `
    '<oldPluginDll>' `
    '<oldAssemblyCSharp>' `
    '<newAssemblyCSharp>' `
    'F:\Neowiz\Browndust2\BrownDust2_10000002\BepInEx\core' `
    "$work\lynesth.bd2.browndustx.dll" | Tee-Object -FilePath "$work\port-output.txt"
```

4. 检查控制台输出：
   - 必须以 `wrote <N> type refs, <M> member names, <K> literals` 正常退出（返回码 `0`），不能有任何 `unresolved` 错误；
   - 核对 `Harmony`、`reflection`、`member`、`field use`、`ordered` 每一条映射是否符合预期。

#### 步骤 3：保存完整映射档案

将本次迁移的完整记录保存为 `plugins/BrownDustX/docs/port-map-<gameVersion>.txt`（格式参考 [port-map-2.40.16.txt](port-map-2.40.16.txt)），建议包含：
1. 头部 4 行元信息：目标版本、目标 `Assembly-CSharp.dll` SHA-256、最终插件 DLL SHA-256、基线来源说明；
2. 全部 `type\t...` 映射行（**务必保留**，以便未来旧程序集丢失时可以反向还原基线）；
3. `Port.exe` 输出的全部 `reflection` / `member` / `Harmony` / `field use` / `ordered` / `wrote` 记录。

---

### 2.3 应急恢复：上一版 `Assembly-CSharp.dll` 丢失时

如果客户端已被官方启动器直接升级覆盖（例如从 `2.40.15` 直接升到 `2.40.16`），找不到上一版 `Assembly-CSharp.dll`，但本机仍保存有**更早版本**的 `Assembly-CSharp.dll`（例如旧渠道 `BrownDust2_10000001` 的 `2.39.10` 或 `dist/backups/game-<older>/Assembly-CSharp.dll`）以及历次 `port-map-*.txt`，可按以下三步无损恢复基线（`2.40.16.1` 即按此方案完成）：

1. **准备反向映射表**：从旧版记录（`type`、`member`、`reflection`、`Harmony`）提取 `新混淆名 -> 更早基线混淆名` 的反向映射；
   - 对于 `[HarmonyPatch]` 特性，若声明类型本身也被改写，除 `NewType::NewMember -> OldType::OldMember` 外，同时补充 `OldType::NewMember -> OldType::OldMember` 别名映射，防止类型名已先还原导致成员名未命中。
2. **还原临时基线 DLL 并验证**：
   - 使用 `Mono.Cecil` 读取当前已适配插件 DLL（配置 `DefaultAssemblyResolver` 指向旧客户端 `Managed/` 与 `BepInEx/core/`），将所有混淆类型引用、成员引用、`Ldstr` 反射字面量以及 `[HarmonyPatch]` 特性目标反向改写回更早版本；
   - 用静态解析脚本对照更早版本的 `Assembly-CSharp.dll` 核查：确认恢复后的临时基线 DLL 中所有 `Assembly-CSharp` 类型与成员引用均 100% 可解析（无 `missing` / `unresolved`）。
3. **一步迁移到目标版本**：
   - 以「还原后的临时基线 DLL + 更早版本的 `Assembly-CSharp.dll` + 新版 `Assembly-CSharp.dll`」重新生成目标版本 `type` 映射表，再执行 `Port.exe` 迁移到目标游戏版本。
   - 迁移完成后，立刻按第 0 节备份当前新版 `Assembly-CSharp.dll` 到 `dist/backups/game-<gameVersion>/`。

---

### 2.4 同步 Windows PE 版本资源（`.rsrc`）与静态引用审计

**关键步骤（漏做会导致 BD2ModManager 判定为「版本过旧」）：**

- `Mono.Cecil` 重写 DLL 后只会更新 .NET 的 `AssemblyVersion`、`[BepInPlugin]` 和自定义特性，**不会**更新 Win32 `.rsrc` 节里的 `VS_VERSION_INFO`（`FileVersion` / `ProductVersion`）。
- **BD2ModManager 的「模组加载器」是通过读取 DLL 的 Windows `FileVersion` 判断版本的**。如果漏改 `.rsrc`，游戏内虽会加载新版，但 ModManager 仍显示旧版本号并标为「版本过旧」。

修补与校验要求：
1. 在 PE 文件的 `.rsrc` 节定位 UTF-16LE 的 `VS_VERSION_INFO\0`，4 字节对齐后校验 `VS_FIXEDFILEINFO` 签名 `0xFEEF04BD`（并确认 PE 证书目录为空，避免破坏数字签名）。
2. 更新两处版本数据：
   - **二进制固定版本号**：在 `VS_FIXEDFILEINFO` 偏移 `+8`（`dwFileVersionMS`/`LS`）与 `+16`（`dwProductVersionMS`/`LS`）各写入小端序 `(major << 16) | minor` 与 `(build << 16) | revision`（例如 `2.40.16.1` → `(2<<16)|40` 与 `(16<<16)|1`）。
   - **字符串版本信息**：更新 `StringFileInfo` 中 UTF-16LE 的 `FileVersion`（如 `2.40.16.1`）与 `ProductVersion`（如 `2.40.16.1+local.pc02`），确认新字符串字节长度不超过原有槽位容量、清零剩余字节并同步更新对应的 `wValueLength`（UTF-16 字符数，位于键名前 4 字节）。
3. 完整性断言：
   - 确认 `.rsrc` 节以外的所有字节与修补前逐字节一致；
   - 运行第 1 节的版本检查脚本，确认 `FileVersion`、`AssemblyVersion` 与 `version.txt` 三者**完全一致**（例如均为 `2.40.16.1`），`ProductVersion` 为 `2.40.16.1+local.pc02`；
   - 对最终 DLL 执行 `Assembly-CSharp` 引用审计，确认所有直接引用成员在目标客户端程序集中均能解析。
4. 将校验通过的 DLL 复制到 `plugins/BrownDustX/BepInEx/plugins/BrownDustX/lynesth.bd2.browndustx.dll`，并同步更新 `plugins/BrownDustX/BepInEx/plugins/BrownDustX/version.txt`。

---

## 3. 本地客户端实测验收与协同插件检查

1. **退出游戏**，将 `plugins/BrownDustX/BepInEx/plugins/BrownDustX/` 同步到目标游戏安装目录（例如 `F:\Neowiz\Browndust2\BrownDust2_10000002\BepInEx\plugins\BrownDustX\`）。
2. 启动游戏，检查 `BepInEx\LogOutput.log`，逐项核对关键输出（以 `2.40.16.1` 实测日志为基准）：
   - **BrownDustX 主插件加载与钩子注册**：
     ```text
     [Info   :   BepInEx] Loading [BrownDustX 2.40.16.1]
     [Info   :BrownDustX] Standalone PC 2.40.16: mod discovery started.
     [Info   :BrownDustX] Standalone PC 2.40.16: standing, special and dating Spine hooks installed.
     ```
   - **内置子插件无告警**：
     - `[Info   :   BepInEx] Loading [GearExport 1.0.0]` 后**不得出现**混淆方法未命中警告（`GearExport` 依赖 `InventoryManageUI` 混淆成员，是校验补丁对齐度的重要哨兵）；
     - 整份日志不应出现 `MissingMethodException`、`Could not find method`、`TypeLoadException` 或 `[Error   :` 记录。
   - **同目录配套插件联动核对（重要）**：
     - **约会插件 `BD2PreviewInteractions`**：确认日志输出预期新版版本号（如 `Loading [BD2 Preview Interactions 0.5.4]`）且出现 `Dating native-reward hooks ready.`。
       > **排错提示**：若日志出现 `Dating native-reward hooks unavailable: System.MissingMethodException: Spine interaction point reward helper`，先检查客户端里实际安装的 `BD2PreviewInteractions.dll` 文件版本是否为最新适配版（`2.40.16` 实测中曾因客户端仍残留 `0.5.3` 而报错）；从 `dist/BD2PreviewInteractions-<ver>.zip` 恢复时注意该压缩包根目录下直接放置 `BD2PreviewInteractions.dll` 与 `plugin.json`，应解压到 `BepInEx\plugins\BD2PreviewInteractions\`。
     - **皮肤插件 `BD2CostumeSkins`**：确认输出 `Skin hooks ready: native Skin button, illustration/background, SD model and skill viewer.` 且映射清单加载无误。
3. 打开 **BD2ModManager** → 「模组加载器」→ 点击「刷新」：
   - 确认 BrownDustX 显示为新版本号且状态为「已安装」（非「版本过旧」）。
4. **明确验收边界**：仅检查 `LogOutput.log` 确认插件加载与钩子注册，**不等于**具体 Mod 的游戏内立绘/过场/约会视觉替换已逐项实测。若发版前尚未实测具体 Mod 显示效果，应在发布说明或交接记录中如实标注。

---

## 4. 打包与压缩包校验

在仓库根目录 `F:\Neowiz\BrownDustPlugin` 执行打包脚本（**务必附带 `-ExecutionPolicy Bypass`**，否则 Windows 默认执行策略会报 `running scripts is disabled on this system`）：

```powershell
powershell -ExecutionPolicy Bypass -File plugins/BrownDustX/scripts/package.ps1
```

> **输出路径说明**：`plugins/BrownDustX/scripts/package.ps1` 以 `$PSScriptRoot\..` 为根，会在 `plugins/BrownDustX/dist/BrownDustX-<version>.zip` 生成安装包。若统一归档到仓库根目录 `dist/`，请将产物移动/复制到 `dist/BrownDustX-<version>.zip`（或直接在 `plugins/BrownDustX` 目录使用 Windows 自带 `tar.exe -a -cf ..\..\dist\BrownDustX-<version>.zip BepInEx` 打包并执行下列校验）。

打包后确认压缩包满足 **BD2ModManager** 的校验要求（对应 `BD2ModManager` `src-tauri/src/game/installer.rs` 中的 `BDX_COMMON_FILES`）：
- 所有条目路径以 `BepInEx/` 开头，路径分隔符全部为正斜杠 `/`（不能包含反斜杠 `\`）；
- 必须包含以下 3 个必选条目（含显式目录项 `resources/`）以及 `version.txt`：
  - `BepInEx/plugins/BrownDustX/lynesth.bd2.browndustx.dll`
  - `BepInEx/plugins/BrownDustX/K4os.Compression.LZ4.dll`
  - `BepInEx/plugins/BrownDustX/resources/`
  - `BepInEx/plugins/BrownDustX/version.txt`

可用以下命令一键核验 ZIP 结构、正斜杠规范以及包内 DLL 哈希与 `version.txt`：

```powershell
Add-Type -AssemblyName System.IO.Compression.FileSystem
$ver = (Get-Content -Raw 'plugins\BrownDustX\BepInEx\plugins\BrownDustX\version.txt').Trim()
$zipPath = "dist\BrownDustX-$ver.zip"
$expectedDllHash = (Get-FileHash -LiteralPath 'plugins\BrownDustX\BepInEx\plugins\BrownDustX\lynesth.bd2.browndustx.dll' -Algorithm SHA256).Hash.ToLowerInvariant()

$zip = [System.IO.Compression.ZipFile]::OpenRead((Resolve-Path $zipPath).Path)
try {
    $names = @($zip.Entries | Select-Object -ExpandProperty FullName)
    $required = @(
        'BepInEx/plugins/BrownDustX/lynesth.bd2.browndustx.dll',
        'BepInEx/plugins/BrownDustX/K4os.Compression.LZ4.dll',
        'BepInEx/plugins/BrownDustX/resources/',
        'BepInEx/plugins/BrownDustX/version.txt'
    )
    $missing = @($required | Where-Object { $_ -notin $names })
    $badPaths = @($names | Where-Object { $_ -like '*\*' -or -not $_.StartsWith('BepInEx/') })

    $tmp = New-Item -ItemType Directory -Force -Path "$env:TEMP\bdx-zip-check"
    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($required[0]), (Join-Path $tmp 'bdx.dll'), $true)
    [System.IO.Compression.ZipFileExtensions]::ExtractToFile($zip.GetEntry($required[3]), (Join-Path $tmp 'version.txt'), $true)
    $zipDllHash = (Get-FileHash -LiteralPath (Join-Path $tmp 'bdx.dll') -Algorithm SHA256).Hash.ToLowerInvariant()
    $zipVer = (Get-Content -Raw (Join-Path $tmp 'version.txt')).Trim()

    [pscustomobject]@{
        ZipPath      = $zipPath
        ZipSha256    = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
        EntryCount   = $names.Count
        Missing      = ($missing -join ', ')
        BadPaths     = ($badPaths -join ', ')
        DllHashMatch = ($zipDllHash -eq $expectedDllHash)
        VersionMatch = ($zipVer -eq $ver)
    } | Format-List
} finally {
    $zip.Dispose()
}
```

---

## 5. 提交代码并发布 GitHub Release

1. 核对工作区改动并提交到 `main`（如按团队规范走 PR，请先在独立分支提交 PR 合入 `main`）：

```powershell
git status --short
git diff --check -- plugins/BrownDustX
git add plugins/BrownDustX
git commit -m "release: BrownDustX <version> for game <gameVersion>"
git push origin main
```

2. 发布 GitHub Release（标签格式 `v<version>`，例如 `v2.40.16.1`）：
   - **不要**勾选 Pre-release，否则 BD2ModManager 的 GitHub 安装列表会过滤掉该版本；
   - **保留为仓库 `Latest` Release**：同仓库中的约会插件（`dating-v*`）与皮肤插件（`skins-v*`）发布时使用 `--latest=false`，确保 `BrownDustX` 始终是 `LLsetnow/BrownDustPlugin` 的 Latest 入口。

```powershell
$ver = (Get-Content -Raw 'plugins\BrownDustX\BepInEx\plugins\BrownDustX\version.txt').Trim()
gh release create "v$ver" `
    --repo LLsetnow/BrownDustPlugin `
    --target main `
    --latest `
    --title "BrownDustX v$ver" `
    --notes "适配 BrownDust2 <gameVersion> 独立 PC 客户端。" `
    "dist\BrownDustX-$ver.zip"
```

3. 验证 **BD2ModManager** 下载源可用：
   - 访问 `https://api.github.com/repos/LLsetnow/BrownDustPlugin/releases?per_page=100`（与 BD2ModManager `ModLoaderTab.vue` 中的 `BROWNDUSTX_RELEASES_URL` 一致），确认最新正式 Release 的 `tag_name` 为 `v<version>`，且 `assets` 中包含 `BrownDustX-<version>.zip`（文件名必须匹配 `/BrownDustX/i` 且以 `.zip` 结尾）；
   - 在 BD2ModManager「模组加载器」中打开 BrownDustX 的「从 GitHub 安装」，确认新版本显示为「推荐（latest）」并可正常下载安装。

---

## 6. 联动检查

游戏版本更新后，除 BrownDustX 主插件外，按依赖顺序同步核对以下配套项：

1. **约会插件 `BD2PreviewInteractions`**：检查 `SpineInteractionActionController` 原生约会奖励方法混淆名是否变化，更新 `plugins/BD2PreviewInteractions/Plugin.cs`、`.csproj`、`README.md` 与 `plugin-versions.json`，通过 `.\scripts\package-plugin.ps1 -Plugin dating -GameRoot <游戏目录>` 打包并签名发布（标签 `dating-v<版本>`，`--latest=false`）。
2. **皮肤插件 `BD2CostumeSkins`**：确认 `Skin hooks ready` 日志正常；如有新皮肤映射，同步 `data/costume-skins-default.json` 并打包签名发布（标签 `skins-v<版本>`，`--latest=false`）。
3. **资产仓库 `Brown-Dust-2-Asset`**：按 [素材刷新指南](https://github.com/LLsetnow/Brown-Dust-2-Asset/blob/master/docs/game-update-asset-refresh-guide.md) 更新角色立绘、约会场景 JSON、音频与 `catalog-manifest.json`。
4. **管理工具 `BD2ModManager`**：按 [BD2ModManager 维护指南](https://github.com/LLsetnow/BD2ModManager/blob/main/docs/game-update-modmanager-guide.md) 同步 `characters.json`、`modmanager.json`、默认皮肤映射与插件版本。

---

## 7. 版本适配记录

### `2.40.16.1`（适配 BrownDust2 `2.40.16` 独立 PC 客户端 `BrownDust2_10000002`）

- **目标 `Assembly-CSharp.dll` SHA-256**：`1f4c8dde23cdb1f2492a47c16bf81d58e65dc8d485aa8123e579545d659be361`
- **插件 DLL SHA-256**：`1599c9188b7e3ac9f0abcfada894fe7a1ffcc08278455a36f8ac10cc6677b0b0`（`FileVersion` / `AssemblyVersion` / `version.txt` 均为 `2.40.16.1`，`ProductVersion` 为 `2.40.16.1+local.pc02`）
- **本地安装包**：`dist/BrownDustX-2.40.16.1.zip`（29 个条目，349,962 字节，SHA-256：`158aebbeb0d74ae48c6d7ca6cd6cc72bcab6d1fe327b7105592ec6df95212cb7`）
- **映射记录**：[port-map-2.40.16.txt](port-map-2.40.16.txt)（共改写 11 处类型引用、20 个成员名、13 个字面量及 9 处 `[HarmonyPatch]` 目标）
- **本地基线备份**：`dist/backups/game-2.40.16/Assembly-CSharp.dll`（及旧版 `BrownDustX-2.40.15.1-installed.dll`、`BD2PreviewInteractions-0.5.3-installed.dll`）
- **关键改动与处理过程**：
  1. 因 `02` 客户端已由启动器直接从 `2.40.15` 升级至 `2.40.16`，`2.40.15` 的 `Assembly-CSharp.dll` 已丢失；本次通过 [port-map-2.40.15.txt](port-map-2.40.15.txt) 将 `2.40.15.1` 插件反向还原回 `2.39.10` 基线，再对照 `2.40.16` 程序集一步迁移完成。
  2. 增强 [tools/Port.cs](../tools/Port.cs)：`RetargetHarmony` 新增对 `[HarmonyPatch]` 混淆声明类型的同步改写；为 `NoToCensorship` 移除逻辑及 `AddDiagnostics` / `HideRetiredSetting` 增加幂等保护（检测 `ReportPc02`），支持基于已本地化 DLL 连续迁移。
  3. 同步更新类型映射扫描逻辑，把 `[HarmonyPatch]` 特性中的混淆类型纳入映射范围，并把完整 `type` 行归档进 `port-map-2.40.16.txt`。
  4. 同步校验配套插件：恢复并确认 `BD2PreviewInteractions 0.5.4`（补充 `2.40.16` 原生奖励混淆方法名 `ὦὯὢὡὢὭὦὪὡὪὠ`）已正确部署到客户端。
- **实测验收结果**：
  - 已通过实机启动 `BepInEx\LogOutput.log` 验证：`BrownDustX 2.40.16.1` 加载成功，立绘、特殊立绘与约会 Spine 钩子均已注册，`GearExport 1.0.0` 原先的混淆方法未命中警告已消除，`BD2PreviewInteractions 0.5.4` 确认 `Dating native-reward hooks ready.`，`BD2CostumeSkins 0.1.2` 确认 `Skin hooks ready`，全日志零报错。
  - **未覆盖项与待办**：本次验收到插件加载与钩子注册为止，具体 Mod 的游戏内显示效果尚未逐项实测；资产仓库 `catalog-manifest.json` 仍标记 `2.40.15`；安装包当前保存在本地 `dist/`，待确认后提交推送并创建 GitHub Release。

### `2.40.15.1`（适配 BrownDust2 `2.40.15` 独立 PC 客户端 `BrownDust2_10000002`）

- **插件 DLL SHA-256**：`9ec822d5154094a7988f670324028846833bb700dd90a617cff62eced61e5fb5`
- **本地安装包**：`dist/BrownDustX-2.40.15.1.zip`（SHA-256：`0fec9f5e79c4f5b54f3e98cf8cb159873b9f7b7511e09c01d06a4245f7872fda`）
- **映射记录**：[port-map-2.40.15.txt](port-map-2.40.15.txt)（从 Google Play Games 渠道 `2.39.10` / BrownDustX `2.39.10.2` 迁移至独立 PC 渠道 `2.40.15`）
- **关键改动**：
  1. 复用原有 BepInEx `5.4.22` x64 框架至独立 PC 客户端 `BrownDust2_10000002`。
  2. 移除并隐藏独立 PC 版不再适用的 `NoToCensorship`（`REMOVE CENSORSHIP` 配置项）及关联的 `SlapSlapPopNetworkBypass` 补丁，注入 `ReportPc02` 启动诊断日志。
  3. 修正 Win32 `.rsrc` 中的 `VS_VERSION_INFO`（`FileVersion` / `ProductVersion`），解决 BD2ModManager 仍显示 `2.39.10.2` 并标记版本过旧的问题。
