# 随附 Bot 插件与上游来源

纯上游基线 `Tonga-Bots-base` 对应 [MarneBF/Tonga-Bots](https://github.com/MarneBF/Tonga-Bots) 的 `main` 提交 `01304ca2a5b014244a95e9f971097a87c18716ac`。`upstream-base.json` 记录提交与源码 SHA-256 快照。基线保留上游插件文件，排除 Git/GitHub 仓库管理文件，换行格式不参与上游一致性比较。

## 随附集成范围

运行目录 `Tonga-Bots` 在纯上游基线上增加行为参数、`!bots behavior` 指令、启动器滑块与本机文件桥接，以及房间新增/移除 Bot 的调用适配。16 项倾向默认 50，对应中性调节量 0，距离及时间倍数默认 1，人数增量默认 0。4 项原有配置保留各自单位和模式覆盖规则。

寻路器 `Server/Movement/Navigator.lua` 和感知模块 `Server/Combat/Perception.lua` 保持上游源码。战斗、旗点分配、占领保持、部署与自动补员沿用原流程。参数只作用于既有决策的阈值、概率、距离、人数及等待时间。当前集成不增加普通步兵主动接敌、共享热点追逐、敌后规划、额外寻路恢复、固定占领超时或最终停止输入策略。

小队部署保留上游前线压力对基础概率的提高。空降守方保留固定 25 秒倒地等待，最终决战保留不主动放弃。手动增减覆盖本局自动人数目标。新增复用原有队列，移除复用原有单个 Bot 删除逻辑，再按当前有效 Bot、已加载真人及待加入名额重设两队维持目标，取消未完成的开局填充。原有真人腾位和按新目标补员继续运行，换图后恢复配置中的自动人数。

`Server/LauncherBridge.lua` 由 `Server/init.lua` 安装，只使用当前插件的本机 `data` 目录，不增加监听端口。桥接负责参数回读、验证、保存与上述数量接口调用。参数写入沿用 `Commands.SaveBehavior()`。新版启动器每次启动后通过本机会话标记恢复全部 20 项上游默认值并清除两队覆盖，同次启动期间的已应用调整跨对局和插件重载保留。该流程不改变其他配置及 Bot 人数目标。完整参数及交互边界见 [Bot 行为控制](../docs/Bot行为控制.md)。

## 更新与安装

启动页 BOT PLUGIN 的“基线”与“检查更新”面向启动器目录 `bots/Tonga-Bots-base`，检查仓库、`main` 提交和本地源码快照，与游戏中是否安装插件独立。

- 联网安装/更新先检查本地基线，未达到远端最新提交或本地快照不完整时下载固定提交归档并更新纯上游目录，再生成集成版并安装到游戏实例 `plugins/Tonga-Bots`。最新且快照完整时跳过下载。提交发现失败时中止。
- “使用随附版”跳过联网检查，直接从本地完整基线生成集成版，再安装。
- 生成只使用 [BotPluginAdapter](../src/TongaPilot.Core/BotPluginAdapter.cs) 与嵌入式 [adaptation.json](../src/TongaPilot.Core/BotIntegration/adaptation.json)、`Behavior.lua`、`LauncherBridge.lua`。固定定义包含三类功能，旧 `Tonga-Bots` 中的额外 AI 代码不会被合并保留。29 个原有 Lua 文件接受 155 处唯一上下文编辑，2 个新模块处理行为参数和本机桥接，其他上游源码及 README 保持原样。
- 适配不兼容时保留旧集成版和已安装插件，已经刷新的纯上游基线继续保留。生成源码通过 `TongaPilot-source.json` 记录并校验自身身份，避免把新基线提交误记到旧集成版。
- 安装保留既有 `Shared/Config.lua`、`data` 和其他 modlist 条目，备份旧插件及清单。卸载仍需退出游戏并确认，备份后移除插件登记。

发布物包含基线与生成版，元数据快照将文本 CRLF/LF 统一为 LF 计算，避免 Git 换行设置影响完整性比较。直接覆盖上游算法的旧开发脚本和运行时三方合并已经移除。Lua 核对与模拟测试位于 `tests/TongaBots`，检查入口为 `scripts/check-bots.py`，均不重写上游算法。随附生成版可通过离线测试运行器的 `--generate-bot-bundle` 入口重新生成。

## 许可说明

本仓库的 [GNU GPL v3.0](LICENSE) 不自动授予 Bot 插件源码许可。检查时 MarneBF/Tonga-Bots 未提供独立 LICENSE 文件。
