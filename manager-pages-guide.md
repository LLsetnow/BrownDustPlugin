# 插件页面与皮肤映射的独立更新

两个项目默认以相邻目录检出。也可以把 BD2_PLUGIN_ROOT 设为插件仓库 plugins 目录的绝对路径。Manager 的 plugins.json 列出参与构建的插件。首次构建仍需插件源码，以生成离线回退页面。

## 维护与打包

- 各插件 manager/Page.vue 维护设置页，messages.json 维护六种语言，manifest.json 中的 pageVersion 单独递增。宿主接口见 BD2ModManager/src/plugins/pageRuntime.ts。新页面只能依赖现有接口。新功能需要新原生命令时，先更新宿主。
- 只增加皮肤时，在 BD2CostumeSkins/data/costume-skins-default.json 中补映射并提升 mappingVersion。新增来源默认选择原服装。先同步资源库，确保两端 ID 均存在且属于同一角色。当前增量合并不删除、不覆盖历史映射。
- 在 BD2ModManager 运行 npm run build:pages，产物位于 dist-pages。运行 node scripts/test-pages.mjs 使用一次性密钥检查页面加载、签名、版本升级和缓存回退。测试密钥不能用于正式发布。
- 正式发布前，使用项目批准的插件签名环境变量和 tauri signer sign --app-version <版本> <文件> 分别签署发生变更的 JSON。签名文件为同名 .json.sig。签名后的文件必须保持原始字节，不得改变换行。签名授权页面使用与 Manager 相同的程序权限，必须先审核模块及依赖。
- 经审核后将变更的 dating.json、skins.json 或 skin-mappings.json 和配套签名一起放入 BrownDustPlugin 主分支的 manager-pages/。旧客户端仍依赖旧的插件 ZIP 更新流程。回滚时用更高版本重新签署上一个可用内容。

## 运行与验收

自动更新沿用每个插件的设置。手动入口为「模组加载器 → 插件管理 → 检查更新」。同一按钮并行检查插件程序和页面数据。可用的页面与映射表会自动缓存，DLL 有新版时按钮变为「更新」，游戏运行时只检查 DLL，不安装。签名、插件身份或结构验证失败不会替换已验证的同类缓存。皮肤数据与页面是独立的包，可以分别成功。设置页重新打开时才加载新内容，避免中断编辑。缓存缺失或页面资源加载失败时使用内置页面。新页面版本必须高于 Manager 内置页面版本。

上线后用旧版 Manager 构建验证更新前后的页面、计数、六种语言、保存和重开。检查无网络、错误签名和旧版本回放。约会对象仍来自运行时角色资源目录。新的 DLL 类型、新的宿主能力及离线回退快照仍需要更新 Manager。
