# CI 与合并验证

本文说明 Tonga-Pilot 的自动验证、合并门禁和发布构建流程。当前 CI 只做可在 Windows 上重复执行的离线验证；真实 BFV/EAAC/RCON、真实双机局域网和 Windows 10/11 桌面环境验证仍然在受控的实机上手动完成。

## 1. 工作流

### 1.1 CI 合并校验

[`.github/workflows/ci.yml`](../.github/workflows/ci.yml) 在以下情况运行：

- 针对 `main` 的 `pull_request`；
- 手动 `workflow_dispatch`。

推送到 `main` 不再再次触发 CI；合入 `main` 的变更由合并前的 PR `verify` 检查验证，需要时可通过 `workflow_dispatch` 手动复核。它只有一个名为 `verify` 的 Windows 作业：使用 `windows-latest`、.NET SDK 8.0.x，执行 [`scripts/verify.ps1`](../scripts/verify.ps1)。该脚本是本地完整验证和 CI 的唯一入口，依次完成：

1. 对照固定大小和 SHA-256 校验 `runtime/Tonga.dll`；
2. 构建 Debug、Release，要求成功退出；
3. 在 Debug、Release 下运行全部离线自动化测试；
4. 在 Debug、Release 下各运行一次 UI 冒烟（等待外壳就绪后依次检查启动页、设置页、帮助页）；
5. 清理并发布框架依赖版、自包含版；
6. 校验两个发布目录的启动器版本、随附 `Tonga.dll` 大小与固定哈希；
7. 对两个发布版各运行一次同样的 UI 冒烟；启动器 0.15.0 起的数据默认写入 `%LOCALAPPDATA%\TongaPilot`，同时清理发布目录中可能由旧版遗留的 `settings.json`、`launcher.log`。

成功后上传本次 `dist/`（保留 7 天，供审查和排错）；失败时上传运行日志。发布目录不包含启动器用户数据；上传的日志不包含 `settings.json` 或 RCON 密码。workflow 只有 `contents: read` 权限，不注入密钥，也不使用 `pull_request_target` 执行 PR 代码。

Actions 固定到完整 commit SHA（旁边注明版本），避免上游标签移动直接改变门禁行为；升级 Actions 时应作为显式改动审查。

### 1.2 发布构建

[`.github/workflows/release.yml`](../.github/workflows/release.yml) 只在推送 `v*.*.*` tag 时运行，不创建 tag，也不创建或发布 GitHub Release。它执行：

1. 检查 tag 必须为 `vX.Y.Z`，且与 `TongaPilot.App.csproj` 的 `<Version>` 一致；
2. 检查 tag 指向的提交已合入 `origin/main`；
3. 运行完整的 `scripts/verify.ps1`；
4. 生成 `dist/SHA256SUMS.txt`；
5. 上传 `dist/` 供项目负责人下载（保留 90 天）。

release tag 仍由项目负责人手动创建；对外发布仍由负责人完成。构建产物会被 GitHub Actions 保留期限清理，不能作为长期唯一分发地址。发布工作流同样只有只读权限。

## 2. 验证边界

CI 验证能证明编译、离线测试、WinForms 基本启动/渲染/退出、两种发布和发布产物完整性；它不能证明：

- Windows 10/11 特定桌面行为或所有 DPI 组合；
- 页面业务流程、控件布局细节和真实目录/房间交互正确；
- 真实 BFV 启动、EAAC 临时改名/恢复、注入和真实 RCON 行为；
- 真实双机局域网进图或管理员命令的游戏内效果；
- 尚未在仓库中定义自动化检查的版本号同步、文档同步或发布代码签名。

`--live-env`、`--rcon-probe`、`--inject-selftest` 不属于 CI 验证，也不会在 workflow 中调用。涉及真实游戏环境的验证必须按 [AGENTS.md](../AGENTS.md) 由用户明确要求后单独执行。UI 冒烟也只验证窗口创建、外壳就绪、启动页/设置页/帮助页的切换渲染和自动退出，不替代真实环境验收。

GitHub 托管的 Windows runner 是 Windows Server 环境，不等同于项目支持范围中的 Windows 10/11；需要覆盖该差异时，应在实际支持的 Windows 10/11 机器上对候选版本补做手动冒烟。

## 3. 仓库外必须启用的保护

仅有 workflow 文件不能阻止不满足条件的 PR 合并。以下设置属于 GitHub 仓库管理，无法由提交 workflow 文件代替，需要项目负责人在仓库设置中确认：

- `main` 开启分支保护或规则集：合并前必须经过 PR；
- 将 `verify` 设为必需状态检查，并启用 **Require branches to be up to date before merging**；
- 开启线性历史和已验证签名要求；
- 禁止强推和删除受保护分支；
- 要求解决所有 review conversation；有多个协作者时要求至少一名审核人；
- 合并方式使用 **Squash and merge**。若改用 GitHub 服务端的 **Rebase and merge**，需先确认生成提交的签名仍显示 Verified；当前不启用 merge queue，若以后启用也必须重新验证签名和线性历史行为；
- 保护 `v*` 发布 tag，避免非负责人移动或重建 release tag。

新 workflow 合并到默认分支并至少成功运行一次后，GitHub 才能在下拉列表中提供该状态检查。贡献者可以通过修改 workflow 或测试来改变门禁内容，因此评审仍需关注 `.github/`、`scripts/` 和测试代码本身；多人协作时可用 CODEOWNERS 保护这些路径。

## 4. 静态运行时的固定哈希

[`scripts/common.ps1`](../scripts/common.ps1) 固定记录随附 `runtime/Tonga.dll` 的大小和 SHA-256：

- 大小：9,430,528 字节
- SHA-256：`03A2996CAF6ADB45C3CD32B16E76E47505CB35CB0FC6283C1FA62E017D580817`

构建、测试入口、发布和 CI 都会对照该记录校验；发布产物还会再次核对随附副本。当前文件是 Tonga-Admin-V9 加 LAN 补丁及专长重置修复的构建，普通改动不得手工替换。确需更新 `Tonga.dll` 时，必须从验证过的基线通过 [TongaLanPatch](../tools/TongaLanPatch/README.md) 可复现地生成，并在同一个明确说明来源和验证结果的改动中同步更新 `scripts/common.ps1`、[runtime/README.md](../runtime/README.md) 以及所有记录哈希的文档。

## 5. 本地复现

在 Windows 仓库根目录运行：

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1
```

或使用 Windows PowerShell：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verify.ps1
```

本地验证和 CI 使用同一个脚本。不要用跳过测试、跳过 UI 冒烟或跳过发布的参数来冒充完整验证；如确需缩短本地迭代，明确记录跳过的步骤和原因，交付前仍需执行完整流程。

## 6. 后续可增强项

以下项目当前未自动化，不应误认为已由 CI 保证：

- 版本号必须递增及设计文档版本同步的自动检查（README 仅在新增功能、现有表述需要修正或发布 release 时更新）；
- 页面级 UI 测试、高 DPI 截图回归和异常/弹窗自动化；
- 在线页与局域网页依赖方向、动态本地化覆盖等静态架构检查；
- 真实 BFV/EAAC/RCON 的受控实机回归测试；
- 发布产物的 Authenticode 代码签名和长期分发存储。

增加这些检查时，应先保证它们在干净环境可重复、不会连接真实游戏或泄露本机数据，再纳入 `scripts/verify.ps1` 或单独的必需检查。
