# 本地服装皮肤

`BD2CostumeSkins` 是 由 BD2ModManager 管理的 BepInEx 插件。映射清单由本仓库的 `data/costume-skins-default.json` 固定维护（当前包含 21 条映射，含新增的 `004001 → 004091` 启蒙信使），管理器启动、同步或加载皮肤页时会自动同步到游戏配置，同时保留用户的总开关、单项启停及已选皮肤。

- 游戏角色页面选中来源服装后，小人上方显示原生 **Skin** 按钮。每次点击按「原版、已启用的目标皮肤」顺序循环，并保存选择。
- ModManager 的 **皮肤映射** 页面支持总开关、单项启停和切换皮肤，不再提供自由增删或改名映射。角色详情中也有入口。安装 BepInEx 后，管理器会在启动或游戏关闭时检查已安装插件的更新并同步固定映射清单。
- 启停和皮肤选择立即自动保存。修改按顺序提交到最新配置，仅更新本次操作，保留游戏内刚更改的其他皮肤选择；失败时显示错误并恢复已保存状态。
- 每条映射另有 `animationEnabled`（默认 `true`）控制**大厅技能动画映射**。在游戏「主界面编辑 → 过场动画特效（CostumeMovie）」里，启用时会把该普通服装条目的设计 ID 换成目标皮肤，使预览、保存到大厅和之后的主界面播放使用目标皮肤的技能动画。它不依赖游戏内 Skin 按钮的 `selectedSkins` 选择；但要顶层的 `enabled` 和该映射的 `enabled` 都为 `true`。关闭后该条恢复原服装技能动画。
- 页面顶部总开关控制全部本地映射；关闭后沿用游戏原有外观，保留单项启停和选择。保存后自动刷新，重新开启即可恢复。
- 配置为 `BepInEx/plugins/BD2CostumeSkins/settings.json`，管理器另外保存一份到应用数据目录 `costume-skins.json`。游戏每秒检测配置变化，打开的角色页会刷新。
- 内置映射仅允许同一角色，目标不能同时作为其他映射的来源，避免循环和重复映射。

账号已拥有映射目标或正在穿戴官方皮肤时，该服装的外观、Skin 按钮与技能预览交由游戏原生处理，即使映射仍开启。插件不改写已有的本地选择。原生按钮操作沿用游戏自身的保存流程。

## 资源与接入

游戏已有独立于服装数值的 `CostumeDesignId`。插件覆盖该计算结果，让原生资源加载流程按目标设计 ID 选择立绘、`CostumeDesignConceptInfoTable` 背景、SD 模型及演出资源。`001297` 的素材已存在于本地素材库及游戏 Addressables 资源索引，无需重新打包图片。

角色页的技能预览回调额外直接读取 `Id` / `DesignId`，因此只对该回调中的两处读取转为计算后的设计 ID。补丁按签名发现资源查询和回调，并校验两处指令；无法兼容时撤销本插件全部补丁。

`CostumeDBInfo.Id`、`DesignId` 及其他 protobuf 字段不被修改。Skin 点击拦截原生皮肤设置请求，只写本地配置。没有启用映射的服装沿用原生流程；目标设计缺失时保留原生设计并提示错误。

大厅「过场动画特效」的列表由 `LobbySettingUI` 用普通服装的 `CostumeDBInfo.Id`（而不是上面改写的 `CostumeDesignId`）构造。插件同时 postfix `LobbySettingUI.Init` 和该列表构建方法：仅遍历 `CostumeMovie` 列表，把 `ObjCode == Costume`、槽位枚举为 `Movie` 的条目的设计 ID 置换为 `SkinSettings.ResolveLobbyAnimationTarget(source)` 的返回值。列表后续的选中、预览、保存、播放继续走游戏原代码；日志会输出 `Lobby skill animation 001207 -> 001297` 这类行。2.41.13 的混淆字段按类型/枚举动态发现，设计 ID 字段名同时兼容 2.40 和 2.41 的拼写。

BrownDustX 继续按最终目标资源名匹配模组。因此 `001297` 的已启用模组可以作用于该皮肤，`001207` 的资源替换不会被复制到目标 ID。

## 构建与验证

仓库根目录的 `scripts/package-plugin.ps1 -Plugin skins -GameRoot <路径>` 生成独立发布包及其映射清单。`GameRoot` 可通过 `BD2_GAME_ROOT` 覆盖。当前目标为 Unity Mono / BepInEx 5，.NET Standard 2.1。

`tests/SkinTests.csproj` 验证切换循环、停用、原版回退及无效映射，以及 `animationEnabled` 的默认/开关行为和 21 条内置映射（共 52 项）。在独立 PC 2.41.13 上已做基础验证：成功进入大厅「过场动画特效」后日志记录 21 条 `Lobby skill animation A -> B`。选中、预览、保存到大厅以及来回切换仍需按发布内容人工复测；管理器侧的开关 UI 在配套改动里。
