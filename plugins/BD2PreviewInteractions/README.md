# BD2 Preview Interactions

BD2ModManager 的约会互动插件 0.5.8，包含 BrownDust2 2.41.13、2.41.12 和 2.40.16 的原生约会奖励钩子映射，以及旧版约会 Mod 缺少 `_v3`/`_v2` 版本动画时的自动回退兼容。插件只管理游戏的官方原生约会入口；P 本地预览入口已移除。

## 在游戏中使用

- 官方原生入口按设置更新游戏左侧的约会列表，开启的场景会补入对应的官方入口。默认允许本地进入章节进度不足的约会，不修改账号进度。仅本地解锁的场景和插件补入的入口均跳过互动点奖励请求。
- 账号已有且已解锁的入口继续使用游戏自己的奖励流程；插件添加的本地原生列表项不会发放账号奖励。
- 关闭管理总开关或某个原生入口后，重新进入约会界面生效。没有可用的约会入口时，游戏会提示并返回。

设置保存在游戏的 `BepInEx/plugins/BD2PreviewInteractions/settings.json`。旧配置中的 `pEntriesEnabled` 和场景预览数据仅为兼容读取而保留，不会创建 P 入口或本地预览。旧版 cfg 的 `UseNativeDatingEntries` 用于读取 schema v1 配置迁移。

## 在约会互动页面配置模组

Manager 在每张角色卡片上提供「配置模组」，直接打开与「角色」页面共用的完整配置窗口，并默认选中「约会」标签。模组选择保存到当前配置文件，与「模组」页面共用状态；应用更改后由游戏官方约会入口读取已启用的模组。

## 本地更新与验证

### 2.41.12 适配记录

0.5.4 在新客户端能注册列表钩子，但报告 `MissingMethodException: Spine interaction point reward helper`。Plugin.cs 中 InstallNativeRewardHook 会按名称和参数查找实例方法。若奖励保护未安装，插件不会补入本地入口。保留这个保护条件和原有名称，避免影响账号已有入口。

在 BrownDustPlugin 根目录用 PowerShell 7 检查两个版本。下面只读取元数据。每版应只有一个符合条件的方法，本次两者均为 51 条指令，操作码顺序相同。若出现多个候选或调用关系变化，先复核调用点和奖励组读取逻辑。

```powershell
$ErrorActionPreference = 'Stop'
$game = 'F:\Neowiz\Browndust2\BrownDust2_10000002'
$old = "$PWD\dist\backups\game-2.40.16"
Add-Type -Path "$game\BepInEx\core\Mono.Cecil.dll"
foreach ($dir in $old,"$game\BrownDust II_Data\Managed") {
    $m = [Mono.Cecil.ModuleDefinition]::ReadModule("$dir\Assembly-CSharp.dll")
    try {
        $t = $m.GetType('SpineInteractionActionController')
        $hits = @($t.Methods.Where({
            !$_.IsStatic -and $_.ReturnType.FullName -eq 'System.Void' -and
            $_.Parameters.Count -eq 1 -and $_.Parameters[0].ParameterType.Name -eq 'SpineInteractionPoint' -and
            $_.Body.Instructions.Operand.Name -contains 'get_RewardGroupId'
        }))
        if ($hits.Count -ne 1) { throw "需人工检查 $dir" }
        $f = $hits[0]
        "$dir $($f.Name) $($f.Body.Instructions.Count)"
        $f.Body.Instructions.OpCode.Name -join ' '
    } finally { $m.Dispose() }
}
```

本次在 Plugin.cs 的候选列表首位加入 `ὭὧὩὡὤὢὩὪὯὭὭ`，保留 2.40.16 的 `ὦὯὢὡὢὭὦὪὡὪὠ` 等历史名称。同步修改 BepInPlugin、BD2PreviewInteractions.csproj 的 Version、仓库根 plugin-versions.json 的 dating 和本文版本说明，均为 0.5.5。保留官方原生入口和原有配置，不恢复 P 预览。

### 本地构建和替换

在任务目录验证后，检查原目录 git status 和文件差异，仅同步上述四个文件。以下命令从原仓库根目录执行，沿用上面的 $game。显式传 GameRoot，避免项目默认选到 10000001。需要 .NET 10 SDK。

```powershell
Set-Location F:\Neowiz\BrownDustPlugin
$name = 'BD2PreviewInteractions'
foreach ($test in 'NativeDatingEntryTests','DatingSettingsTests') {
    dotnet run --project "plugins\$name\tests\$test\$test.csproj" -c Release "-p:GameRoot=$game"
    if ($LASTEXITCODE) { throw "$test 失败" }
}
& .\scripts\package-plugin.ps1 -Plugin dating -GameRoot $game
$save = (New-Item -ItemType Directory -Path "dist\backup-dating-$([guid]::NewGuid())").FullName
Expand-Archive "dist\$name-0.5.5.zip" "$save\new"
$next = "$save\new\$name.dll"
if ([Reflection.AssemblyName]::GetAssemblyName($next).Version.ToString() -ne '0.5.5.0') { throw '版本不符' }
if (Get-Process 'BrownDust II' -ErrorAction SilentlyContinue) { throw '请先退出游戏' }
$target = "$game\BepInEx\plugins\$name\$name.dll"
Copy-Item $target "$save\$name.dll"
Copy-Item $next $target
if ((Get-FileHash $next).Hash -ne (Get-FileHash $target).Hash) { throw '安装校验失败' }
Start-Process "$game\BrownDust II.exe" -WorkingDirectory $game
```

本次列表测试 10 项、设置和迁移测试 9 项通过。回退时退出游戏，执行 `Copy-Item "$save\$name.dll" $target`，重启核对版本。首次升级前的 0.5.4 另存于 `dist/backups/game-2.41.12/BD2PreviewInteractions-0.5.4-before-update.dll`。不要把备份放在 BepInEx 扫描目录内。

### 验收和异常定位

进入约会列表，分别打开账号原有入口和补入入口，检查角色加载、互动、姿势切换和重置。重启前保留本次日志。

```powershell
Select-String -Path "$game\BepInEx\LogOutput.log" -Pattern 'BD2 Preview Interactions|Native dating list'
Select-String -Path "$env:USERPROFILE\AppData\LocalLow\Gamfs\BrownDust II\Player.log" -Pattern '^Exception:|SetSpineInteraction|ResetAllInteractionPoints' -Context 0,3
```

- 启动应看到 `Loading [BD2 Preview Interactions 0.5.5]`、`Dating native hooks ready` 和 `Dating native-reward hooks ready`。进入列表时本机记录为 23 个可见、6 个补入，数量随账号和配置变化。
- 本地打包和安装不包含签名、推送或发布。


### 2026-12-17 约会场景 V3 动画缺失（游戏 2.41.12，插件 0.5.5）

**现场**　两个约会钩子均注册成功。Unity `Player.log` 在 `SetSpineInteraction` 初始化时报告缺少 `idle3_v3`，在 `ResetAllInteractionPoints` 重置时报告缺少 `idle1_v3`，两次均为 `ResourceVersion=V3`。

**命名来源**　根据本次资源核查，24 个 `Illust_dating*.prefab` 的 `GroupDefaultSpineMotionName` 均使用基础名（如 `idle1`、`idle2`、`idle3`）。`SpineInteractionActionController` 在运行时根据资源版本拼接 `_v3`。因此，仅搜索 Prefab 中的后缀无法判断骨骼是否支持 V3。

**官方骨骼核查**　只有以下 4 个角色的官方 `.skel` 含有 `_v3` 动画。

| 场景 | 角色与服装 | 官方 V3 动画 | 同时含有两项报错动画 |
| --- | --- | --- | --- |
| `illust_dating12` | 杰尼斯 · 神秘面纱兔女郎 | 51 项，含 `idle1_v3`、`idle2_v3`、`idle3_v3` | 是 |
| `illust_dating21` | 尤里 · 永远的吉祥物 | 35 项，含 `idle1_v3`、`idle2_v3`、`idle3_v3` | 是 |
| `illust_dating23_1` / `illust_dating23_2` | 卢班希亚 · Override Santa | 前者含 `idle1_v3`、`idle2_v3`，后者含 `mix*_v3` | 否，缺 `idle3_v3` |
| `illust_dating24_1` / `illust_dating24_2` | 艾瑞妮尔 · Shadow Bunny | 含 `mix*_v3`、`motion4_26_v3` | 否，无 `idle*_v3` |

**定位结论**　按同一场景先初始化、再重置的异常顺序，两项动画的交集将旧版 Mod 候选缩小到 **杰尼斯（dating12）或尤里（dating21）**。两者的官方骨骼本次均未更新，此前就包含这两项动画。现有日志无法区分具体是哪一个 Mod。修复与验证另行跟进。

## 构建与检查

本仓库维护插件源码和独立发布包。

```powershell
# 从仓库根目录构建约会插件发布包
.\scripts\package-plugin.ps1 -Plugin dating -GameRoot $env:BD2_GAME_ROOT
# 检查原生列表补入、筛选、顺序和账号列表保留
dotnet run --project plugins/BD2PreviewInteractions/tests/NativeDatingEntryTests/NativeDatingEntryTests.csproj -c Release
# 检查入口设置与旧配置迁移
dotnet build plugins/BD2PreviewInteractions/tests/DatingSettingsTests/DatingSettingsTests.csproj -c Release
```

插件目标为 .NET Standard 2.1。`.build-tools/csc.cmd` 在本机通过 dotnet 执行 Roslyn；其 SDK 路径随构建环境调整。不提交导出场景、音频、游戏资源或编译产物。
