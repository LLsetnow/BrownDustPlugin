# BrownDustX

Brown Dust 2（棕色尘埃 2）PC 客户端的 BepInEx 模组加载插件分发与版本适配仓库。

- 本地适配版本：`2.41.13.1`（对应官方独立 PC 客户端 `BrownDust2_10000002` / 游戏版本 `2.41.13`）
- 配套管理工具：[BD2ModManager](https://github.com/LLsetnow/BD2ModManager)
- 相关工具总览：[neowiz](https://github.com/LLsetnow/neowiz)

## 目录结构

```text
BrownDustX/
├── BepInEx/
│   └── plugins/
│       └── BrownDustX/
│           ├── lynesth.bd2.browndustx.dll
│           ├── K4os.Compression.LZ4.dll
│           ├── version.txt
│           ├── resources/
│           └── volumes/
├── docs/
│   ├── game-update-guide.md
│   ├── port-map-2.40.15.txt
│   └── port-map-2.40.16.txt
├── scripts/
│   └── package.ps1
└── tools/
    └── Port.cs
```

## 安装方式

### 方式一：通过 BD2ModManager 从 GitHub 一键安装（推荐）

1. 打开 **BD2ModManager**，进入左侧「模组加载器（Mod Loader）」页面。
2. 先安装 **BepInEx**。
3. 在 **BrownDustX** 一行点击「从 GitHub 安装（Install from GitHub）」，选择推荐版本即可自动下载并安装。

### 方式二：手动下载压缩包安装

1. 从本仓库 [Releases](https://github.com/LLsetnow/BrownDustPlugin/releases) 下载对应版本的 `BrownDustX-<version>.zip`。
2. 直接拖入 BD2ModManager 的「模组加载器」页面，或将压缩包内的 `BepInEx` 目录解压到游戏根目录（包含 `BrownDust II.exe` 的目录）。

## 本地打包发布包

在 `plugins/BrownDustX` 目录（或从仓库根目录指定 `plugins/BrownDustX/scripts/package.ps1`）执行：

```powershell
powershell -ExecutionPolicy Bypass -File plugins/BrownDustX/scripts/package.ps1
```

脚本会读取 `plugins/BrownDustX/BepInEx/plugins/BrownDustX/version.txt`，并在 `plugins/BrownDustX/dist/` 下生成 `BrownDustX-<version>.zip`（使用正斜杠路径并包含显式 `BepInEx/plugins/BrownDustX/resources/` 目录项，兼容 BD2ModManager 自动校验与安装；统一归档发版时可同步至仓库根目录 `dist/`）。

本地迁移、安装和回退请先看[维护指南](docs/game-update-guide.md)开头的 2.41.13 复跑步骤。当前本地版不含大厅装饰上限和 SlapSlapPop 补丁。

每次游戏版本更新后的完整流程——包含基线备份、类型映射与 `Port.cs` 迁移、旧 `Assembly-CSharp.dll` 丢失时的应急基线还原、Windows PE `FileVersion` 同步、实测日志核验、`2.40.15` / `2.40.16` 适配记录与 GitHub Release 发布步骤——见 [游戏版本更新后的 BrownDustX 维护与发布指南](docs/game-update-guide.md)。

## 致谢与说明

- 本仓库为 BrownDustX 的 PC 客户端版本适配与打包分发镜像，原始插件作者为 lynesth 及 BrownDustX 社区。
- 模组与社区交流可前往 BrownDustX Discord：[https://discord.gg/B3Aqz6tDG2](https://discord.gg/B3Aqz6tDG2)。
