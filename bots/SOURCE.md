# 随附 Bot 插件与更新来源

用户可从 [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) 的 `main` 分支获取源码。随附纯上游基线最初对应提交 `01304ca2a5b014244a95e9f971097a87c18716ac`，保存在 `Tonga-Bots-base`。运行时更新后，`upstream-base.json` 同时记录可验证的上游提交号和纯上游源码 SHA-256 快照；无法解析提交号的分支回退只记录快照，不虚构提交。

随附的运行版本以 MarneBF 上游为基础，并保留了 [mkswel/Tonga-Bots-pro](https://github.com/mkswel/Tonga-Bots-pro) `Instruction-1` 提交 `ab8de01d07cd054d330bb85316d1d97054161798` 的 Bot 决策改动和本项目集成。两个仓库有共同历史，合并源码时对战斗交火与掩体两处重叠改动进行了手工组合，并运行所有随附 Lua 离线测试。

启动器集成新增 `Server/LauncherBridge.lua`，并由 `Server/init.lua` 安装。它只经 TONGA 当前插件的本机 `data` 目录读写请求，不新增监听端口。桥接支持行为参数读取与应用、按数量和阵营增减 Bot，并兼容旧版查询名单和按 ID 移除。Bot 行为修改沿用 `Commands.SaveBehavior()` 写入插件自身设置。

1.3.0 集成修复新增 `Server/Combat/Pressure.lua`，使进攻、交火欲望和交火距离参与可见敌人前的实际步兵接近决策，并复用现有异步导航。同步修正停止命令、空降守方倒地等待、常规小队部署概率和降低载具意愿后的步行取车取消，补充真实模块的离线决策测试。纯上游 `Tonga-Bots-base` 与上游身份保持原样，这些改动属于本项目集成层。

启动页显示本机安装清单中的上游提交和远端最新提交，打开时自动检查，也可手动检查。缺少清单的旧版随附安装若源码与本仓库随附插件一致，会推断显示随附 `upstream-base.json` 中的提交；配置、data、测试、清单和换行差异不参与比较，且不修改游戏目录。“设置与诊断”的人机仓库默认为本仓库，可替换为其他 GitHub/CNB HTTPS 仓库（固定 `main`）；官方默认来源保留 CNB 镜像，自定义仓库只使用填写的来源。联网更新通过配置仓库的 Git 引用发现解析 `main` 提交，再下载该提交对应的不可变归档；不请求 GitHub REST API。下载时报告真实字节进度，随后校验 ZIP 路径与插件结构，按纯上游文件内容计算 SHA-256 快照，再与纯上游基线、当前集成源码做三方合并。冲突时保留原文件。成功后将集成版部署至游戏实例，写入包含提交和快照的 `TongaPilot-install.json`，保留既有 `Shared/Config.lua`、`data` 和 modlist 中的其他项目。安装/更新确认框可随时选择“使用随附版”，直接部署启动器随附的集成插件，不联网但可能落后于最新提交；已是最新时仍可进入确认框重装或修复。无法读取提交号时仍可下载分支归档，但安装身份不含提交。纯上游目录 `Tonga-Bots-base` 是三方合并必需基线，发布物必须与 `Tonga-Bots` 一同携带；`upstream-base.json` 的快照哈希不能代替基线文件。卸载需要完全退出游戏并确认：活动插件目录和原始 modlist 移入 `.Tonga-Bots-backups`，`modlist.txt` 中的全部 `Tonga-Bots` 行被移除，其他条目与注释保持不变。

**许可说明**：本仓库及其 **[GNU GPL v3.0](LICENSE)** 许可不自动授予 Bot 插件源码许可。检查时 MarneBF/Tonga-Bots 与 mkswel/Tonga-Bots-pro 均未提供独立 LICENSE 文件。

`scripts/vendor-bots.py` 是早期开发辅助脚本，直接复制源码会覆盖桥接集成，不应用于升级。运行时更新逻辑由 `BotPluginRepository`、`BotPluginUpdater` 和 `BotPluginInstaller` 实现，随附版部署与联网方式共用安装、备份、配置保留和身份清单校验；仓库地址解析、提交发现、固定提交下载、下载进度、分支回退、安装身份清单、合并算法、归档穿越、卸载备份、modlist 清理和保留行为桥接均纳入 Core 离线测试。
