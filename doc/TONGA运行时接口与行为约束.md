# TONGA 运行时接口与行为约束

当前版本：0.9.1（PR/开发版本，尚未发布为稳定版；最新稳定版 0.8.0）。本文只保留 Tonga-Pilot 与 TONGA 运行时对接所需的行为结论和开发约束，不记录过程细节、定位地址或历史材料。项目整体设计见 [整体设计与实现](整体设计与实现.md)。

## 1. 运行时组成与边界

- TONGA 启动器界面与 `Tonga.dll` 运行时是两个独立部分；Tonga-Pilot 替代的是启动器外壳，不替代 `Tonga.dll`。
- 运行仍依赖本机 BFV、`Tonga.dll`、Steam/EA 官方启动链和 TONGA 官方服务；启动器不包含可独立运行的服务器运行时。
- `Tonga.dll` 由启动器随发布包提供静态副本，启动器只读取、展示哈希并注入，不修改、替换或自动下载。
- 启动器与已注入的运行时通过本机控制连接通信；用户可见的功能入口必须在本地 RCON 认证成功后解锁。
- 启动器不依赖 TONGA 源码或符号文件，也不提供 Maxima、mods、Frosty 等启动分支。

## 2. 启动与 EAAC 时序

- 只有 BFV 尚未运行时，启动器才在启动前临时禁用 EAAC：将 `EAAntiCheat.GameServiceLauncher.exe` 改名为 `.exe.bak`。
- BFV 已在 EAAC 保护下运行时，提示用户先完全退出 BFV，不对运行中的游戏追做改名。
- 隐藏启动请求使用与 TONGA 一致的 `ShellExecuteA(open, bfv.exe, SW_HIDE, 空参数, 空工作目录)`，由 Steam/EA 官方链创建最终游戏窗口。
- 启动后每 200 ms 扫描所有 `bfv.exe`，等待 `Extension.Twinkle.Codec.dll` 后注入 `Tonga.dll`；注入失败每 500 ms 重试，等待流程不设置固定总超时。
- 注入成功、发现 `Tonga.dll` 已加载、找到已有控制 listener、取消等待、启动失败、返回启动页、断开 RCON 和关闭启动器时，都必须尝试恢复 EAAC。
- 原版启动器在连接成功后才允许主机和服务器浏览器入口；Tonga-Pilot 以本地 RCON 认证成功作为等价门禁，且把原版“开始 TONGA → 开始游戏”合并为“启动游戏”。
- 原版 EAAC 恢复入口包括返回欢迎页、返回服务器浏览器、返回主机页和退出；Tonga-Pilot 保持相同语义。
- 不自动重试认证失败；本地控制连接丢失会重新锁定功能页。

## 3. 本地控制协议约束

- 帧格式：4 字节小端长度前缀 + JSON 字节，长度包含末尾 NUL；回复兼容带或不带 NUL。
- 认证字段：`m_Password`，值为 `rcon_pass + "w1@f._KDSFXV"` 的 UTF-8 SHA-256 小写十六进制。
- 公开接口文档中的旧字段 `password` 不再作为实现依据；以当前实现和测试为准。
- 命令中所有标量值都是 JSON 字符串；布尔标志使用 `"0"` / `"1"`。
- 主机加入密码使用 `server` 命令的 `m_Password`，不是 `m_ServerPassword`。
- 运行时还存在 `lanclient` 命令（带 `m_IV` / `m_Key`）；当前启动器未使用。如需使用，应先确认字段语义和兼容版本。
- 本地控制端口优先使用配置中的显式端口；否则按最近日志的控制端口、`lanip` 末尾端口、BFV 唯一 LISTEN 端口的顺序发现。`rcon_port` 不作为本地控制端口。
- 认证后每 10 秒发送 keepalive；认证失败不自动重试。
- 认证首响应等待超时默认 10 秒，可在“设置与诊断”中配置为 1–60 秒；超时按连接失败处理，不自动重试。
- 运行时还会周期性主动推送 `clientstate`、`modlist`、`playerstats`、`switchteam` 等状态/事件消息（本机实测约每 2 秒一对 `clientstate`/`modlist`）。启动器不把这些重复推送当作命令回复逐条写入日志：同一摘要首次记录，之后每 60 秒最多记录一行并注明被抑制条数；控制台页面隐藏时不执行逐条 UI 追加。
- 协议字段、命令集合和 greeting 形态可能随 TONGA 版本变化；不要把固定地址、固定端口或固定消息形态当成跨版本契约。

## 4. 公共目录与外部服务

- 公共目录基址为 `https://api.marne.io/`，服务器列表接口为 `/v2/games/bfv/servers`，支持分页；房间详情按房间号查询。
- 运行时或官方工具还可能使用 `rendezvous.marne.io`、服务器身份文件和请求签名等机制；当前启动器只实现公共目录读取和本地控制，不实现私有会合、私有中继或请求签名。
- `tonga://<房间号>/<0 或 1>` 由启动器解析为房间链接；启动器不注册系统协议处理程序，也不读写 `HKCU\Software\Classes\tonga`。
- Longa/LongaLocal/Friends 等外部工具只作为兼容性背景：它们仍依赖 TONGA 官方会合或服务，不代表离线运行方式；启动器不复用其私有 TUN/路由代码。
- TongaFriends、Tonga-Bots、AllPages 等是独立工具或插件，不属于启动器运行时依赖，也不作为本项目的插件/Mod 部署机制。

## 5. 配置文件与数据约束

- `%APPDATA%\TONGA\Tonga.cfg`、`%APPDATA%\TONGA\logs\*-TONGA.log` 和 `%APPDATA%\TONGA\ServerSettings.txt` 属于 TONGA 运行时，位置固定，不随启动器数据目录迁移。
- `Tonga.cfg` 的 `preround` 沿用原版 `NO_PREROUND` 语义：`1` 表示禁用准备阶段，`0` 表示保留准备阶段。`server` / `updateserver` 的 `m_DisablePreRound` 直接使用该状态；原版切换运行中的准备阶段时会发送 `consolecmd` 的 `Game.DisablePreRound 1/0`。运行中切换的立即生效范围仍需在真实 BFV 中验证。
- 原版 TONGA 启动器的 `ticketcount` 与 `roundtime` 都使用 0–300% 的滑块；`ticketcount` 为 0 时界面显示 `UNLIMITED`，`roundtime` 为 0 时显示 `0 %`。本版按该范围提供滑块并改为整十吸附。
- 读取和写回 `Tonga.cfg` 时必须保留未知字段及其原 JSON 类型；只更新明确修改的键。
- 启动器自有 `settings.json` 和 `launcher.log` 默认位于启动器目录，目录不可写时回退 `%LOCALAPPDATA%\TongaPilot`。
- 首次启动可从旧 `%LOCALAPPDATA%\TongaLan` 导入缺失的启动器文件；不覆盖已有文件，不迁移 TONGA 运行时数据。
- 日志不得记录 RCON 密码、完整认证帧或完整 RCON JSON 负载。

## 6. 版本兼容与开发约束

- 运行时版本、公开目录结构、登录/会合状态和游戏版本都可能变化；协议相关的修改必须保留命令构建测试和 mock RCON 测试。
- 不要把历史定位地址、函数名、固定端口或内部标志位写入新代码；版本适配应通过显式字段、可配置路径和日志诊断完成。
- 地图轮换、服务器设置、管理命令等文本/字段格式需要真实主机确认；未验证前只能描述为“已实现命令发送”，不能写成“游戏内已验证”。
- 公共目录可能返回部分页或房间下线；列表实现必须保留分页、去重、部分失败提示和详情刷新。
- 局域网功能当前是同私有 IPv4 子网的实验性直连实现；不要把它扩展描述为离线、跨子网或完整 LAN 路由方案。真实双机验证仍属待验证项。
- 与官方运行时交互的功能，优先使用公开 API、本地 RCON 和明确的本机文件；不要通过注入修改运行时内部状态来实现启动器功能。
