# TongaLanPatch

本目录是 `runtime/Tonga.dll` 中 LAN 运行时模式、专长重置修复、GameSettings 写入/回读、装备禁用部署修复、房主规则和运行时阵营读取的源码与可复现构建工具。该补丁以 **Tonga-Admin-V9** 为基线，额外注入一个 `.tglan` 代码节，并改写网络启动路径中的两个 host/client 工作线程函数指针加载点。0.25.3 另对本地配装的专长重置流程做了独立修复；1.2.7 追加 BFV GameSettings 树写入，1.2.9 追加 `mainsettings` 回读，1.2.11 起回读按启动器官方分类输出全部 47 项。1.3.2 增加部署请求中的禁用品过滤和名单可选择状态收紧。1.3.8 增加房主规则快照与原生绑定，后续阶段增加玩家队伍同步和运行时阵营读取。

## 基线

- 基线文件必须是 Tonga-Admin-V9，大小 **9,426,944** 字节，SHA-256：
  `B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8`。
- 上游来源：[BFV-Tonga-Toolkit](https://github.com/mkswel/BFV-Tonga-Toolkit) 的 `Tonga-Admin-V9` 发布包；本仓库历史提交 `6b88f1a`（0.9.4）的 `runtime/Tonga.dll` 也是该文件。
- LAN 阶段的输出也是专长修复的输入，取自 0.25.1 提交 `b8ff473` 的 `runtime/Tonga.dll`，9,427,968 字节，SHA-256 为 `F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1`。
- 两阶段（LAN + 专长重置）的中间输出为 **9,430,528** 字节，SHA-256：
  `03A2996CAF6ADB45C3CD32B16E76E47505CB35CB0FC6283C1FA62E017D580817`。
- 追加 GameSettings 写入与官方分类 `mainsettings` 回读钩子后的第三阶段输出为 **9,434,624** 字节，SHA-256：
  `33546B7757ADCD273DC8D4497040F1574D63FA46F3482CB1A03F40ECAE8487E8`。
- 1.3.2 部署与名单修复的最终输出为 **9,437,184** 字节，SHA-256 为 `0BBA5F4C1D1C41C1B49054F36C561B72EC779C26CDCA5393B4B7798D3420A7EA`。
- 第四阶段 1.3.6 从同一个第三阶段输入重新构建，输出为 **9,437,696** 字节，SHA-256 为 `5DD4F21A8C8AAFEC356B6FC2D8DBB605FB6589F4736C623EBDA707BD796F6301`。
- 第四阶段 1.3.17 从相同第三阶段输入重新构建，输出为 **9,437,696** 字节，SHA-256 为 `70E0AC22716FF349AEFC13EB879F12F14563DAD1C5593460FDC2CD7776D95274`，补齐原生规则锁的界面状态输入，并分离步兵与载具请求处理。
- 第五阶段 1.3.17 使用本次第四阶段输出，生成 **9,444,352** 字节，SHA-256 为 `829184EA035F9F5C5160D59ED409E3D88C9DBDF840A200019D44167EDA0B6CE5`。

## LAN 补丁行为

- 在 PE 末尾新增可执行节 `.tglan`（RVA `0x90E000`）。
- 把网络启动函数中的两个函数指针加载改写为注入桩：
  - RVA `0x12B03B`（client worker）→ `.tglan` 中的 `lan_client_worker`；
  - RVA `0x12B104`（host worker）→ `.tglan` 中的 `lan_host_worker`。
- 两个桩都先读取 `%APPDATA%\TONGA\lan-mode.bin`。只有文件存在、魔数/版本/有效期匹配、角色位匹配、目标字符串匹配时才：
  - 把 16 字节 key 写入 session `+0x150`、16 字节 IV 写入 session `+0x161`；
  - 把派生的 32 位 server id 写入 session `+0x174`；
  - 直接返回，不发起 TONGA Rendezvous 握手或公共 API 登记。
- 文件不存在、过期、角色不符或目标不匹配时，桩调用原始 worker（`0x124DD0` / `0x11D0F0`），保持在线 Rendezvous 路径。
- 注入代码只引用基线中的现有 RVA 和导入表 IAT 槽位，全部使用 RIP 相对重定位，不需要新增 IAT、基址重定位或异常目录项。LAN 阶段不修改 V9 已有的 `.tgfix`、`.tgstate`、`.tgrules`、`.tgroom`、`.tgadmin` 内容。

`lan-mode.bin` 布局（312 字节，小端）：

| 偏移 | 类型 | 含义 |
| --- | --- | --- |
| `0x00` | u32 | 魔数 `0x314E414C`（ASCII `LAN1`） |
| `0x04` | u32 | 版本 `1` |
| `0x08` | u64 | UTC FILETIME 过期时间 |
| `0x10` | u8[16] | 会话 key |
| `0x20` | u8[16] | 会话 IV |
| `0x30` | u32 | 角色：`1` host，`2` client |
| `0x34` | u32 | 合成 server id |
| `0x38` | char[256] | UTF-8 NUL 结尾目标；host 为服务器名，client 为 `IP:端口` |

启动器端使用 `src/TongaPilot.Core/LanRuntimeMode.cs` 构造该文件；设计说明见 [局域网运行时模式](../../docs/局域网运行时模式.md)。

## 逆向依据

- 对本地 BFV V9 的静态分析：客户端 worker `0x124DD0` 从 Rendezvous 邀请路径取得 key/IV/server id，主机 worker `0x11D0F0` 负责 host Rendezvous 认证和公共登记；私有 IPv4 加入在 Rendezvous 阶段以 `malformed invite response` 失败。
- 客户端邀请成功后的可见续接路径设置了 session `+0x174`（server id）并记录日志；本次静态搜索未发现必须由 worker 成功路径设置的其他 session 字段。因此 LAN 桩直接写 key/IV/server id 并返回，替代密钥获取工作线程的必要状态；该结论来自有限静态路径检查。
- 这两个 worker 的地址由网络启动函数 `0x12A990` 中两处 `lea` 加载；补丁只改这两个加载。原始 worker 保留在镜像中，用于在线 Rendezvous 回退。
- BF1/MARNE 的 `lanclient`（`m_Key` / `m_IV`）只作为设计参考；BFV V9 没有该命令。BFV 的 host 侧没有单独的 `LanMode` 字段可直接复用，故本补丁采用短期的 `lan-mode.bin` 会话文件。
- host 服务器名位于主对象 `+0xB0`，client 目标字符串位于主对象 `+0x250`（两者都是 MSVC `std::string`；长度/容量分别在其后 `+0x10` / `+0x18`），C 桩对 SSO 与指针两种形式均有离线测试。

## 构建

### LAN 基线

需要 Python 3 和 MinGW GCC。LAN 阶段的原始构建使用 **w64devkit GCC 14.2.0**（`x86_64-w64-mingw32` 目标），不需要 clang 或 lld。

```powershell
python tools\TongaLanPatch\build_lan_runtime.py `
  --base <verified-Tonga-Admin-V9.dll> `
  --source tools\TongaLanPatch\lan_runtime.c `
  --output Tonga-V9-LAN.dll `
  --gcc <path-to-x86_64-w64-mingw32-gcc.exe>
```

脚本会校验基线大小与 SHA-256；在临时目录中编译，解析 AMD64 COFF 节和仅有的 REL32 重定位，追加 `.tglan`，改写两个 worker 函数指针加载，最后打印输出大小与 SHA-256。它不设置 PE header checksum，也不新增 Base Relocation；这是有意的，因为注入代码没有绝对地址重定位。

### 0.25.3 专长重置

第二阶段也可直接使用上面记录的 0.25.1 随附文件作为输入。构建工具先检查完整哈希，输入不匹配就停止。不同编译器可能生成不同的字节。本次第二阶段使用 x86_64-w64-mingw32 GCC 7.3.0。测试需要 Python 的 Unicorn 2.1.4，仅用于离线模拟。

```text
python -B tools/TongaLanPatch/build_talent_reset.py --base Tonga-V9-LAN.dll --output runtime/Tonga.dll --gcc <path-to-gcc.exe>
python -B tools/TongaLanPatch/test_talent_reset.py
```

0.25.2 在弹窗关闭后使用 V9 缓存的专长树。首次进入或切换装备时，缓存可能为空，也可能指向另一件仍在库存中的装备。即使库存查找完全正确，也会选错重置对象。

0.25.3 以本机 BFV 数据版本 3635338 为核对依据。武器、载具专长页及共用专长页的 `BFUIResetSpecTreeEntityData` 会把所选树的 ID 字段交给配装服务。原来监听弹窗关闭和逐帧处理的两个注册项改为仅接收该服务的专长重置操作。只对已核对的两处界面调用执行本地处理。模式参数的两个取值均有效，取消不发出重置请求。

在原操作前后验证当前提供者、树 ID 和装备身份，再核对模型、资产、实例、库存编号及行状态，目标缺失或歧义时不改动本地配装。成功时同步更新树、提供者和库存对象，沿用 V9 的七个槽位清空、刷新及保存流程。刷新调用的返回位置须保持为 `0x2955E2`，以便配装模块识别清空操作。解析器追加在 `.tglan` 末尾。更换基线或 BFV 版本须重新核实两处界面调用、服务入口、回调约定和库存结构。

独立测试在隔离的模拟器中执行 DLL 的注册、首次绑定、重置及配装回调，使用合成数据并模拟原请求处理、画面重绘和文件存储。27 项测试涵盖首件武器和载具、两件有效装备间双向切换、空缓存、取消、重建、冲突和失效引用。逐字节比较整个模拟库存，并核对交给存档的装备和槽位。测试不启动游戏，不读写真实配装。

### 1.2.7–1.2.11 GameSettings 写入与官方分类回读

第三阶段以两阶段输出（9,430,528 字节、SHA-256 `03A2996C...`）为输入，向 `.tglan` 末尾追加 `gamesettings_runtime.c`，并把两个 `serversettings`/`consolecmd` 公共执行路径的 `lea` 加载点改写为 `gamesettings_hook`，同时把 `mainsettings` getter 的序列化调用改为 `settings_readback_hook`：

- 设置执行路径的两个 `lea` 调用点（RVA `0x286A1F`、`0x28BE5A`）原来都指向 RVA `0x90C000` 的公共包装函数；现在指向 `.tglan` 中的钩子。非 `GameSettings.` 键仍调用原包装函数 `0x90C000`。
- BFV 的 GameSettings 树：bool `0x1446690E0`、int `0x144669070`、float `0x1446690A8`；根在 `+0x18`，节点左/右指针在 `+0x00/+0x08`，键名在 `+0x20`，值在 `+0x28`。这些树按**降序**字符串顺序排列，查找时必须让更小的查询键走右子树。
- 钩子只接管前缀为 `GameSettings.` 的行，按 bool、int、float 顺序在树中查找已有节点并写入解析后的值；找不到则返回失败，不向树中插入未知键。值支持布尔、整数和十进制/指数浮点。
- 回读钩子位于 `mainsettings` getter 的 RVA `0x277382`。原目标 `0x180012AE0` 是 JSON 复制构造函数，构建工具中的 `original_json_serialize` 是保留的旧符号名。调用点先进入 `settings_readback_hook`，在发布前复制 JSON 对象时增补字段。钩子用 TONGA 的 JSON 对象访问器（`0x18000A660`）创建 `settings/official`，按 `classes`/`gadgets`/`other`/`rules`/`vehicles`/`weapons` 添加全部 47 个官方设置字段。字段名主要取自 GameSettingNode，运输载具使用 `Vehicle_AllowTransport`，值为陆地与水上运输开关的逻辑与。钩子从 GameSettings 树读取值，JSON 的类型标签位于 `+0x00`，bool 为 4，double 为 7，值位于 `+0x08`。原有兼容分组保留。
- 该阶段的注入代码直接使用上述 BFV 绝对地址，不产生 PE 绝对重定位；`build_gamesettings_runtime.py` 将 `.tglan` 的虚拟大小和原始大小扩展到 0x1C70/0x1E00，并更新 `SizeOfCode` 与 `SizeOfImage`（0x910000）。
- 构建命令（使用 w64devkit GCC 14.2.0；基础文件需保留在未覆盖的位置）：

```powershell
python tools\TongaLanPatch\build_gamesettings_runtime.py `
  --base <verified-LAN-plus-talent-Tonga.dll> `
  --output runtime\Tonga.dll `
  --gcc <path-to-x86_64-w64-mingw32-gcc.exe>
```

- 离线逻辑测试（不启动游戏）：

```powershell
gcc -O2 -mno-red-zone -fno-stack-protector -fno-ident `
  -o test_gamesettings_runtime.exe `
  tools\TongaLanPatch\test_gamesettings_runtime.c tools\TongaLanPatch\gamesettings_runtime.c
.\test_gamesettings_runtime.exe
```

预期输出 `runtime GameSetting hook tests passed`。测试覆盖降序多节点查找、bool/int/float 写入、缺失键拒绝，以及非 GameSettings 键回退到原包装函数；回读钩子额外通过构建工具的回读目标校验、启动器目录字段一致性和 BFV 实机 `mainsettings` 官方分类值核对。

GameSettings 键和类型以 BFV `Gameplay/GameRemixerDatabase` 的 `SettingName`/`SettingType` 为准，本目录的 49 个镜像节点均已与该资产清单核对。第三阶段的历史输出按启动器原分类返回 47 个字段，第五阶段改为返回 49 个独立原生字段。构建工具校验基础哈希、两个设置调用点与 `mainsettings` 序列化调用点的原始字节、最终 PE 布局和全部调用目标回读。

## 装备禁用与部署请求

第四阶段以第三阶段输出为输入，使用 Clang 18.1.8 的 `x86_64-w64-windows-gnu` 目标编译 `restrictions_runtime.c`，向 `.tglan` 追加代码与只读字符串。构建脚本校验完整输入哈希、PE 布局、装备注册 CALL 的原目标、REL32 重定位和允许变更的字节范围。COFF 读取器同时支持短节名与字符串表长节名。

```text
python -B tools/TongaLanPatch/build_restrictions_runtime.py --base Tonga-V9-LAN-reset-GameSettings.dll --output Tonga-restrictions-1.3.17.dll --compiler <path-to-clang.exe>
python -B tools/TongaLanPatch/build_host_rules.py --base Tonga-restrictions-1.3.17.dll --output runtime/Tonga.dll --compiler <path-to-clang.exe>
python -B tools/TongaLanPatch/test_restrictions_runtime.py
python -B tools/TongaLanPatch/test_restrictions_native.py --game-snapshot <verified-offline-BFV-snapshot>
python -B tools/TongaLanPatch/test_restrictions_install.py --game-snapshot <verified-offline-BFV-snapshot>
python -B tools/TongaLanPatch/test_restrictions_assets.py --assets <decompressed-offline-EBX-directory>
python -B tools/TongaLanPatch/test_host_rules.py --game-snapshot <verified-offline-BFV-snapshot>
python -B tools/TongaLanPatch/test_talent_reset.py
```

测试使用 Unicorn 2.1.4，仅作为开发机离线测试依赖，不加入启动器或发布包。

- 装备注册 CALL 位于运行时 RVA `0x2941C0`。wrapper 先保留原注册，再校验六个 BFV 函数入口、八个直接调用点、一个界面 provider 间接调用点和两组属性布局，注册装备限制、步兵构造、载具构造、名单状态及界面 provider 五个钩子。V9 继续统一启用钩子，原有专长注册与跳转保持不变。
- 步兵覆盖四条已确认的网络提交路径，强制保留禁用品供原生服务器校验，避免移除后空槽部署。载具部署与乘员回退启用过滤，三个原生移除检查把禁止结果 1 转为移除结果 2。服务器限制函数在其他位置的结果保持原样，库存和存档流程保持不变。
- 具体武器和道具使用 `UnlockAssetBase` 的真实 ClassId 范围，分类条目独立解析 class GUID。名单钩子在原生调度完成后将 `entity+0xD8` 的 `LockedByRules` 设为 true，并将 `entity+0xB0` 设为 false。保留 `+0xA8` 的原生状态，避免将禁用品从列表隐藏。保留已装备、其他锁原因和购买状态。混合分类保留允许选项，未知数据保留原生状态。
- provider 钩子仅处理原生 `ClientGameInfoEntity` 在 `0x140B2F18F` 返回的本地结构，在有效 TONGA 会话条件下启用首字节的界面门控。原生更新函数一次性发布该值，避免先 false 再 true。`IsAdmin`、EA presence 和服务器验证保持原样。原生 `Custom_Game_Lock_Logic` 继续决定列表、槽位和部署提示，载具分支使用自己的规则。
- 52 项补丁测试、16 项原生快照测试、9 项真实资源测试、独立 MinHook 注册启用测试和原有 27 项专长测试通过。快照与资源由外部提供，测试固定哈希，不随仓库分发，也不读取真实进程。资源测试核对 49 项前后端键及原生类型，资源图解释器执行本体连接与布尔表达式，不渲染界面、不模拟网络复制。安装测试模拟 Windows API，执行运行时现有的注册器、MinHook、队列启用、中继和原函数查找。覆盖边界见 [装备禁用与部署修复](../../docs/装备禁用与部署修复.md)。

第四阶段的 PE 大小由构建脚本计算并校验。该追加阶段不修改 LAN worker 指针、会话布局、GameSettings 调用点或专长重置调用点。

## 房主规则

第五阶段通过 `build_host_rules.py` 编译 [host_rules.c](host_rules.c)。使用与第四阶段相同的 Clang 版本和目标，限制变更范围为新增代码、只读表、相关 PE 大小和五处调用。快照在 `.tgstate` 尾部预留 128 字节零初始化空间，代码节权限保持不变。第三阶段的写入和第五阶段的回读共用 [gamesettings_lookup.h](gamesettings_lookup.h)。

- 本地开房、加入及规则更新分支的 JSON 复制调用分别位于 RVA `0x1B487`、`0x1B442`、`0x1B4E4`。只接收 `m_TPRulesV1` 中 49 个已知字段。启动器使用字符串标量发送，布尔为正向的 `"0"` / `"1"`，四种倍率接收 `"0"`–`"300"` 的整数百分比后除以 100，时限接收 `"0"`–`"500"`。字符串最多三位，仅允许十进制数字，并按字段范围检查。保留原有类型草稿的读取兼容，启动器不会发送 JSON `false`。快照只保存数值，临界区只复制定长数据。加入、旧版开房或不完整的快照清空状态。局内更新不能单独创建房主状态。
- 保留 RVA `0x2941C0` 的原有注册链，先检查 BFV 3635338 的原有入口和调用点。新增导出钩子另行核对序列化入口 `0x1409E3850` 及两个服务器调用点 `0x140E31C1E` 和 `0x140E3DF58`。首次与刷新导出各取一次快照，沿用原生批次生成及发送条件。服务器初始化与刷新调用 `0x1409E3BA0` 前，服务器在 `0x1409D9DA0` 完成设置导入后，按阶段取出快照。客户端调用点转交原流程。每次请求对每个适用阶段最多消费一次，局内更新可刷新接收与刷新阶段，不能重新开启已完成的初始化阶段。
- 仅当当前设置容器的类型和对应值树吻合时，调用原生覆盖函数 `0x1409DE9C0`。来源标签为 `Tonga-Pilot`。游戏按名称查找内部记录，复制来源说明，按类型写入绝对值，然后由原生流程完成绑定和消息发送。此处没有对 EA 服务发出管理员请求。若用户选择旧的随附运行时，只有原有兼容文本生效。
- RVA `0x277382` 调用的是 JSON 复制函数。第五阶段在复制前按原生名称生成 49 项分类回读，陆上与水上运输分别返回，手榴弹只在配备分类返回一次。缺失值保持缺失，启动器不会将旧分组别名或默认 false 视为完整确认。
- [test_host_rules.py](test_host_rules.py) 使用外部快照执行原生设置覆盖、查表、同步字段绑定和批次序列化入口。JSON、字符串存储、分配器、设置资产与输入批次使用测试数据。测试不包含游戏渲染和网络复制。
- [test_host_request_native.py](test_host_request_native.py) 执行随附 TONGA 的真实 JSON 解析器、对象复制与查询、命令分派及房主快照代码，再执行 BFV 设置导出和绑定。测试重现旧 JSON `false` 在进入房主处理前抛出 `parse_error.101`，并覆盖字符串格式的开房、规则更新、44 个布尔项全禁、数值边界及非法字符串。仅模拟 CRT 和游戏资产边界，不访问真实连接或游戏进程。原先的 JSON 替身测试无法覆盖这个解析缺陷。

```powershell
python tools/TongaLanPatch/test_host_request_native.py --game-snapshot <BFV3635338离线快照路径>
```

## 离线桩测试

`test_lan_runtime.c` 直接链接 `lan_runtime.c`，用伪造的运行时 root/session 验证：

- host/client 角色与 key/IV/server id 写入；
- host 服务器名和 client `IP:端口` 的 std::string 目标匹配（含 SSO 与指针模式）；
- 过期、缺失、目标不匹配时回退到原始 worker；
- `.NET` 启动器侧生成的文件与运行时桩的 312 字节布局一致。

```powershell
D:\path\to\w64devkit\bin\gcc.exe -O2 -mno-red-zone -fno-stack-protector -fno-ident `
  -o tools\TongaLanPatch\test_lan_runtime.exe `
  tools\TongaLanPatch\lan_runtime.c tools\TongaLanPatch\test_lan_runtime.c
$env:APPDATA = 'C:\temp\LanRuntimeTestAppData'
tools\TongaLanPatch\test_lan_runtime.exe
```

预期最后一行：`runtime LAN stub tests passed`。测试只在临时目录读写自己生成的 `TONGA\lan-mode.bin`，不访问网络、BFV、EAAC 或真实 TONGA 服务。

## 离线验证范围

- 离线验证覆盖：基线哈希校验、输出 PE 结构、`.tglan` 节、两个 LAN `lea` 目标、两个设置执行 `lea` 目标、无新增绝对重定位、C 桩的 host/client/回退/过期/目标匹配逻辑，以及 GameSettings 降序树、bool/int/float 写入和回退逻辑；`.tglan` 虚拟/原始节大小、`SizeOfCode`、`SizeOfImage`、两个设置调用点和 `mainsettings` 序列化调用目标会由 `build_gamesettings_runtime.py` 回读。
- `.tglan` 代码未生成 `.pdata`/`.xdata`。专长重置及部署修复会调用游戏原有处理函数，跨帧异常展开缺少该部分栈展开信息。
- 该补丁依赖 V9 的具体 RVA 和 BFV GameSettings 树地址；升级基线或 BFV 版本时必须重新逆向确认 `root`、session、worker、导入槽位、GameSettings 树/节点布局与字符串排序，并同步更新 `build_lan_runtime.py`、`build_talent_reset.py` 和 `build_gamesettings_runtime.py` 中的常量。GameSettings 节点名和类型同时以 `Gameplay/GameRemixerDatabase` 的资产清单核对。

## 许可与来源

`Tonga.dll` 是第三方运行时文件。本目录只包含针对该基线的补丁源码与构建脚本；再分发或修改 `Tonga.dll` 前请确认已获得项目方的许可。

## 1.3.17 独立字段适配

第五阶段替换第三阶段的分类回读，直接按原生节点输出 49 项。第三阶段源码与固定哈希保持原样，其历史 47 项、运输逻辑与及重复手榴弹回读均不参与最终第五阶段回读。

最终字段分组为兵种 4、配备 10、其他 12、规则 5、载具 5、武器 13。两个运输节点分别读取，配备总开关和爆炸物加入配备分组，手榴弹只输出一次。缺失节点省略，禁止用 false 代替缺失。

启动器只发送这 49 个 GameSettings 键，全部请求标量继续使用字符串。旧命令名仅用于导入迁移，准备阶段单独使用房间的 m_DisablePreRound。完整字段表与单位见 [服务器设置字段映射](../../docs/服务器设置字段映射.md)。

## 玩家队伍同步

[build_roster_runtime.py](build_roster_runtime.py) 在第五阶段输出上追加 [roster_runtime.c](roster_runtime.c)。输入为大小 9,444,352 字节、SHA-256 `829184EA035F9F5C5160D59ED409E3D88C9DBDF840A200019D44167EDA0B6CE5` 的运行时；输出大小仍为 9,444,352 字节，SHA-256 为 `B24A57F8C12DE822741BDB439D25D09A0E83700AE5800801B5E17F8FB349C27A`。

- `playerstats` 的发送函数 RVA `0x264180` 有三条调用路径。`0x26A403` 路径原本就在统计消息后发送同一玩家的 `switchteam`；`0x269D4E` 和 `0x26AA78` 只发送统计。补丁将后两条调用改接 `roster_stats_via_rsi`，先执行原统计发送，再从同一玩家对象读取当前 `m_TeamId`，调用现有 `switchteam` 发送函数 RVA `0x2675A0`。
- `switchteam` 完成发送后的 RVA `0x267795` 原指令改为进入 `roster_after_team_send`。补发的发送会在这里直接走函数正常收尾返回，不输出“assigned to team”日志，也不调用被包装的原生换边函数；正常游戏换边路径保持原行为。
- 补发只使用当前线程标记；`.tgstate` 尾部最后 8 字节保存拥有补发的线程 ID，不新增绝对重定位或节。构建脚本校验两条统计调用路径、发送后入口、原始字节、输出大小与最终哈希。
- 离线测试：`gcc -O2 -Wall -Werror -o <临时exe> tools/TongaLanPatch/test_roster_runtime.c` 后运行，预期输出 `roster runtime hook tests passed`。测试覆盖先统计后补发、当前线程标记、空玩家、空名称和非法队伍编号。补丁不修改 `playerstats` 格式、不新增启动器命令，也不改变正常 `switchteam`、`removeplayer` 的处理。

## 运行时阵营读取

[build_factions_runtime.py](build_factions_runtime.py) 在第六阶段输出上追加 [factions_runtime.c](factions_runtime.c)。输入为大小 9,444,352 字节、SHA-256 `B24A57F8C12DE822741BDB439D25D09A0E83700AE5800801B5E17F8FB349C27A` 的运行时；输出为大小 9,447,424 字节、SHA-256 `4068668BC5E91D9CB248EF2E42B07852157638E1F13C4387AD27BAEFBDE08914` 的运行时。本次构建使用 w64devkit GCC 14.2.0；不同编译器版本可能生成不同字节。构建脚本校验完整输入哈希、两处调用点的原始指令与目标、PE 节布局和允许变更的字节范围；注入代码只使用 RIP 相对重定位，不新增 IAT 或基址重定位。

```powershell
python -B tools\TongaLanPatch\build_factions_runtime.py `
  --base <verified-roster-Tonga.dll> `
  --output <verified-factions-Tonga.dll> `
  --compiler <path-to-x86_64-w64-mingw32-gcc.exe>
```

- 服务端 ScriptManager 的插件加载调用点 RVA `0x262DC2`（原目标 `0x2ED9B0`）改接 `fac_script_manager_ready_hook`。原加载完成后，管理器已发布到运行时根对象，钩子创建新的 Lua 线程并设置 sandbox、`REALM` 和 `SCRIPT_NAME`，再以运行时自带的 Luau 编译、加载及调用接口安装只读辅助脚本。脚本订阅 `Level:Loaded` 和 `Player:LevelLoaded`，从 `Game:GetMapName()`、`ResourceManager:SearchForDataContainer` 和 `LevelData` 进入 `LevelDescription.Components`，匹配 `typeInfo.name == 'VeniceGameplayLevelDescriptionComponent'` 后读取 `DefaultTeam1Faction`、`DefaultTeam2Faction`。
- 辅助脚本通过 C 回调把关卡路径和两个数值写入 `.tgstate` 尾部新增的零初始化状态。`clientstate` 构造时的 `json_copy` 调用点 RVA `0x168FA`（原目标 `0x0FBE50`）改接 `fac_clientstate_hook`；只有缓存有效且当前 JSON 的 `m_Level` 与缓存关卡在 ASCII 不区分大小写下相等时，才向待复制对象添加整数 `m_Team1Faction`、`m_Team2Faction`。其他地图、加载阶段或缓存失效时不添加字段，启动器回退中性队伍编号。
- 补丁不输出本地化阵营名称，也不修改地图、会话、LAN、设置、玩家统计或报名流程；数值到阵营名称的映射由启动器本地化目录负责。

实机验证在 BFV 3635338 和随附运行时上完成：进入 Arras 时 `clientstate` 返回 `m_Team1Faction=3`、`m_Team2Faction=2`，切换到 Iwo Jima 后更新为 `m_Team1Faction=4`、`m_Team2Faction=1`，与游戏内实际队伍阵营一致；EAAC 与临时 `lan-mode.bin` 在验证结束后均已恢复。

## 载具自定义

第八阶段 [build_vehicle_appearance.py](build_vehicle_appearance.py) 只接受第七阶段的输出（9,447,424 字节，SHA-256 `4068668BC5E91D9CB248EF2E42B07852157638E1F13C4387AD27BAEFBDE08914`）。脚本校验三处原调用或跳转目标，在 `.tglan` 追加 [vehicle_appearance.c](vehicle_appearance.c)，在 `.tgstate` 末尾保留独立计数，并限制可改动的字节范围。使用 Windows x64 的 Clang 18.1.8 连续两次构建得到相同的 9,449,984 字节，SHA-256 为 `0D9714E6859C47C3626999B1F91B75903DC99C5DEBE08B5033BB90D2F3CC16B3`。

```powershell
python -B tools\TongaLanPatch\build_vehicle_appearance.py `
  --base <verified-factions-Tonga.dll> `
  --output <verified-vehicle-Tonga.dll> --compiler clang
```

- **列表**。第七阶段实机观察到涂装、机鼻图案、炮塔装饰、底盘装饰的输入分别为 15、17、10、10 条，四页输出均为 0。它们共用控件 `0x0A0CD912` 和类型 `BFUIVehicleAppearanceInstanceObjectList`。只扩展 V9 在 RVA `0x88F10C` 的未匹配分支。匹配后沿用原有请求编号、绑定和消息检查，失败时由 BFV 原筛选器决定可显示的条目。成功消息、无效绑定和无结果时保留原处理。
- **保存**。RVA `0x88F3D6` 处的分派在 V9 配装锁内核对原生更新结果。仅处理 `UIVehicleAppearanceSlot_` 下的 `Body`、`Dressing`、`LaunchTube`、`MuzzleBrake`、`CamoDressing`，其余字段继续走原逻辑。旧版 V6 读档会拒绝含未知字段的整个文件，因此复用其记录布局、校验和双文件轮写方式，另用 `TVA1` 标识及 `%LOCALAPPDATA%\TongaPilot\VehicleAppearance-A.bin`、`VehicleAppearance-B.bin`。运行时使用启动器已创建的本地目录，路径无效时跳过保存。
- **恢复**。RVA `0x88FA76` 处先执行原库存校验，再按载具资产 GUID、槽位、目标库存组和资产 GUID 恢复最新有效副本。临时实例编号和指针均不落盘。清除记录覆盖旧选择，房间已有选择优先。匹配不唯一时跳过。使用原生元数据写入函数，不触发网络保存。两份外观存档都失效时保留原文件，士兵配装仍可独立恢复。

## 士兵配装存档迁移

第九阶段 [build_loadout_storage.py](build_loadout_storage.py) 接受上述第八阶段的输出。它校验输入哈希、V6 状态布局和路径初始化位置，在 `.tglan` 追加 [loadout_storage.c](loadout_storage.c)，只替换 V6 首次初始化路径的入口。原来的配装锁、字段编号、校验函数、存档选择和轮写逻辑保持不变。Clang 18.1.8 两次构建的结果一致，大小为 9,451,520 字节，SHA-256 为 `F998B712674812B512BB47E4FB0163CE37C8EA579ED7325BF059AC74BD6DFD92`。

```powershell
python -B tools\TongaLanPatch\build_loadout_storage.py `
  --base <verified-vehicle-Tonga.dll> `
  --output runtime\Tonga.dll --compiler clang
python -B tools\TongaLanPatch\test_vehicle_appearance.py `
  --game-snapshot <verified-BFV-3635338-snapshot>
```

- 新位置为 `%LOCALAPPDATA%\TongaPilot\LoadoutV6-A.bin` 和 `LoadoutV6-B.bin`。两份文件视为一组。任一文件存在时使用本地历史，避免混入旧目录中代次更高的副本。
- 两份都缺失时用原有 V6 读取器校验 `%APPDATA%\TONGA\Profiles` 中的同名文件，先导入最新有效副本。每份先写新目录内的临时文件并回读校验，再以不覆盖目标的方式改名。旧文件始终只读。两份都缺失时可从空配装开始，读取受阻或没有有效的现存旧档时保留原件并停止本次导入。
- [离线测试](test_vehicle_appearance.py) 使用 Unicorn 2.1.4 和与 [原生限制测试](test_restrictions_native.py) 相同的已校验 BFV 快照。15 项载具及配装回放覆盖列表筛选、换房、模拟重启、坏档回退和两类存档隔离。9 项迁移回放覆盖首次读取、先修改后读取、本地优先、损坏或不可读的文件、中断重试、备用副本失败和目标文件并发创建。旧版读取器也已在离线回放中成功读取新版写出的 V6 存档。

## 火线风暴热身名单

第十阶段 [build_firestorm_runtime.py](build_firestorm_runtime.py) 校验第九阶段产物和 `PlayerManager` 注册表，在 `.tglan` 末尾追加 [firestorm_runtime.c](firestorm_runtime.c)。构建脚本调整注册调用的相对目标、末段和对应 PE 长度字段，并在校验原指令后将玩家状态重播的队伍编号上限从 16 扩展到 64。当前构建得到 9,460,224 字节文件，SHA-256 为 `3D0AB35C5A45DA2DC400D6D9C844D786918A1FD409CDB7413F33A1C7C2536C7F`，并允许纯 Bot 热身名单在达到房间门槛后触发原生倒计时。

```powershell
python -B tools\TongaLanPatch\build_firestorm_runtime.py --base .\Tonga-v9.dll --output .\Tonga-v10.dll --compiler clang
clang -O2 -Wall -Werror -fno-strict-aliasing tools\TongaLanPatch\test_firestorm_runtime.c -o "$env:TEMP\test-firestorm.exe"
& "$env:TEMP\test-firestorm.exe"
python -B tools\TongaLanPatch\test_firestorm_native.py --runtime .\Tonga-v10.dll --snapshot .\bfv-runtime.bin
```

最后一项离线回归使用 Unicorn 2.1.4 和本地同版本代码副本（SHA-256 `B4A6DF1EDED0CF5B4C0AECBAbDC69586FC916919C470251C41E08C404593BAE8`）。仓库不分发游戏代码。测试从编译后的方法注册入口开始，在模拟的服务器、玩家、消息订阅和时钟环境中运行游戏的名单增删、热身判定和计时函数。三种模式均覆盖开关组合、人数不足、满员触发、后续补员缩短计时、重复调用和撤销。另行执行服务器的队伍比较和友军伤害开关分支，检查相同与不同队伍编号的处理。模拟环境截获两个启动事件和取消事件，不连接真实服务器。

`PlayerManager:SyncFirestormPreRound(0|1)` 仅在服务端使用。前五项返回值保持为状态、原生名单人数、已计入的 Bot 数、当前门槛和倒计时启动标志。其后依次返回地图快进开关、快进人数门槛、快进秒数、当前剩余秒数和已快进标志。状态 1 表示允许登记，2 表示禁用，0 表示当前没有匹配的热身实体，-1 表示游戏代码不匹配，-2 表示游戏未确认房间开关。

- `ServerPlayerCreateMessage` 和 `ServerPlayerEnteredLevelMessage` 是不同事件。运行时在服务器模拟阶段读取当前玩家消息订阅，按实体和监听器类型定位已启用的 `ServerDakarPreRoundEntity`，不保留跨帧实体指针。
- 只处理同一玩家管理器中尚在场的插件创建记录，排除正在删除和游戏不允许参与的条目。调用游戏的名单增删方法，不修改玩家身份或广播模拟进场事件。
- 开关与游戏设置同时生效，真人或 Bot 组成的有效名单达到目标人数时，运行时仅在游戏原生判定期间提供本局就绪状态。已加入的 Bot 即使没有真人也可以组成有效热身名单。原生目标高于 60 时，名单满 60 才把本局实体门槛限制到房间上限。游戏负责计时、事件、网络同步与撤销。普通模式不调用这条路径。
- 倒计时启动后继续读取地图绑定的 `ShouldSkipTimer`、`SkipTimerPlayerCount` 和 `SkipTimerCountdown`。当地图允许快进且后到的玩家使名单达到快进门槛时，再次调用原生判定。仅在名单恰好满 60 人且快进门槛为 61 至 64 时，按 60 人容量适配。仅当地图给出的秒数更短时才调整本局计时，不改共享地图参数。

## 火线风暴散落物

服务端在模拟线程通过 `PlayerManager:ReadFirestormLoot(entity)` 查询当前散落物。该入口仅检查对象是否仍有可领取内容。通过 `PlayerManager:TryFirestormPickup(soldier, entity)` 将单件物资提交给游戏的服务端处理流程。两个参数都使用运行时已有的对象类型和有效期检查。接口不接受地址、坐标、槽位或装备模板。

提交要求地图处于火线风暴、热身已结束且火圈已启用。士兵必须属于当前管理器创建、在场且未排队删除的 Bot，并且存活、未倒地。检查物资类型、使用限制和武器条目，在离开实体注册表锁后复查距离与视线。游戏负责按物品规则判断接收条件、选择槽位、改变库存和处理地面物品。插件不创建网络消息，不写入物品或移除地面实体。

| 返回值 | 说明 |
| --- | --- |
| 1 | 查询通过或请求已交给游戏，实际结果由装备和原物品回读确定 |
| -1、-2、-3 | 代码版本不匹配、模式或阶段不符、士兵不符合条件 |
| -4、-5、-6 | 实体不可用、超距、视线不通或无法检查 |
| -7、-8 | 不支持的类型或禁止拾取、武器条目已空 |

离线结构测试覆盖真人、排队删除、失效引用、重复请求、遮挡和物品组。快照测试从编译后的服务端方法进入游戏的单件拾取分支，覆盖距离、模拟库存拒收、槽位规则以及主武器和副武器条目选择。物理世界、库存接收结果和最终转移由桩模拟。该测试不测量真实客户端同步。

## 火线风暴航线与火圈

服务端插件在模拟线程调用 `PlayerManager:ReadFirestorm()`。该方法从当前玩家消息订阅中匹配活动的 `ServerShrinkingPlayAreaEntity` 和 `ServerDakarManager`，校验实体及监听器类型，离开订阅锁后读取属性。整个调用不修改游戏状态，不向插件返回指针，不保留跨帧实体引用。游戏代码不匹配、非 Dakar 或无服务端上下文时不返回数据。

| 返回项（从 1 开始） | 内容 |
| --- | --- |
| 1–4 | 阶段（0 无有效圈、2 稳定、3 收缩、4 最终）、圈序号、剩余整秒（未知为 -1）、目标圈公布标志 |
| 5–7 | 当前圈 X、Z 与半径，单位为分米 |
| 8–10 | 目标圈 X、Z 与半径，单位为分米。稳定阶段未公布目标时为零 |
| 11 | 运输机生成标志 |
| 12–15 | 航线起点 X、Z 和终点 X、Z，单位为分米 |
| 16–18 | 飞机变换中的平移 X、Y、Z，单位为分米 |

位置越界或非有限数值以 `-999999` 表示。飞机生成标志不能证明座位可用或允许跳伞。插件还检查航线长度、飞机位置、进度、座位和离机结果。

[原生离线测试](test_firestorm_native.py) 使用校验过的游戏代码快照和模拟实体，在原生插值例程中分别执行稳定、收缩过半及最终阶段，检查目标公布、航线属性、时间换算、监听器移除和普通模式隔离。
