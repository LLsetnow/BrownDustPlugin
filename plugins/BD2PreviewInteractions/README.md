# BD2 Preview Interactions

BD2ModManager 的约会互动插件 0.5.4，包含 BrownDust2 2.40.16 的原生约会奖励钩子映射。插件只管理游戏的官方原生约会入口；P 本地预览入口已移除。

## 在游戏中使用

- 官方原生入口按设置更新游戏左侧的约会列表，开启的场景会补入对应的官方入口。头像、选角、互动和章节检查由游戏处理。
- 账号已有入口继续使用游戏自己的奖励流程；插件添加的本地原生列表项不会发放账号奖励。
- 关闭管理总开关或某个原生入口后，重新进入约会界面生效。没有可用的约会入口时，游戏会提示并返回。

设置保存在游戏的 `BepInEx/plugins/BD2PreviewInteractions/settings.json`。旧配置中的 `pEntriesEnabled` 和场景预览数据仅为兼容读取而保留，不会创建 P 入口或本地预览。旧版 cfg 的 `UseNativeDatingEntries` 用于读取 schema v1 配置迁移。

## 在约会互动页面配置模组

Manager 在每张角色卡片上提供「配置模组」，直接打开与「角色」页面共用的完整配置窗口，并默认选中「约会」标签。模组选择保存到当前配置文件，与「模组」页面共用状态；应用更改后由游戏官方约会入口读取已启用的模组。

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
