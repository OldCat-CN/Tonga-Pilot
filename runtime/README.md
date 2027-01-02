# Tonga-Pilot 随附运行时

本目录保存随已发布启动器一同分发的 TONGA 静态运行时文件。

| 文件 | 大小 | SHA-256 |
| --- | --- | --- |
| `Tonga.dll` | 9,452,032 字节 | `33667F7693F0064DF1E92E738039AA10475A362AD641B31F97921F86FDA6FB19` |

1.3.17 使用 [build_host_rules.py](../tools/TongaLanPatch/build_host_rules.py) 在规则锁运行时上生成。当前输入的规则锁阶段输出为 9,438,208 字节，SHA-256 为 `4FFB57F3313B1C42D898FDFA0C1EA99A4631149A2B62703680EE81DC35D52F7F`。规则请求使用 TONGA 原有字符串标量格式，避免原生 JSON `false` 分支导致进程退出。普通房主的设置随开房请求送达，在服务器原生设置首次导出和刷新导出前应用，并保留原有初始化绑定、接收和刷新绑定。回读直接输出 49 个独立节点，包含两个运输节点与两个配备总项，手榴弹只出现一次。缺失值不被当成已禁用。第四阶段为本机 TONGA 会话补齐原生禁用界面的状态输入，保留名单的 LockedByRules 输出。步兵请求保留禁用品供服务器拒绝，载具和乘员继续单独过滤无关步兵禁用品。规则库未收录的 `UnlockAssetBase` 解锁资产不产生规则禁用，已收录资产保留原生结果；启动器管理的 MOD 会话不再启用原生 `Custom_Game_Lock_Logic` 界面门控，原版会话保持门控开启，规则继续由名单钩子和服务器校验执行；管理员身份、服务器校验和库存不变，具体边界见 [装备禁用与部署修复](../docs/装备禁用与部署修复.md)。

- 来源由 [BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit) 的 `Tonga-Admin-V9` 基线开始，大小为 9,426,944 字节，SHA-256 为 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`。依次叠加本仓库 LAN 补丁、`build_talent_reset.py` 专长目标修复、`build_gamesettings_runtime.py` GameSettings 写入与回读、`build_restrictions_runtime.py` 部署限制修复、`build_host_rules.py` 房主规则接入、`build_roster_runtime.py` 玩家队伍同步、`build_factions_runtime.py` 运行时阵营读取和 `build_vehicle_appearance.py` 载具自定义修复。
- 第六阶段通过 [build_roster_runtime.py](../tools/TongaLanPatch/build_roster_runtime.py) 在最终运行时上增加玩家队伍同步：`playerstats` 的三条发送路径中，原本不继续发送 `switchteam` 的两条会在统计消息后补发同一玩家的当前队伍，并使用现有 `switchteam` 格式；补发路径不会再次调用游戏原生的换边函数。运行时大小变为 9,444,864 字节。
- 2026 年 12 月增加运行时阵营读取：通过 [build_factions_runtime.py](../tools/TongaLanPatch/build_factions_runtime.py) 在服务端脚本管理器就绪后安装只读 Luau 辅助脚本，在 `Level:Loaded` 时读取 `LevelData.LevelDescription` 中的 `VeniceGameplayLevelDescriptionComponent.DefaultTeam1Faction/DefaultTeam2Faction`，并通过 `clientstate` 的可选整数字段 `m_Team1Faction`、`m_Team2Faction` 提供当前关卡的阵营 ID；只有缓存关卡与当前 `m_Level` 一致时才发送，未识别或未提供时启动器回退为中性队伍编号。运行时大小变为 9,447,424 字节。
- 补丁内容：新增 `.tglan` 代码节，在 host/client 网络线程入口读取 `%APPDATA%\TONGA\lan-mode.bin`，写入会话密钥/IV 与合成服务器 ID，并跳过 TONGA Rendezvous；未知、过期或不匹配的会话文件会让运行时原样调用原始线程。GameSettings 钩子把 `GameSettings.<SettingName>` 行写入 BFV 的 GameSettings 树，并在 `mainsettings` 的 `official/{classes,gadgets,other,rules,vehicles,weapons}` 分类中读取其历史 47 项聚合分类，其他行交回原路径。第五阶段将最终分类回读取代为 49 个独立节点。构建和验证命令见 `tools/TongaLanPatch/README.md`。
- 0.25.3 从游戏的专长重置请求取得本次装备，避免使用上一件装备的预览缓存。1.2.7 起接入 GameSettings 树写入，1.2.9 起接入 `mainsettings` 回读，1.2.11 起按官方分类回读全部官方设置；LAN 入口、局域网会话格式和配装存档格式不变。构建与测试说明见 [构建说明](../tools/TongaLanPatch/README.md)。
- 第八阶段使用 [build_vehicle_appearance.py](../tools/TongaLanPatch/build_vehicle_appearance.py) 校验阵营读取版本（SHA-256 `47E2FA3072F073282F790955093FFEE15BC7BFD3CD3C4D21EE29A9D4EF7173DE`），再接入载具外观列表的失败回退和独立的本地保存。新存档位于 `%LOCALAPPDATA%\TongaPilot\VehicleAppearance-A.bin`、`VehicleAppearance-B.bin`。两次构建结果逐字节相同，载具自定义的 15 项离线回归通过，详见[构建与回放说明](../tools/TongaLanPatch/README.md#载具自定义)。
- 第九阶段使用 [build_loadout_storage.py](../tools/TongaLanPatch/build_loadout_storage.py) 校验载具自定义版本（9,450,496 字节，SHA-256 `0C373573DF26E0C1CE7C6C29EED0AB9B89AA89E449AC1E36A585D2838FB8B919`）。[士兵配装](../tools/TongaLanPatch/README.md#士兵配装存档迁移)改在 `%LOCALAPPDATA%\TongaPilot` 读写 `LoadoutV6-A.bin` 和 `LoadoutV6-B.bin`。仅当两者均缺失时才从旧目录只读导入有效存档，格式不变。两次构建逐字节一致，配装与载具外观共 24 项离线回归通过。
- 第十阶段使用 [build_auto_offline.py](../tools/TongaLanPatch/build_auto_offline.py) 在验证过的配装存档迁移版本（9,451,520 字节，SHA-256 `524187A2ABF41A0BFDA817D44F4939DF1B686A7D5012174F145DF7B0CE5B7DD3`）上追加启动后自动离线握手。RCON `keepalive` 请求带有字符串字段 `m_TPAutoOffline="1"` 时，运行时调用原有开房/进房路径使用的切离线函数；没有该字段的普通 `keepalive` 和其他命令保持原行为。运行时包含标记 `TongaPilot-AutoOffline-v1`；启动器不提供关闭选项，启动或连接前先校验所选 `Tonga.dll` 包含该标记，不支持时拒绝继续，连接成功后等待游戏进入主菜单并发送一次标记。输出大小为 9,452,032 字节，SHA-256 为 `33667F7693F0064DF1E92E738039AA10475A362AD641B31F97921F86FDA6FB19`；离线逻辑测试通过，启动器侧运行时门禁、握手与前端关卡识别由离线测试覆盖。
- 当前随附运行时已在第四阶段加入规则库覆盖豁免：游戏原生限制数据库未收录的 `UnlockAssetBase` 解锁资产（涵盖使用标准解锁类型的新增武器、配备和载具解锁）不再被默认判为规则禁用，已收录资产保持原生结果。载具 kit 的陆地/空中规则与载具外观列表、保存和恢复路径不按原版 GUID 白名单过滤，本轮核查未发现皮肤类资产经过 49 项装备规则；具体边界见 [装备禁用与部署修复](../docs/装备禁用与部署修复.md)。
- 启动器优先使用用户手动指定的路径，默认加载随附副本（lite 为 `runtime\Tonga.dll`，full 为根目录的 `Tonga.dll`），缺失时回退到 `%APPDATA%\TONGA\Tonga.dll`。在线模式下未提供有效 `lan-mode.bin` 时，运行时仍走原版 Rendezvous 流程。
- 普通启动/运行不修改、不替换此文件。构建、测试入口、发布和 CI 会对照 `scripts/common.ps1` 中固定记录的大小与 SHA-256 校验它；普通改动不得手工替换该文件。确需更新仓库中的 `Tonga.dll` 时，必须使用可复现的补丁构建，在同一个明确说明来源和验证结果的改动中替换本目录文件，并同步更新 `scripts/common.ps1`、本文件、`AGENTS.md` 及相关设计文档中的哈希记录。用户机器上的启动器自动更新只替换安装目录中随附的副本，前提是 BFV 未运行且完整发布包、清单哈希和暂存文件均通过校验；该流程不得替换用户显式选择、`%APPDATA%\TONGA` 或 BFV 游戏目录中的运行时文件，也不改变本目录文件的构建与校验规则。
- `Tonga.cfg`、`ServerSettings.txt`、`lan-mode.bin`、`logs`、`api-identity.pem` 等运行时状态仍由 TONGA 运行时或启动器在 `%APPDATA%\TONGA` 读写，不放在本目录。`Profiles` 中的旧版士兵配装保留原样。`lan-mode.bin` 由启动器按 LAN 操作写入，15 分钟后过期，启动器不会自动改写其他运行时文件。
- `Tonga.dll` 是 TONGA 的第三方运行时文件，本项目的 LAN/专长/GameSettings 补丁以仓库源码形式提供，但不改变原运行时及其上游组件的许可和条款。再分发或修改前请确认已获得项目方的许可；本项目的启动器源码许可不自动覆盖它。

## Frosty MOD 运行时

`runtime\Frosty` 来自 Frosty Toolsuite `1.0.6.3`，用于把启动器导入的 `.fbmod` 安装为 BFV 可读取的 `ModData`。其中 `FrostyModSupport.dll`（108,032 字节，SHA-256 `E0C75BFAA985471D46F4F9AF98665DD4792A449B213FBFAA5A0C2CC7ADF20946`）由 [FrostyLaunchMethodPatcher.cs](../tools/TongaPilot.FrostyBuilder/FrostyLaunchMethodPatcher.cs) 做了三处最小 IL 修改：

- `FrostyModExecutor.LaunchGame` 直接返回，禁止 Frosty 自行启动 BFV；
- BFV 数据版本分支直接跳到复制逻辑之后，禁止 Frosty 自动向游戏目录复制 `CryptBase.dll` 或删除 `bcrypt.dll`；游戏侧加载器布局由 Tonga-Pilot 提权安装组件显式管理：安装或修复时复制同哈希的 `ThirdParty\CryptBase.dll` 到 `<BFV>\CryptBase.dll`（原本已存在同哈希则复用且不覆盖），若 `<BFV>\bcrypt.dll` 存在则先备份并校验后移走；停用全部 MOD 或卸载后校验并恢复原始布局；
- `FrostyModExecutor.RunSymbolicLinkProcess` 启动 `cmd.exe /C run.bat` 时不再传入 `runas`，直接使用已通过管理员身份校验的安装器工作进程令牌创建符号链接，不再依赖第二次 UAC 确认。

独立安装组件 [TongaPilot.FrostyBuilder](../tools/TongaPilot.FrostyBuilder) 在每次安装前验证这三处修改；对应方法格式不符时拒绝安装。发布脚本会对复制到产物中的 `FrostyModSupport.dll` 再次运行 `--patch-support`，禁止安装未处理的副本。其余 Frosty 组件保持上游版本。第三方来源说明、修改范围和许可提示见 [NOTICE.txt](Frosty/NOTICE.txt)，完整功能流程见 [MOD 功能](../docs/MOD功能.md)。
