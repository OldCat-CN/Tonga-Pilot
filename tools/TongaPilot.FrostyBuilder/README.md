# TongaPilot.FrostyBuilder

独立的 .NET Framework 4.7.2 WPF MOD 安装组件，负责在用户于「MOD 管理」页点击「保存修改」时生成 BFV 的 Frosty `ModData`。主启动器通过请求/结果 JSON 调用它，并通过同名 `.progress` JSON 文件显示步骤、子阶段和百分比，不在自身进程中加载 Frosty 类型。启动游戏只加载已经安装激活的结果，不调用本工具。

## 工作方式

- 父进程读取请求、校验路径、获取写入锁、验证 Frosty 安全补丁、准备资源索引缓存事务，然后以 `--worker` 参数启动同一可执行文件的独立工作进程（继承管理员权限）。
- 工作进程把启用 MOD 复制到请求同名的 `.mods` 暂存目录，再以文件名传给 Frosty，确保生成的 `mods.json` 不包含本机绝对路径。两个同时启用的 MOD 文件名不能重复。
- 父进程等待工作进程并轮询请求同名的 `.cancel` 文件。发现取消标记后终止工作进程并等待退出，删除本次 `ModData` 与暂存目录、回退缓存事务，写入取消结果并以退出码 3 结束。取消不会删除已有活动安装结果或持久资源索引缓存。
- 只有成功安装并校验产物后，父进程才把本次工作缓存通过临时文件原子替换到持久缓存，并写入成功结果；退出码 0 表示成功，1 表示安装或校验失败，2 表示参数无效，3 表示取消。安装失败同样会清理本次未完成的输出并回退缓存事务。
- 调用 Frosty 执行器前，先加载 BFV profile、编译版 EBX SDK（`Profiles\BFVSDK.dll`，程序集名 `EbxClasses`）和类型库，再初始化插件，使插件声明的 EBX 自定义处理器（如 `FsLocalizationPlugin` 的 `FsUITextDatabase` / `UITextDatabase` 本地化数据库处理器）注册成功；带 `localization/fs_cn_loc` 等处理器资源的 MOD 才能被正确读取和合并。
- 调用 Frosty 执行器前，在 BFV 20180628 数据版本下直接使用 Win32 `CreateSymbolicLinkW` 为游戏 `Data` 下的每个 CAS 文件建立文件符号链接，并建立指向游戏 `Update` 的目录符号链接；`ModData` 根、`Data` 及所有父目录都必须是普通目录，已存在且不是符号链接的位置会被拒绝。完整布局建立后，Frosty 的 `Creating ModData` 分支因 `Data` 已存在而跳过自身的 `run.bat` 步骤。创建失败时抛出包含 Win32 错误码、权限提示和失败链接位置的错误。
- 在 `<BFV>\ModData` 下创建临时探针目录，以相同的 `mklink/D` 批处理方式验证游戏 `Data` 与 `Update` 符号链接可创建；失败时返回 cmd 退出码、符号链接权限状态与脱敏输出，并通过 `finally` 立即清理探针与批处理文件。
- 当启动器运行目录路径包含 cmd 特殊字符（如 `&`、`%`、`!`、`^` 等）时，父进程把当前 Frosty 运行目录复制到系统临时目录下的 `TongaPilot\runtime-<id>` 隔离目录（跳过 `Caches` 与 `run*.bat`），从隔离目录启动工作进程、符号链接预检与 Frosty 执行，结束后清理，避免 `cmd.exe` 把安装路径误解析为命令。

## 安全约束

- 生成 `<BFV>\ModData\TongaPilot-<安装标识>`，并仅在显式安装/修复或停用/卸载恢复中管理 `<BFV>\CryptBase.dll` 与 `<BFV>\bcrypt.dll` 的既定布局；不启动 BFV。被隔离的 `bcrypt.dll` 必须存在校验通过的备份，用户原有且同哈希的 `CryptBase.dll` 只复用、不删除。
- 随包 `FrostyModSupport.dll` 只由 `--patch-support` 模式修改三处 IL：
  - `FrostyModExecutor.LaunchGame` 首指令改为 `ret`；
  - `FrostyModExecutor.Run` 在 BFV 游戏目录 `CryptBase.dll` 复制/`bcrypt.dll` 删除的条件判断之前直接跳转到判断之后。
  - `FrostyModExecutor.RunSymbolicLinkProcess` 启动 `cmd.exe /C run.bat` 时把 `runas` 参数改为 false，直接继承已提权安装器工作进程的管理员令牌，不再依赖第二次 UAC 确认。
- 父进程和工作进程开始执行前都会通过反射验证以上三处修改，并确认自身以管理员身份运行；随后通过 `AdjustTokenPrivileges` 在当前进程令牌中启用 `SeCreateSymbolicLinkPrivilege` 并把状态写入安装日志，符号链接预检和 Frosty 执行都在启用之后进行。若当前令牌不包含该权限，日志会提示开启 Windows 开发者模式或在本地安全策略中授予“创建符号链接”权限。格式与固定的 Frosty 1.0.6.3 不符时拒绝安装，避免绕过启动器的 EAAC 处理；游戏侧加载器布局由安装组件另行显式部署/恢复。
- 进度以 JSON 写入任务目录的 `.progress` 文件，字段为 `StepId`、`Label`、`Subphase`、`Percent`、`CanCancel`；写入使用临时文件后替换，失败不会影响安装。标签为中文源文案，由启动器按当前界面语言显示。
- 安装组件在 ModData 校验通过后、提交结果前部署游戏侧加载器布局：校验随包 `ThirdParty\CryptBase.dll` 的固定 SHA-256；目标 `<BFV>\CryptBase.dll` 缺失时复制并校验，已存在同哈希时复用且记录为非启动器创建，存在异哈希时拒绝覆盖；`<BFV>\bcrypt.dll` 存在时先备份到 `%LOCALAPPDATA%\TongaPilot\game-loader-backup\` 并校验后移走。布局记录写入 `%LOCALAPPDATA%\TongaPilot\profiles\game-loader.json`。
- 安装完成后由主启动器再校验退出码、结果路径、`layout.toc`、`initfs_win32`、`chunkmanifest` 和 `mods.json` 顺序，写入 v2 缓存清单和活动安装记录；只有成功安装才更新活动结果，取消或失败不会激活新结果，并回滚本次创建的加载器布局与 `bcrypt.dll` 备份。

## 请求、结果与缓存

- 请求 JSON：`GamePath`、`ModDataName`、`ModPaths`（有序数组）、可选的 `CacheDirectory` 与 `CacheKey`。
- 结果 JSON：`Success`、`Cancelled`、`ModDataPath`、`Error`。
- 持久资源索引缓存位于 `<CacheDirectory>\<CacheKey>\bfv.cache`。工作目录是运行目录的 `Caches\bfv.cache`：有持久缓存时复制为工作缓存；没有持久缓存但工作目录已有索引时先备份；安装成功并校验产物后才提交到持久缓存；取消或失败恢复备份或丢弃本次工作缓存。缓存写入或替换失败不使已完成的安装失败。
- `CacheDirectory`/`CacheKey` 同时存在时生效；`CacheKey` 长度 8–64，仅包含十六进制字符或连字符。安装组件不自行生成或清理持久缓存的键目录。

## 用法

普通用户不需要手工运行。发布脚本会构建本工具并将其与 Frosty 组件放入 lite 的 `runtime\app\Frosty\` 或 full 的 `Frosty\`。

普通安装请求会自动部署或修复游戏侧加载器布局。命中可复用 ModData 但布局失效时，启动器以 `--ensure-game-loader <请求 JSON>` 轻量模式再次调用本工具；请求 JSON 只需 `GamePath`，结果写入同名 `.result.json`，不生成 ModData。

开发/排障时可手工构建并打补丁：

```powershell
dotnet build tools\TongaPilot.FrostyBuilder\TongaPilot.FrostyBuilder.csproj -c Release
tools\TongaPilot.FrostyBuilder\bin\Release\net472\TongaPilot.FrostyBuilder.exe --patch-support runtime\Frosty\FrostyModSupport.dll
```

该命令幂等；若组件版本或 IL 格式与固定的 Frosty 1.0.6.3 不符会返回非零并保持原文件不变。

日常离线测试不运行真实 BFV 安装，只验证 MOD 清单、启动参数、缓存身份、启动联接和状态逻辑；真实三 MOD 安装与取消属于本机探针，见 [MOD 功能](../../docs/MOD功能.md)。
