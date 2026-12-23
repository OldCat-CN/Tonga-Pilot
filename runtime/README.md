# Tonga-Pilot 随附运行时

本目录保存随已发布启动器一同分发的 TONGA 静态运行时文件。

| 文件 | 大小 | SHA-256 |
| --- | --- | --- |
| `Tonga.dll` | 9,429,504 字节 | `152E0EB061E92D0880971C9479EF3C360CE5D83B44D7B2B2DFA483A9104D2609` |

- 来源：以 [BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit) 的 `Tonga-Admin-V9` 为基线（9,426,944 字节，SHA-256 `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`），叠加本仓库 `tools/TongaLanPatch` 的 LAN 运行时补丁构建，再用 `build_talent_reset.py` 对校验过的 0.25.1 随附版追加专长目标修复。
- 补丁内容：新增 `.tglan` 代码节，在 host/client 网络线程入口读取 `%APPDATA%\TONGA\lan-mode.bin`，写入会话密钥/IV 与合成服务器 ID，并跳过 TONGA Rendezvous；未知、过期或不匹配的会话文件会让运行时原样调用原始线程。构建和验证命令见 `tools/TongaLanPatch/README.md`。
- 0.25.2 专长修复只更新游戏确认重置后的目标查找逻辑，不改动 LAN 入口、局域网会话格式或配装存档格式。已通过离线模拟，真实游戏待验证。复现方法及验证范围见 [构建说明](../tools/TongaLanPatch/README.md)。
- 发布时由 `TongaPilot.App.csproj` 复制到 `TongaPilotLauncher.exe` 同目录。启动器默认优先使用这份伴随文件；找不到时才回退到 `%APPDATA%\TONGA\Tonga.dll` 或用户手动选择的路径。在线模式下未提供有效 `lan-mode.bin` 时，运行时仍走原版 Rendezvous 流程。
- 启动器不修改、不替换此文件。构建、测试入口、发布和 CI 会对照 `scripts/common.ps1` 中固定记录的大小与 SHA-256 校验它；普通改动不得手工替换该文件。确需更新 `Tonga.dll` 时，必须使用可复现的补丁构建，在同一个明确说明来源和验证结果的改动中替换本目录文件，并同步更新 `scripts/common.ps1`、本文件、`AGENTS.md` 及相关设计文档中的哈希记录。
- `Tonga.cfg`、`ServerSettings.txt`、`lan-mode.bin`、`logs`、`Profiles`、`api-identity.pem` 等运行时状态仍由 TONGA 运行时或启动器在 `%APPDATA%\TONGA` 读写，不放在本目录。`lan-mode.bin` 由启动器按 LAN 操作写入，15 分钟后过期；启动器不会自动改写其他运行时文件。
- `Tonga.dll` 是 TONGA 的第三方运行时文件，本项目的 LAN 补丁以仓库源码形式提供，但不改变原运行时及其上游组件的许可和条款。再分发或修改前请确认已获得项目方的许可；本项目的启动器源码许可不自动覆盖它。
