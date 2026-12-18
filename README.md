# BrownDustPlugin

Brown Dust 2 的三个配套插件在此独立维护和发布。[BD2ModManager](https://github.com/LLsetnow/BD2ModManager) 可直接从本仓库安装这些插件。独立预览器继续由 [BD2ModPreview](https://github.com/LLsetnow/BD2ModPreview) 发布。

| 插件 | 用途 | 发布标签 |
| --- | --- | --- |
| [BrownDustX](plugins/BrownDustX/README.md) | BepInEx 模组加载插件及 PC 客户端适配 | `v<版本>` |
| [BD2PreviewInteractions](plugins/BD2PreviewInteractions/README.md) | 约会场景与互动 | `dating-v<版本>` |
| [BD2CostumeSkins](plugins/BD2CostumeSkins/README.md) | 服装皮肤映射 | `skins-v<版本>` |

[BD2DailyHelper](plugins/BD2DailyHelper/README.md) 是实验性源码候选，尚未发布，也未加入 ModManager 安装清单。

## 本地构建与发布

BrownDustX 使用 `plugins/BrownDustX/scripts/package.ps1`，继续发布 `BrownDustX-<版本>.zip`，并把该 Release 标记为仓库的 Latest。约会和皮肤插件各自发布，通过 `--latest=false` 保留 BrownDustX 的 Latest 入口。

约会或皮肤发布时，在 `plugin-versions.json`、对应项目的 `Version` 和 BepInEx 插件版本声明中更新版本。用带 BepInEx 引用的本地游戏目录构建。

```powershell
.\scripts\package-plugin.ps1 -Plugin dating -GameRoot 'F:\Neowiz\Browndust2\Browndust2_10000001'
.\scripts\package-plugin.ps1 -Plugin skins -GameRoot 'F:\Neowiz\Browndust2\Browndust2_10000001'
```

用与 [plugin-signing.pub](plugin-signing.pub) 匹配的 Tauri 签名密钥运行 `tauri signer sign --app-version <版本> <插件 ZIP>`。通过签名环境变量提供密钥和密码。上传 ZIP 与其 `.sig` 到对应标签的 Release。Manager 按 `plugin-versions.json` 确定对应下载，检查 ZIP 的签名和包内版本。准备好的 Release 应在版本清单通过 PR 合入 `main` 后可供下载。

皮肤包携带 `costume-skins-default.json`。插件将同一文件嵌入 DLL，Manager 用发布包的副本更新固定映射，玩家的启停和选择保存在游戏安装中的 `settings.json`。约会场景和音频继续随 [Brown-Dust-2-Asset](https://github.com/LLsetnow/Brown-Dust-2-Asset) 更新。

构建、验收和发布全部在本地进行。源码和版本清单通过 PR 合并到 `main`。
