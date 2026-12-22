# 随附 Bot 插件与更新来源

用户可从 [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) 的 `main` 分支获取源码。随附纯上游基线最初对应提交 `01304ca2a5b014244a95e9f971097a87c18716ac`，保存在 `Tonga-Bots-base`。运行时更新后，`upstream-base.json` 使用源码 SHA-256 快照标识记录基线。

随附的运行版本以 MarneBF 上游为基础，并保留了 [mkswel/Tonga-Bots-pro](https://github.com/mkswel/Tonga-Bots-pro) `Instruction-1` 提交 `ab8de01d07cd054d330bb85316d1d97054161798` 的 Bot 决策改动和本项目集成。两个仓库有共同历史，合并源码时对战斗交火与掩体两处重叠改动进行了手工组合，并运行所有随附 Lua 离线测试。

启动器集成新增 `Server/LauncherBridge.lua`，并由 `Server/init.lua` 安装。它只经 TONGA 当前插件的本机 `data` 目录读写请求，不新增监听端口。桥接支持行为参数读取与应用、按数量和阵营增减 Bot，并兼容旧版查询名单和按 ID 移除。Bot 行为修改沿用 `Commands.SaveBehavior()` 写入插件自身设置。

启动页的“安装或更新人机插件”依次尝试 GitHub `main.zip` 和 CNB 镜像 ZIP，不请求 GitHub REST API。它检查 ZIP 路径与插件结构，按纯上游文件内容计算 SHA-256 快照，再与纯上游基线、当前集成源码做三方合并。冲突时保留原文件。成功后将集成版部署至游戏实例，保留既有 `Shared/Config.lua`、`data` 和 modlist 中的其他项目。

**许可说明**：本仓库及其 MIT 许可不自动授予 Bot 插件源码许可。检查时 MarneBF/Tonga-Bots 与 mkswel/Tonga-Bots-pro 均未提供独立 LICENSE 文件。源码在界面和文档中保留来源与提交号，公开分发仍需上游授权确认。

`scripts/vendor-bots.py` 是早期开发辅助脚本，直接复制源码会覆盖桥接集成，不应用于升级。运行时更新逻辑由 `BotPluginUpdater` 实现，合并算法、模拟 GitHub 下载、归档穿越和保留行为桥接均纳入 Core 离线测试。
