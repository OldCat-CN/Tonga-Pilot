# TongaPilot.FrostyBuilder

独立的 .NET Framework 4.7.2 WPF 构建器，负责在用户于「MOD 管理」页点击「构建所选 MOD」时生成 BFV 的 Frosty `ModData`。主启动器通过请求/结果 JSON 调用它，并通过同名 `.progress` 文件显示阶段与百分比，不在自身进程中加载 Frosty 类型。启动游戏只加载已经构建激活的结果，不调用本工具。

## 安全约束

- 构建器只生成 `<BFV>\ModData\TongaPilot-<构建标识>`，不复制 `CryptBase.dll`、不删除 `bcrypt.dll`，也不启动 BFV。
- 随包 `FrostyModSupport.dll` 只由 `--patch-support` 模式修改两处 IL：
  - `FrostyModExecutor.LaunchGame` 首指令改为 `ret`；
  - `FrostyModExecutor.Run` 在 BFV 游戏目录 `CryptBase.dll` 复制/`bcrypt.dll` 删除的条件判断之前直接跳转到判断之后。
- 构建请求开始执行前会通过反射验证以上两项修改；格式与固定的 Frosty 1.0.6.3 不符时拒绝构建，避免绕过启动器的 EAAC 处理或修改原始游戏文件。
- 构建过程中把中文阶段和当前阶段百分比写入任务目录的 `.progress` 文件；进度写入失败不会影响构建。
- 构建完成后由主启动器校验退出码、结果路径、`layout.toc`、`initfs_win32`、`chunkmanifest` 和 `mods.json` 顺序，再写入 v2 缓存清单和活动构建记录；只有成功构建才更新活动结果。
- 请求中的 MOD 会先复制到请求同名的 `.mods` 暂存目录，再以文件名传给 Frosty，确保生成的 `mods.json` 不包含本机绝对路径。两个同时启用的 MOD 文件名不能重复。

## 用法

普通用户不需要手工运行。发布脚本会构建本工具并将其与 Frosty 组件放入 lite 的 `runtime\app\Frosty\` 或 full 的 `Frosty\`。

开发/排障时可手工构建并打补丁：

```powershell
dotnet build tools\TongaPilot.FrostyBuilder\TongaPilot.FrostyBuilder.csproj -c Release
tools\TongaPilot.FrostyBuilder\bin\Release\net472\TongaPilot.FrostyBuilder.exe --patch-support runtime\Frosty\FrostyModSupport.dll
```

该命令幂等；若组件版本或 IL 格式与固定的 Frosty 1.0.6.3 不符会返回非零并保持原文件不变。

日常离线测试不运行真实 BFV 构建，只验证 MOD 清单、启动参数、缓存身份、启动联接和状态逻辑；真实三 MOD 构建属于本机探针，见 [MOD 功能](../../docs/MOD功能.md)。
