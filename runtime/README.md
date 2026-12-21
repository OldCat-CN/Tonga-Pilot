# Tonga-Pilot 随附运行时

本目录保存随已发布启动器一同分发的 TONGA 静态运行时文件。

| 文件 | 大小 | SHA-256 |
| --- | --- | --- |
| `Tonga.dll` | 9,426,944 字节 | `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8` |

- 来源：本机已安装的 `%APPDATA%\TONGA\Tonga.dll`（2026-12-21 核对）。
- 发布时由 `TongaPilot.App.csproj` 复制到 `TongaPilotLauncher.exe` 同目录。启动器默认优先使用这份伴随文件；找不到时才回退到 `%APPDATA%\TONGA\Tonga.dll` 或用户手动选择的路径。
- 启动器不修改、不替换此文件。构建、测试入口、发布和 CI 会对照 `scripts/common.ps1` 中固定记录的大小与 SHA-256 校验它；普通改动不得替换该文件。确需升级 `Tonga.dll` 时，必须在同一个明确说明来源和验证结果的改动中替换本目录文件，并同步更新 `scripts/common.ps1`、本文件、AGENTS.md 及相关设计文档中的哈希记录。
- `Tonga.cfg`、`ServerSettings.txt`、`logs`、`Profiles`、`api-identity.pem` 等运行时状态仍由 TONGA 运行时在 `%APPDATA%\TONGA` 读写，不放在本目录。
- `Tonga.dll` 是 TONGA 的第三方运行时文件。再分发或修改前请确认已获得项目方的许可；本项目的启动器源码许可不自动覆盖它。
