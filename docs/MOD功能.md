# MOD 管理与构建

当前版本：`1.6.0`。本功能仅用于启动器允许的 TONGA 服务器和私有局域网/离线环境；不得用于《战地 5》官方或官方社区服务器，也不改变 EA、Steam、TONGA 或 EAAC 的许可和规则。

## 1. 范围

- 支持导入 Frosty `.fbmod` 文件（当前支持 V5 和 V6 头格式）。
- 当前随包固定 Frosty Toolsuite `1.0.6.3` 的 BFV 组件，构建器源码位于 [TongaPilot.FrostyBuilder](../tools/TongaPilot.FrostyBuilder)。
- MOD 库、启用状态、加载顺序和本地版本比较均由启动器管理。启动器不提供远程 MOD 下载或在线更新源；只有用户导入同一标题、作者且版本更高的 `.fbmod` 后，才会在对应旧版本上显示“发现新版本”。名称与作者相同、版本可解析的包视为同一 MOD 的不同版本。
- 当前不支持 `.fbpack`、MOD 依赖/冲突自动解决或从网络自动下载更新。两个同时启用的 MOD 文件名不能相同（大小写不敏感）；导入时仍可保留同名的不同版本，但只能启用其中一个。

## 2. 界面

- 启动页只显示 MOD 概览：已安装数、已启用数、本地已导入的更新数，以及首次启动时自动构建/复用的提示。启动页不执行导入、删除、排序或启停。
- 「MOD 管理」是独立页面，可从启动页概览卡进入；该页面不需要等待游戏启动或 RCON 解锁，因为 MOD 必须在启动前准备。
- 管理页支持多选导入 `.fbmod`、启用/停用、上移/下移、移除、打开 MOD 文件夹和应用本地更新。启用顺序就是传给 Frosty 的构建顺序；被停用的 MOD 不参与构建。
- 导入新版本时，如果库中已经有同标题、同作者的旧版本，新版本默认停用，避免新旧版本同时进入构建。用户在旧版本条目上选择“应用更新”后，新文件的元数据和校验值替换旧条目，原启用状态和排序位置保持不变。
- BFV 正在运行或正在构建 MOD 数据时，管理操作会被拒绝并给出提示；启动页的启动按钮也会在构建期间禁用。

## 3. 数据与缓存

启动器数据位于 `%LOCALAPPDATA%\TongaPilot`：

| 路径 | 用途 |
| --- | --- |
| `mods\<id>\*.fbmod` | 启动器导入后的 MOD 文件副本；每次启动前校验大小和 SHA-256 |
| `profiles\mods.json` | 启用状态、排序、标题、作者、版本、来源路径与文件校验值 |
| `mod-builds\` | 构建任务请求/结果临时文件、缓存清单和无空格启动联接 |

生成的游戏数据位于 `<BFV>\ModData\TongaPilot-<构建标识>`。构建标识由以下内容共同计算：

- 已启用 MOD 的有序文件哈希、名称和大小；
- 已经通过安全处理的 Frosty 运行组件与构建器文件哈希；
- `bfv.exe` 和 `Data\layout.toc` 的哈希。

只有构建标识、缓存清单、数据文件（`layout.toc`、`initfs_Win32`/`initfs_win32`、`chunkmanifest`）和 `Data\mods.json` 的有序文件名全部匹配时，才会复用已有数据。改变 MOD 内容但保持文件名不变、改变游戏文件或更新构建器，都会生成新的构建标识；不会只按文件名误复用旧数据。

## 4. 构建流程

1. 用户点击「启动游戏」后，启动器先读取并校验已启用 MOD。没有启用 MOD 时不触发构建，继续原启动流程。
2. 有启用 MOD 时，启动器计算构建标识；命中有效缓存时直接复用，否则写入请求 JSON，并请求 UAC 启动随包的 `TongaPilot.FrostyBuilder.exe`。
3. 构建器通过独立进程加载 BFV 配置与 Frosty 组件，把请求中的 MOD 以原文件名复制到独立暂存目录，再调用 Frosty 执行器把 MOD 应用到启动器自有的 `ModData\TongaPilot-<构建标识>` 目录。这样 `mods.json` 只记录文件名，不会写入用户本机的 MOD 绝对路径；暂存目录在构建结束后删除。
4. 构建器写入结果 JSON。启动器验证退出码、结果路径、数据完整性和 `mods.json` 顺序，成功后写入缓存清单；任何一步失败都不会继续启动游戏。
5. 随包 `FrostyModSupport.dll` 只做两项最小修改并由构建器在运行前再次验证：
   - `FrostyModExecutor.LaunchGame` 直接返回，Frosty 不能自行启动 BFV；
   - `Run` 在 BFV 数据版本判断之前直接跳转到判断之后，跳过 Frosty 对游戏目录 `CryptBase.dll` 的复制与 `bcrypt.dll` 的删除。

构建器在无法验证以上两项时拒绝构建，防止再次绕过启动器的 EAAC 处理或向游戏目录写入额外 DLL。启动器不会把 `CryptBase.dll` 复制进游戏目录。除生成的 `ModData\TongaPilot-*` 外，构建器不修改原始游戏文件；构建器也不结束或改变 EAAC 服务。

构建器启动后允许继续执行而不从父进程强制终止，避免移除其任务文件或留下半写入的缓存。启动器进程关闭后构建器可能继续完成写入，但其产物不会被本次启动器用于启动游戏；下一次成功构建后才会写入缓存清单。

## 5. 启动整合

构建完成后，启动器为数据路径创建无空格目录联接（当路径本身包含空格时），生成：

```text
-dataPath "<无空格数据路径>"
```

该参数随后交给现有 `LauncherRuntimeService.EnsureRuntimeAsync(launchArguments)`。因此 MOD 启动与普通启动共用同一条流程：

- Steam 使用官方 `steam://run` URI，EA/Epic 安装使用 EA 启动协议；参数经过 URI 编码；
- 仅允许能够转发启动参数的 Steam/EA 自定义 URI；
- 等待 BFV 进程、临时处理 EAAC、恢复 EAAC、等待 `Extension.Twinkle.Codec.dll`、注入随附 `Tonga.dll`、发现本地 RCON 端口、认证与解锁功能页，均保持原实现。

挂起启动记录同时保存启动方式和启动参数；不同 MOD 数据路径的挂起请求不会被误复用。

## 6. 发布与验证

- 发布包在 lite 的 `runtime\app\Frosty`、full 的 `Frosty` 中携带构建器、Frosty 运行组件、BFV 配置和已处理的 `FrostyModSupport.dll`。
- [scripts/common.ps1](../scripts/common.ps1) 在发布前构建构建器、复制组件并再次应用/验证 IL 修改；产物校验与 [scripts/package-release.ps1](../scripts/package-release.ps1) 都会检查关键 Frosty 文件。
- [runtime/Frosty/NOTICE.txt](../runtime/Frosty/NOTICE.txt) 记录第三方组件来源和本次修改范围。Frosty 的许可与上游条款仍适用于这些文件。
- 本功能不随自动更新替换用户导入的 MOD、`profiles\mods.json`、构建缓存或游戏目录中的生成数据；自动更新只替换安装目录内的发布载荷。

离线回归覆盖 MOD 启动参数编码、挂起请求参数比较、`.fbmod` 文件头解析、导入/更新/启停/排序持久化、内容寻址缓存和无空格启动联接，并验证无 MOD 时的原有启动路径保持不变。
