# 随附 Bot 插件与上游来源

纯上游基线 `Tonga-Bots-base` 对应 [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) 的 `main` 提交 `01304ca2a5b014244a95e9f971097a87c18716ac`。`upstream-base.json` 记录提交与源码 SHA-256 快照。基线保留上游插件文件，排除 Git/GitHub 仓库管理文件，换行格式不参与上游一致性比较。

## 随附集成范围

运行目录 `Tonga-Bots` 在纯上游基线上增加行为参数、`!bots behavior` 指令、启动器滑块与本机文件桥接，以及房间新增/移除 Bot 的调用适配。16 项倾向默认 50，对应中性调节量 0，距离及时间倍数默认 1，人数增量默认 0。4 项原有配置保留各自单位和模式覆盖规则。

寻路器 `Server/Movement/Navigator.lua` 和感知模块 `Server/Combat/Perception.lua` 保持上游源码。战斗、旗点分配、占领保持、部署与自动补员沿用原流程。参数只作用于既有决策的阈值、概率、距离、人数及等待时间。当前集成不增加普通步兵主动接敌、共享热点追逐、敌后规划、额外寻路恢复、固定占领超时或最终停止输入策略。

小队部署保留上游前线压力对基础概率的提高。空降守方保留固定 25 秒倒地等待，最终决战保留不主动放弃。手动增减覆盖本局自动人数目标。新增复用原有队列，移除复用原有单个 Bot 删除逻辑，再按当前有效 Bot、已加载真人及待加入名额重设两队维持目标，取消未完成的开局填充。原有真人腾位和按新目标补员继续运行，换图后恢复配置中的自动人数。

`Server/LauncherBridge.lua` 由 `Server/init.lua` 安装，只使用当前插件的本机 `data` 目录，不增加监听端口。桥接负责参数回读、验证、保存与上述数量接口调用。参数写入沿用 `Commands.SaveBehavior()`。完整参数及交互边界见 [Bot 行为控制](../docs/Bot行为控制.md)。

## 更新与安装

启动页显示本机和远端上游提交，自动检查并支持手动检查。设置中的仓库默认指向 MarneBF/Tonga-Bots，也可填写 GitHub/CNB HTTPS 仓库的 `main`。更新通过 Git 引用发现提交，再下载固定提交归档，报告下载进度、校验归档路径和插件结构，计算纯源码快照并与基线及当前集成做三方合并。冲突时保留原文件。成功后部署集成版并记录提交与快照，保留既有 `Shared/Config.lua`、`data` 和其他 modlist 条目。

“使用随附版”直接部署启动器附带源码，不联网。发布物必须同时携带 `Tonga-Bots` 与 `Tonga-Bots-base`，快照哈希不能代替基线目录。缺少身份清单的旧安装只有在源码与随附版匹配时才推断随附提交，比较忽略配置、data、测试、清单及换行差异，不写游戏目录。卸载在退出游戏并确认后备份插件与原始 modlist，移除全部 `Tonga-Bots` 登记，保留其他条目。

直接覆盖上游源码的旧开发脚本已经删除。运行时更新由 `BotPluginRepository`、`BotPluginUpdater` 和 `BotPluginInstaller` 实现。剩余 Lua 编译、行为与交付检查脚本只读核对源码，不生成或重写上游算法。

## 许可说明

本仓库的 [GNU GPL v3.0](LICENSE) 不自动授予 Bot 插件源码许可。检查时 MarneBF/Tonga-Bots 未提供独立 LICENSE 文件。
