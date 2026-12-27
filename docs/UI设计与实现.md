# Tonga-Pilot 界面设计与实现

当前版本：`1.4.1`（最新 release 为 `1.4.0`）。正式前端已从 WinForms 更换为 **WinUI 3 / XAML**，界面继续沿用原 Tonga-Pilot 的深色 HUD / Sci-Fi FUI 风格、导航结构和页面布局；不是 Fluent 设置页式的重新设计。

## 1. 技术基线与边界

- App 项目：.NET 8、`net8.0-windows10.0.19041.0`、`win-x64`、最低系统 `10.0.17763.0`（Windows 10 1809）；WinUI 3 与文字渲染来自 Windows App SDK 1.8 的 `Microsoft.WindowsAppSDK.WinUI 1.8.260803003` 与 `Microsoft.WindowsAppSDK.DWrite 1.8.25122902` 组件包（app-local 自包含，不含元包的 AI/ML/Widgets 载荷）。
- 页面全部为 XAML `UserControl` + ViewModel；旧 WinForms 控件、GDI 自绘画布与隐藏状态宿主已移除。渲染/输入框架变为 WinUI 3，但页面尺寸比例、内容顺序、标题/技术标记、按钮位置与主要配色沿用旧界面。
- 共享 `Controls/HudFrame` 以 WinUI 矢量 `Path` 重新实现旧 HUD 切角外形：卡片和按钮可分别指定切角大小，自动绘制填充、1px 青蓝描边、内描边、角标与侧边强调线；内容层按 Padding 内缩，不依赖 WinForms/GDI。
- Core 不依赖 UI；Application 不依赖 WinUI/WinForms/WPF、页面或 DispatcherQueue；App 只负责 WinUI 外壳、平台适配和 XAML 绑定。

## 2. 窗口与 HUD 外壳

- 默认窗口约 1280×820、最小 1040×680 逻辑像素，按当前 DPI 换算为物理尺寸后在主显示器工作区居中并限制大小；`WM_GETMINMAXINFO` 的 `ptMinTrackSize` 随 DPI 换算。每个新窗口按主显示器工作区限制最大跟踪尺寸。
- `Window.ExtendsContentIntoTitleBar = true`；顶部为 **36px 透明 HUD 指令轨**（`AppTitleBar`）。空余的左侧为 `DragRegion` 可拖动区域（可双击最大化），右侧在系统最小化/最大化（还原）/关闭按钮之前放置右对齐的 `ActionBar`：全部上下文命令与「返回」按钮都属于同一个右对齐按钮行；最右保留系统窗口控制与 Snap Layouts。没有传统标题栏品牌块、应用图标标题或 NavigationView 侧边栏。
- 背景为 `Assets/launcher-background.png`（BFV 原画裁剪铺满），其上叠加与原 HUD 相同的多层蓝黑暗角遮罩（横向 scrim、纵向底部暗角、斜向 holo 色偏）与 `Assets/hud-overlay.png`（青蓝网格、扫描线、外框线、左上/右下括号、顶/底刻度、右侧标尺、中心准星）。背景固定在窗口坐标，所有页面与卡片保持透明或半透明以透出原画。
- 右上 `ActionBar` 内上下文命令按顺序为：`关闭房间`、`返回房间控制台`、`返回主菜单`、`控制台`、`返回启动页`，最后是 `返回`；整行与窗口控制按钮留出 RightInset 间距（`AppTitleBar.Padding` 根据标题栏 RightInset 更新）且不会遮挡系统按钮。全部标题栏按钮统一使用无边框的 `TongaTopBarButton`（`#E8FAFF` 白色文字、14px、透明背景、无切角外框）；系统最小化/最大化/关闭图标保持原生样式。每个按钮按 `ShellViewModel` 的可见条件显示，不显示时指令轨仍保留窗口拖动区和窗口控制。`NavigationHistory` 同时记录 Start/MainMenu 作为上一页（到达 Start/MainMenu 时再清空栈），所以从启动页进入设置/帮助时即使尚未连接也显示右上「返回」；从主菜单进入设置/帮助时上一页是主菜单，只显示右上的「返回」并隐藏冗余的「返回主菜单」。房间控制页以「关闭房间」代替返回，其余功能页保留上下文返回与「返回主菜单」；加入退房确认、返回启动页清理等行为保持不变。
- 底部状态行（透明背景+青蓝顶部分隔线，上下内边距 2px，整体约 30px 高）左右内边距同为 28px，与页面内容卡片左右边缘对齐；底栏使用负上边距 6px + 下边距 6px 的向上提起布局，不缩减 PageHost 可用高度，把底栏上移到页面底部留白中并在窗口最下方保留 6px 空隙。从左到右：`游戏: 未运行/运行中 PID …/运行中 PID … Tonga.dll/模块不可读`（Success/Error/Warning/Info 对应青绿/红/橙/青，中性为次要色，等宽 Consolas 12）、`控制: 未连接/已连接 host:port/连接已断开`、`启动器版本: v…`、仅图标 GitHub 链接；右侧为无边框文本样式的 `帮助` 按钮、`语言` 标签与唯一的全局语言下拉框：`帮助` 与 `语言` 同为 14px Microsoft YaHei UI（`FontFamily` 显式设为 `TongaBodyFontFamily`），间距 8px；`StatusActionStack` 使用 `Margin="0,0,0,3"` 把右侧三项整体上提，使 14px 文字与左侧 12px 状态/版本行的墨迹中心线和下拉框文字同高（1920×1230 实测中心相差不超过 1.5 物理像素）；下拉框宽 112、高 26、左右内边距 6/2，内容垂直居中，不再贴近窗口右边缘或显得过高。目录状态只显示在在线房间列表页工具栏。
- 固定深色 HUD 外观：不使用 Mica/Fluent 卡片皮肤、系统浅色主题或主题切换器。`ThemeService` 只保证 `ElementTheme.Dark`、无系统 backdrop 并应用窗口按钮颜色；旧 `settings.json` 的 `theme` 字段仍可读写以保持数据兼容，但不改变 HUD 外观，也不再出现在状态栏。

## 3. HUD 视觉 tokens

- 背景回退：`#02070C`；主文字 `#E8FAFF`；次要文字 `#B0DCE9`；弱化文字 `#7EAABC`；强调/霓虹青 `#00E0F4`、悬停 `#68F2FF`、边框 `#5CEAFF`；成功 `#5CF2C3`、错误 `#FF6377`、警告 `#FFCB7D`。
- 卡片：半透明近黑蓝 `#C2020910`（嵌套软卡片 `#96020B13` / 面板 `#CA03111B`），1px 青蓝边框 `#7E00CEE8`；由 `HudFrame` 矢量绘制左上/右下切角（大卡默认 Cut=16、嵌套卡 Cut=12、规则/预览行 Cut=6）、内描边、右上/左下角标与侧边强调线；默认内边距 22,20,22,20、卡片间距 14。共享样式为 `TongaCard`（TargetType `controls:HudFrame`）、`TongaCardSoft`。页面卡片与 MainMenu/StartPage 的嵌套卡均已换用该控件。
- 按钮：普通按钮深蓝面 `#0D1B26`、1px 边框 `#659CB4`、悬停 `#0C2E3C`/亮青边、按下 `#071923`、禁用 `#08161F`/暗字 `#466676`；主按钮使用旧青绿半透明面 `#3000A6BF`、悬停 `#5200A1B9`、按下 `#46005A6E`、亮青边框、白字；危险按钮暗红面。全部按钮的 `ControlTemplate` 使用 `HudFrame` 矢量切角（普通 Cut=10、主按钮 Cut=11），以 `VisualState` 切换 `Fill/Stroke`；保留 16px 左右内边距、32px 最小高度与系统焦点框。`Button` 隐式样式和 `AccentButtonStyle` 都来自 `App.xaml` 的 HUD 模板，不叠加 Fluent 圆角灰色皮肤。`HudFrame.StrokeThickness=0` 时不绘制外描边，`TongaPlainButton` 使用无框模板；底部 `帮助` 使用该样式，不再出现切角外框。
- 输入/选择：TextBox/PasswordBox/NumberBox 使用 `TextControl*` 资源映射为 `#040E16` 近黑输入面、`#2D687D` 边框、聚焦 `#061D28`/`#7DF6FF`、白字、青蓝选择高亮；全局 `ControlCornerRadius`/`OverlayCornerRadius` 设为 0，避免默认 Fluent 圆角；原生 TextBox/PasswordBox 的内层模板仍由 WinUI 绘制（允许的细微差异）。所有 `ComboBox` 已替换为 `Controls/HudComboBox`（继承 WinUI ComboBox，保留全部选择/键盘/可访问性行为，并通过 `DefaultComboBoxStyle` 派生样式获得原有外观）：在下拉展开时仅移除 `Opened` 的 SplitOpen 故事板（**保留 `Closed` 故事板**，ComboBox 需要其 Completed 回调才真正关闭 Popup、恢复选中值并允许再次打开），打开/窗口尺寸变化时按 `ActualHeight + 2` 设置模板 `Popup.VerticalOffset` 并订阅 `LayoutUpdated` 在内部重新排布后再次抬高到输入框下方 2px。WinUI 在打开期间会用 `SetContentPresenter(-1)` 清空字段显示；`HudComboBox.ShowSelectedValue` 在打开后把当前选项的显示文本镜像回模板 `ContentPresenter`（`DisplayMemberPath` 取属性，无该路径时使用 `ToString()`），因此原字段保留当前语言/模式/地图文本；关闭时 native 的 `FinishClosingDropDown` 恢复原内容并关闭 popup。语言、模式/分组、地图、刷新率、网卡、分页、Bot 范围及规则分类/所有其他下拉共用 `#06131C` 不透明底色、`#9E00D5EA` 1px 青色矩形边框（无切角、无圆角）、`#00E0F4` 选中指示条、深青悬停/选中面与白字；`ComboBoxItem` 派生样式把 `CornerRadius` 压为 0 并保留 1px `#7DF6FF` 焦点环。`ShellViewModel.OnLanguageChanged` 不再替换 `LanguageOptions` 列表（原生语言名称不变），避免 ComboBox 的 ItemsSource 重置使选择回退到第一项；LAN 网卡与在线筛选在本地化重建列表后显式通知 `SelectedAdapterIndex`/`SelectedStatusIndex` 重新读取当前项。日志/轮换/技术标记用 Consolas；正文 Microsoft YaHei UI；标题/主菜单/按钮标题用 Bahnschrift。
- 复选框：全局 `CheckBox` 隐式样式改用 `TongaCheckBoxTemplate`，取代 WinUI 默认亮蓝方块。18×18 的 `HudFrame` 小方框 Cut=4、深色面 `#071923`、1px 次要青蓝边 `#659CB4`；Checked 切换为 `#5200A1B9` 深青面并显示白色矢量勾，Indeterminate 显示短横，PointerOver/Pressed 切换亮青描边、Disabled 降低透明度，并保留系统焦点框。设置页自动检查更新/显示密码、在线列表自动刷新、在线开房保存默认、主机设置标记与规则面板全部 `CheckBox` 共用这一模板。
- 文本层级：`TongaPageTitle` 为 Bahnschrift 30 Bold（旧页面标题规格），`TongaPageSubtitle` 14 弱化色，`TongaSectionTitle` Bahnschrift 16 SemiBold，`TongaBody` 14 主色，`TongaSecondary` 13 次要色，`TongaCaption` Consolas 12 弱化色，`TongaTechLabel` Consolas 12 Bold 强调青色。同行混排的字段标签/数值使用 `TongaInlineLabel`/`TongaInlineValue`（在 `TongaCaption`/`TongaBody` 基础上统一 `VerticalAlignment=Center`），同字号行（如 Bot 本地/最新）也显式中线对齐，避免小字号标签贴顶。

## 4. 页面标题与导航

- 每个页面保留旧头部：左侧页面标题（`TongaPageTitle`），其右侧（或下方）显示青蓝等宽技术标记 `TechMarker`（来自 `LocalizedViewModelBase`）；旧实现中有技术标记的页面继续显示：主菜单 `// COMMAND DECK`、在线房间设置 `// ONLINE ROOM SETUP`、在线房间详情 `// ONLINE ROOM DETAIL`、房间控制台 `// ROOM CONSOLE`、局域网房间设置 `// LAN ROOM SETUP`、局域网房间详情 `// LAN ROOM DETAIL`、局域网房间控制 `// LAN ROOM CONTROL`、地图轮换 `// MAP ROTATION`、帮助 `// PLAYER GUIDE`。启动页的技术标记在 Hero 内（见下）。其他页面保持只有标题+副标题。
- 解锁后没有侧边栏：进入主菜单，通过「在线对战 / 局域网对战」双战区和右侧「更多工具」卡进入功能页；在线/局域网流程、房间控制页的工具入口和顶部上下文命令进入相应页面。所有导航仍经 `ShellViewModel.NavigateAsync` 与 `LauncherAccessPolicy`。
- 页面内容根边距统一使用 `TongaPagePadding`（28,18,28,22）；控制台/列表/帮助/启动页使用 `TongaPagePaddingFooter`（28,18,28,20）。这保留了旧外壳的 6px 外圈留白并进一步避开 WinUI HUD 背景外框，左右均不少于 28 逻辑像素；内容使用全宽而不是居中窄版设置页。共享 `Controls/WrapPanel` 供启动页操作行及在线/局域网房间控制的按钮行在最小窗口宽度下自动换行，不挤压或裁掉按钮。

## 5. 启动页（左自适应 / 右固定 460 HUD 双栏）

- 启动页根 `Grid` 直接使用 `PageHost` 的有限高度，并套用 `TongaPagePaddingFooter`；内层两列为左侧 `*`、右侧固定 460 逻辑像素、列距 12。右栏固定宽度让更新日志换行、按钮和状态位置保持稳定（对应旧布局的稳定右栏约束），窄窗口由左栏承担压缩；两卡等高拉伸至可用高度，卡片填色 `#B2020910`。左卡内边距 30,26,30,24、右卡 18,16,18,14；左卡主体放在内层 `ScrollViewer`（仅在最小窗口/文本放大时滚动正文），底部技术行固定在卡内底部。
- 左卡自上而下：
  1. `// TONGA-PILOT  //  LAUNCH TERMINAL` 技术标记；
  2. 同一行 `TONGA-PILOT` 大标题（Bahnschrift 42 Bold）与右侧版本 `v…`（Bahnschrift 16、强调青，垂直靠底并留 7px 内距）；
  3. `Battlefield V 私有服务器启动器` 副标题、分隔线、`先启动游戏，再进入在线或局域网模式。`；
  4. 操作行使用 `WrapPanel`（横纵间距 8）：自定义 `HudFrame` 分段按钮（青绿主按钮面 Cut=11、最小宽 250/高 54，主按钮「启动游戏」或可复用时的「继续等待」居中显示，右侧 46px 箭头段用 `TongaPlainButton` 打开 HUD 启动方式弹层，中间 1px 青色分隔线）、`设置与诊断`、随有效安装状态切换的 `安装人机插件`/`更新人机插件`、等待期间的 `取消等待`。默认窗口保持单行；窗口缩到最小时自动换行，不裁切按钮；
  5. 嵌套 `STATUS` 面板（`TongaPanelSurfaceBrush`、1px 青蓝边框、内边距 12,10）：左侧 `STATUS` 与右侧状态文本都设置 `VerticalAlignment=Center`，整行垂直居中，状态文本按严重度着色；等待时下方有不定长进度条；故障处理（清理建议+危险按钮）按条件显示并用细线分隔；
  6. 嵌套 Bot 插件卡（`TongaCardSoftBrush`）：顶行左侧 `BOT PLUGIN` 技术标记、右侧检查/一键按钮+危险卸载；下一行 `本地`/`最新` 均用 14px 正文字号并垂直居中，发现更新时 `最新` 提交变绿并在右侧显示上箭头；状态行按 `Bot.StatusSeverity` 着色，详情/进度按条件显示。恢复旧版卡片结构，不再同时显示“人机插件”标题与底部重复技术标记；
  7. 底部技术行 `RCON // TCP   LAN // UDP 42618   RUNTIME // TONGA.DLL` 固定在左卡底部。
- 右卡自上而下：
  1. `// UPDATE FEED` 技术标记；`启动器更新` 标题（22px）与右侧检查更新按钮同行居中；
  2. 单行版本区 `当前 v… → 最新 v…`（标签与 18px Bahnschrift 版本值均垂直居中），最右侧状态徽标（待检查/检查中/已是最新/有新版本/失败等）按 `Update.StateSeverity` 着色；
  3. 左侧来源标识（Consolas 13 弱化色）+ 右侧打开发布页按钮（不依赖清单，始终可用；更新操作运行中禁用），下方细分隔线；
  4. 更新日志标题+右侧更新时间；可选回退提示；日志正文由 `LauncherReleaseManifest.ResolveNotes(当前界面语言)` 选择（优先 `notesI18n` 当前语言，其次本地化中文、旧版 notes、英文及其他语言）。`LauncherUpdateService` 订阅 `LocalizationService.LanguageChanged`：即时在缓存清单上重新选择、解析当前语言的日志并通知界面，无需重新联网或重新检查更新。`ReleaseNotesMarkdown.Parse` 在 Core 中把受限 Markdown 子集编译为不可变的 `ReleaseNotesDocument`：支持标题、段落、无序/有序列表、行内代码、加粗/斜体、HTTP(S) 链接、引用块、围栏代码块与分隔线；原始 HTML 不作为标记执行，非 HTTP(S) 链接与图片降级为普通文字或不加载的替代文本。与当前版本标题等价的一级标题自动省略，语言或日志变化时重建文档并回到顶部；
  5. 深色只读日志框（`TongaInputSurfaceBrush`，保留选择/复制/滚动）位于 `*` 行，随右卡剩余高度伸缩，由 `Controls/ReleaseNotesView` 用原生 WinUI 控件排版：H2 使用 15px Bahnschrift（中文回退微软雅黑 UI）SemiBold、2px 青色竖条与 1px 均匀低透明度实线（`TongaReleaseNotesRuleBrush`，`#3800E0F4`，不渐变、不显示分组计数）；正文为 14px 微软雅黑 UI、列表/段落行高 22（引用 21）与 `TongaReleaseNotesTextBrush #D9EDF4`；无序列表为 4px 菱形标记、16px 悬挂缩进，有序列表保留等宽数字，嵌套项按级缩进；行内代码去掉反引号并显示为 Consolas 12.5 高亮块，左右内边距 5、上下内边距 0，并以 `TranslateTransform.Y=4` 的视觉偏移与中文行盒垂直居中（超过 44 字符时退化为可换行等宽文本）；粗体、斜体与 HTTP(S) 链接映射为行内 run，链接点击经 `LauncherUpdateService.OpenNotesLinkAsync` 再次校验后交给现有对话框服务；引用块、围栏代码块和分隔线使用原生块。仅当还有下方内容时显示 30px 的底部渐隐，滚动到底部后隐藏；
  6. 底部固定状态区：状态文本/详情/进度（按状态严重度着色）、立即更新/取消下载按钮、常驻退出游戏与重启提示`更新前请完全退出 Battlefield V；更新完成后启动器会自动重启。`。空闲时不再在日志框下方重复显示“检查更新后在此显示版本更新日志。”占位句。
- 启动页不显示帮助按钮、GitHub、长协议说明或 EAAC 块（帮助/GitHub 在状态栏，协议说明在设置页）；不恢复侧边栏、横向导航或现代设置页外观。
- 启动方式弹层改为自定义 `Flyout`（`TongaFlyoutPresenterStyle` 去掉 Fluent 弹层底/边框/内边距，内容使用 `TongaPopupSurface`：360px 宽、`#FF06131C` 矩形底、1px 青色边、无切角无圆角），不再使用系统 `MenuFlyout`。内容与原版菜单一致：标题「选择启动方式」；`TongaLaunchOptionRadio` 自定义单选行（18px 环槽内绘制 16px 青色圆环与 8px 选中圆点，悬停/按下/禁用/焦点均为 HUD 样式）分别显示「通过 Steam 启动」+`steam://run/1238810`、「通过 EA 启动」+`origin://launchgame/196216`、「自定义」+ URI 输入框（placeholder `例如：steam://run/1238810`）。当前方式显示「默认」徽标；Steam 不可用时该行禁用、选中态回退到 EA 并在底部显示原因。点击 Steam/EA 立即保存并收起；点击自定义或输入框 Enter 校验并保存，空/非法时聚焦输入框且保持原选项；弹层关闭时持久化有效 URI。原先按钮下方的重复自定义 URI 面板已移除，统一在弹层内编辑，中英文均使用已有本地化文案。

## 6. 主菜单（原 COMMAND DECK）

- 标题行「主菜单」+ `// COMMAND DECK` 技术标记；下方为原说明「选择对战方式。在线模式使用 TONGA 服务，局域网模式通过本地网络发现房间。」。
- 下方 `70*` / `30*` 两列：左侧是「双战区 / Dual Theaters」甲板。它按联机方式分为在线（青色）与局域网（薄荷绿）两栏，宽度 `1.19*` / `1*`、列距 14、最小高度 620，撑满右侧工具栏的整列高度；右侧栏保持原结构。两栏均使用 `TongaTheaterFrame`（切角 18、1px 主题描边、共享 HUD 角标/侧边强调线）、纵向三段式布局与带低透明巨大 `ONLINE` / `LOCAL` 水印的背景：在线面 `TongaTheaterOnlineFaceBrush`（`#061D2A → #041620 → #020E17`），LAN 面 `TongaTheaterLanFaceBrush`（`#061B25 → #04151D → #020D15`）。
- 每个战区顶部是 `01 // ONLINE THEATER` / `02 // LAN THEATER` 技术标记与简短网络标签，紧接 44 / 39px 的「在线对战」/「局域网对战」Bahnschrift SemiBold 标题、`TongaSecondary` 说明和左侧地球 / 节点网络轨道插画（108 / 98 的矢量 `Viewbox` 与低透明同心环）；右上角另有 `TONGA // LINK 01` / `LOCAL // LINK 02` 全大写 HUD 微标记。`LanLinkCaption` 的右外边距为 1，给约 97 逻辑像素的标签留足宽度，首字母 L 完整显示。
- 动作按「先创建、后加入 / 浏览」排列并用整块可点的大按钮承载，不再出现“卡片里再套按钮”。在线区是「创建在线对战」「加入在线对战」，局域网区是「创建局域网对战」「浏览局域网对战」；顺序与原动作集合一致，仅从行优先改为按战区归组。主按钮使用 `TongaTheaterOnlinePrimaryButton` / `TongaTheaterLanPrimaryButton` 的亮青 / 亮薄荷渐变、深墨字 `#021820` 和 84px 最小高度；次按钮使用 `TongaTheaterOnlineSecondaryButton` / `TongaTheaterLanSecondaryButton` 的深色玻璃面 `TongaTheaterSecondaryFaceBrush`、主题描边与 76px 最小高度。四个动作标题均使用 `DualTheaterActionTitleStyle` 的 Bahnschrift **Bold**（主按钮 23、次按钮 21，次按钮字号用于给英文长标题留出宽度），说明文字保持常规字重。四个按钮共用 `TongaTheaterActionButtonTemplate`（`HudFrame` Cut=12；PointerOver 轻提亮、Pressed 压暗、Disabled 降透明，保留系统焦点框），内容包含线性图标、标题、说明与箭头，`AutomationProperties.Name` 绑定原动作标题。
- 每个战区动作下方是 `NETWORK PROFILE // ONLINE ROUTE` / `LOCAL ROUTE` 三列技术参数条（在线：ENDPOINT TONGA SERVICE、DIRECTORY PUBLIC LIST、FLOW HOST / JOIN；LAN：BROADCAST LOCAL NETWORK、TRANSPORT UDP 42618、SCOPE PRIVATE SUBNET），底部固定 `TONGA // ONLINE DIRECTORY` / `LAN // UDP 42618` 行与 `COMMAND DECK // 01/02`。这些技术条在窄窗纵向堆叠时仍保持完整的三列。
- 响应式：`MainMenuPage` 的 `SizeChanged` / `Loaded` 在可用宽度小于 1250 逻辑像素时将两个战区从左右两栏切为上下两行（在线在上、LAN 在下，页面根仍使用现有 `ScrollViewer` 纵向滚动），并把右侧工具栏改为顶部对齐的自然高度；正常宽度保持左右并排。断点从 1210 调整到 1250 是为了保证加粗后的英文 `Browse LAN Matches` 在宽屏最后一档仍有约 4 逻辑像素余量，不截断末尾的 s；进入堆叠档后标题采用整个左侧宽度。该切换只调整布局属性，不改变导航、命令或按钮的可用性。
- 右侧 `COMMAND // TOOLS` 工具栏卡（`#AA020A11`、内边距 14,16,14,14，拉伸为整列高度）：技术标记、分隔线、「更多工具」弱化标签、分隔线，以及 `Bot 行为`、`控制台`、`设置与诊断` 三个高 40 的左对齐 HUD 按钮（纵向排列，间距 8）。不再放房间控制台、地图轮换、服务器设置等不可直达入口。

## 7. 设置、帮助与功能页布局

- **设置与诊断**：标题行右侧（底部对齐、12px 间距）直接显示说明文案「配置启动器行为、游戏路径、连接参数与诊断信息。」，不再单独占一行；窄宽度时说明省略显示。标题行使用 `Margin="0,-6,0,0"` 上移 6px，状态卡上边距 22、首个主卡上边距 8，使标题向上收紧同时让标题与下方卡片多留出约 8px 间距（1920×1230 实测标题墨迹上移 9px，主卡只下移 3px）。随后按原顺序分卡：启动器更新、环境与连接、操作、路径信息。字段仍按原标签-控件行布局；宽窗口不再居中为窄设置卡。全部字段、校验、保存/导入/断开/打开目录/协议说明等行为保持在原位置语义。
- **帮助**：原左主题列表（在线联机/局域网联机/游戏房间设置/人机控制，宽 200）+ 右侧可滚动卡片正文；标题右侧 `// PLAYER GUIDE`。
- **在线房间设置 / 局域网房间设置**：恢复旧版满高双栏布局：根 Grid 首行是标题+技术标记（不再把说明长期放在标题下），第二行 `54*` / `46*` 两列填满剩余高度；左侧房主参数卡 `Padding=18,14`，卡内顶部为原说明文字，内部 ScrollViewer 承载可滚动表单；右侧服务器规则卡 `Padding=14,12`，内部列表独立滚动。`HostSettingsEditor` 恢复旧版左标签/右控件两列：标签列固定 170px、单行字段垂直居中（服务器名、加入密码、游戏模式两级下拉同排、地图、最大玩家数、兵力值、回合时间、刷新率、模式标志）；模式/地图提示跨两列，奇数值为 120px 左对齐数字框，滑块+右对齐百分比，模式标志使用可换行复选框；`LanHostPage` 的「局域网网卡」也沿用 170px 标签列与同行「刷新网卡」。技术标记仍为 `// ONLINE ROOM SETUP` / `// LAN ROOM SETUP`。
- **房间控制台 / 局域网房间控制**：`54*` / `46*` 两列，左侧房主控制卡，右侧 `PlayerRosterPanel`；顶部上下文「关闭房间」「返回房间控制台」沿用旧行为；技术标记 `// ROOM CONSOLE` / `// LAN ROOM CONTROL`。
- **在线/局域网房间详情**：`52*` / `48*` 两列（房间参数与操作卡在左，公共规则/广播信息与名单在右）；技术标记 `// ONLINE ROOM DETAIL` / `// LAN ROOM DETAIL`；在线/局域网详情仍按原内容顺序。
- **在线房间列表 / 局域网房间列表**：标题+目录状态、工具栏、筛选/查询、原列结构列表与分页底部行；列表行保留 64 逻辑像素高、地图缩略图 80×45 与主次文字结构。缩略图解析使用独立的展示别名，仅影响资源文件名：`MP_Escaut_US` 复用 `MP_Escaut.jpg`、`MP_Hannut_US` 复用 `MP_Hannut.jpg`、`MP_GOps_Chapter2_Arras` 复用 `MP_Arras.jpg`；别名不改变可选关卡路径、显示名或阵营归属，未知地图不按显示名猜测图片。行的底色/分隔线映射为深色 HUD 面板；在线与局域网不同列数不变。在线目录改为分阶段懒加载：`TongaApiClient.GetServerPageAsync(page, pageSize)` 读取单页并返回校验后的分页元数据；`OnlineServersViewModel.RefreshAsync` 先显示第 1 个目录页（`DefaultPageSize=50`，即 50 项，按房间号去重）并立即重建筛选/分页，随后在后台顺序读取第 2..N 页，**不设页数上限**，直到服务端 `hasNext=false`/分页自然结束，每到达一页只扩展已加载集合和筛选项；当前页房间 ID 未变化时复用已有行，不重建列表/不重新探测延迟。`IsLoading` 期间底部计数显示「加载中...」或「正在加载 {已加载} / {总数} 个房间」，目录副标题同样显示加载进度/加载中；第一页到达后列表即显示且可搜索/翻页，后台完成后显示最终「显示 {筛选数} / {已加载} 个房间」和目录页数，后续页失败时保留已加载内容并提示部分加载。中英文新增「加载中...」「正在加载 {0} / {1} 个房间」。
- **地图轮换**：`56*`/`44*` 两列，左侧选择器+回合数+添加+多行文本+发送/清空，右侧预览列表；技术标记 `// MAP ROTATION`。
- **服务器设置**：标题后单卡 `ServerRulesPanel` 完整 49 项规则；保留房主门禁与运行时差异说明。房间设置内嵌和完整服务器设置页共用同一 `ServerRulesPanel`：分类改为和旧版一致的无底色横向 `TongaRuleCategoryTab` 单选标签（`兵种 / 配备 / 其它 / 规则 / 载具 / 武器`，激活项白色文字+`#00E0F4` 细下划线，未激活弱化色、透明背景，无按钮切角/填充，窄宽度自动换行）；切换分类通过 `ServerCategoryChoice.IsSelected` 和 `SelectedCategoryIndex` 同步。选项区域不再给每条规则套 `HudFrame` 背景或切角：布尔项为透明背景的两列复选框（每项 250px，可换行），百分比项为透明背景的标签/滑块/数字框三列行；保存按钮使用主按钮强调，载入与恢复默认仍为普通按钮。`ServerRulesViewModel` 额外提供 `BooleanRules`/`PercentRules` 只读分区供视图使用。
- **Bot 行为**：原四组/三范围 20 项参数，滑块/秒输入/默认与待应用标记、实例目录、读取/应用/恢复默认；卡片统一为软 HUD 卡和青蓝边框。
- **控制台**：标题、清空按钮、只读日志框与命令输入行；日志输入使用近黑 HUD 输入样式。
- **跨页对齐复核**：设置页路径行与在线/局域网详情页的参数/广播信息网格统一使用 `TongaInlineLabel`/`TongaInlineValue` 垂直居中；各页状态文本统一绑定 ViewModel 的 `StatusSeverity` 着色；Bot 行为参数标题与变更标记、玩家面板标题/人数、在线详情玩家标题与摘要等混排行都显式 `VerticalAlignment=Center`。在线/局域网房间控制的工具按钮行与启动页操作行使用 `WrapPanel`，窄窗口换行而不溢出。

## 8. 启动加载窗口与 HUD 弹窗

- **启动加载窗口**：`App.OnLaunched` 先显示独立的无边框 `LoadingWindow`（默认 560×300 逻辑像素，按当前 DPI 放大并按工作区等比钳制、居中、置顶、不出现在切换器），延迟后创建 `MainWindow`。主窗口构造期即应用固定深色主题并把初始 `StartPage` 加入 `PageHost`，在 `Activate()` 前通过 `DWMWA_CLOAK` 让主窗口不参与 DWM 显示，随后再激活；`Root.Loaded` 后累计两次 `CompositionTarget.Rendering`，在第二次回调中先取消 cloak，再完成首帧信号；加载窗保持置顶，直到该信号完成（`App` 等待 5 秒超时兜底）才关闭。另设 1 秒启动 cloak watchdog：若 Rendering 未到达则取消 cloak 并记警告，避免主窗口永久不可见；cloak 应用或解除失败的 HRESULT 也会记录。这样主窗口在首帧就绪前不会被 DWM 绘制，不再在加载窗周围露出纯黑客户区和系统按钮。`OverlappedPresenter.SetBorderAndTitleBar(false,false)` 之后还会清除 `WS_BORDER`/`WS_DLGFRAME` 非客户区样式、发送 `SWP_FRAMECHANGED`，并在 Windows 11 上设置 `DWMWA_BORDER_COLOR=NONE` 与 `DWMWCP_DONOTROUND`，去掉 WinUI 3 1.6+ 在无边框窗口外留下的 1px 浅色边线；只保留画面内自绘的青色 HUD 外框。窗口内容 `Views/LoadingView` 为 560×300 设计画布 + `Viewbox` 等比缩放，背景使用 `Assets/launcher-loading-background.png`（原紧凑加载背景/HUD 格线），并叠加外框与青色边角、`launcher-icon.png` 图标、`// TONGA-PILOT  //  LAUNCH TERMINAL`、`TONGA-PILOT v…`、`Battlefield V 私有服务器启动器`、分隔线、状态文字“正在加载启动器...”、底部 `TONGA // LAUNCH TERMINAL` / `RUNTIME // TONGA.DLL`。动画由 `LoadingView.Resources` 中唯一的 `LoadingAnimation` Storyboard（`RepeatBehavior="Forever"`）驱动：固定 262° 的圆环弧放入 21×21 宿主 Grid，通过 `RotateTransform.Angle` 从 0 到 360、`Duration="0:0:1.5"` 循环旋转；扫描段使用固定 98px 的 glow/mid/core 三层线条，通过 `TranslateTransform.X` 从 0 到 386、`Duration="0:0:0.75"`、`AutoReverse="True"` 与 `SineEase`（`EaseInOut`）在轨道内往返，保持原来的 1500ms 周期和余弦式速度曲线。两者只动画 `RenderTransform` 子属性，属于 WinUI 独立动画，由合成器线程运行，不再由 UI 线程的 `DispatcherQueueTimer` 每 40ms 重建 `PathGeometry` 或修改 `Line.X1/X2`；因此主窗口同步构造期间圆环和扫描线仍继续运动。`Loaded` 调用 `Begin()`，`Unloaded` 调用 `Stop()`，`LoadingWindow.Closed` 调用 `StopAnimation()`；静态弧几何只在构造时创建一次。
- **HUD 弹窗**：`Platform/HudDialogHost` 是挂载在 `MainWindow` 根层之上的全窗模态 overlay，取代系统 `ContentDialog`。背景为半透明深色遮罩；居中圆角资源为 0 的 `HudFrame` 面板带有青色描边、可随消息级别切换的角标（信息/询问青、警告橙、错误红）、38px 高的 Bahnschrift 粗体标题与右上关闭 `X`、青蓝标题分隔线。消息使用 Microsoft YaHei UI 白字（输入提示为次要色），长文本在框内滚动；按钮为 `HudFrame` 切角按钮，右对齐并从右到左为「主操作 → 次操作 → 取消」，危险确认的主按钮为暗红 danger 样式且默认焦点/Enter/Esc 落在取消。
- `WinUiDialogService` 支持消息（确定）、危险/普通确认、1–3 项选择（序号与取消 -1）、文本/密码输入（自动聚焦、Enter 提交、Esc/关闭取消）、以及不可关闭的阻塞进度（执行完成或异常都会关闭）。弹窗宽度统一收紧：消息/确认/选择 500px、输入 440px、阻塞进度 **360px**（原为 620/480/540px）；进度弹窗不再把文字、圈和长线纵向堆在大片留白中，改为紧凑的状态行：28px `ProgressRing` 在左、左对齐的 13.3px 消息在右（`Grid 28 + *`，间距14，可滚动上限160px），下方是 `width-80`（最小200px）的4px进度线，深青低透明轨道与强调色动态指示段叠放，`StackPanel` 上下/左右留白收紧为8,10,8,10。消息/确认的普通内容布局、按钮区和单信号量串行化、任意线程调度回 UI、关闭恢复焦点、原生文件/剪贴板/URL 能力均不变。

## 9. 交互、主题、可访问性与线程

- 对话框为上述 HUD overlay（串行队列、默认安全焦点、危险确认默认取消），文件/文件夹选择器、剪贴板、URL 打开由 `WinUiDialogService` 实现；所有控件是真实 WinUI 控件，支持键盘 Tab/方向键/Enter/Esc、鼠标、触摸与文本选择，不恢复旧 GDI 命中测试。
- 固定深色 HUD；不提供浅色/跟随系统或主题切换入口，不使用 Mica。高对比度下系统标题栏颜色可回退到系统值，应用内容保持高对比文字/描边。允许系统减少动画由原生控件处理，无自绘持续动画循环。
- 语言：底部状态行唯一的语言 `HudComboBox`（简中/English）；`LocalizationService` 事件让所有 ViewModel 与 `LauncherUpdateService` 的当前语言更新日志即时重算文本，不重建页面、未保存草稿、连接或导航历史。技术标记为固定英文 HUD 标记，不随语言翻译。
- UI 对象只在 UI 线程操作；后台服务事件经 `WinUiDispatcher`（DispatcherQueue）回 UI。页面轮询用 `PeriodicTimer` + 生命周期 `CancellationTokenSource`，隐藏/锁定/Dispose 时取消；旧请求按令牌/版本忽略。
- 窗口关闭仍先经被跟踪 BFV 危险确认与所有功能页 `ConfirmCloseAsync`，再异步保存、清会话、恢复 EAAC、释放运行时并只关闭一次；自动更新时跳过用户确认但仍清理。单实例与 `--apply-update` 早于 WinUI/WinRT 初始化分流的行为不变。
- lite 缺少可用 .NET Runtime 时不会进入上述 WinUI 流程：`TongaPilotLauncher.exe` 原生启动壳先显示 Windows 系统任务对话框（非 HUD 自绘），主指令为缺少 x64 .NET Runtime 8+，两个命令链接提供官方 .NET 下载页与 full 发布页，底部使用系统原生的“重试/关闭”按钮（随系统语言本地化）；不额外改写按钮文字，也不显示说明性页脚。点击链接保持对话框并提示已打开浏览器；重试仍缺失时在同一对话框内给出未检测到 x64 Runtime 的说明。提示语言按系统用户默认 UI 语言选择简体中文/英文，运行环境检查通过后仍启动原有 WinUI 流程。

## 10. 本地化与验证

- 中文为源文案；Core `en-US*.json`（含新增 `en-US.ui.json`）提供英文。新增 HUD 标题、介绍、状态与页面标记均已纳入本地化；技术标记固定英文。
- `--ui-smoke-test` 仍隔离临时 `AppPaths`，真实验证 WinUI 窗口、HUD 风格/标题栏拖动区域、启动加载窗口创建与动画计时、启动/设置/帮助页面与语言切换、草稿保持、全部 13 个功能页视图（不导航、不解锁）XAML 构造、固定深色 HUD 及正常关闭；同时校验启动/设置/帮助和全部功能页根 Grid 的左右内边距至少 28 逻辑像素、主菜单双战区的 `OnlineTheaterFrame`/`LanTheaterFrame` 与四个动作 `Button` 存在、底部帮助按钮使用无框 `TongaPlainButton` 模板、底栏左右内边距 28、帮助/语言同字号、语言下拉框高度不大于 28、所有标题栏按钮位于右侧 `ActionBar` 且使用白色无框 `TongaTopBarButton`、HUD CheckBox/RadioButton/Flyout/规则分类标签模板存在、`LanguageCombo` 是 `HudComboBox`。冒烟现在实际打开语言下拉并验证 `Popup.VerticalOffset >= ActualHeight - 0.5`、`Popup.IsOpen`、原 `ContentPresenter` 可见且内容等于当前选项；在弹出期间把 `SelectedIndex` 切到另一语言，关闭后等待 `Popup.IsOpen == false` 并校验索引、`ViewModel.SelectedLanguage` 与字段文本均更新；随后再次打开确认新选中值仍在原字段显示、再次关闭并切回原语言（覆盖 SplitClose 缺失导致卡住、ItemsSource 重置导致回退和字段空白三个回归）。另用 `LanHostViewModel.Host` 验证多变体模式 `HasModeVariants=true`、单变体模式显示占位符并恢复原模式/地图。验证未解锁时设置/帮助返回启动页、返回后按钮隐藏；开发过程中以真实窗口截图核对启动页、设置页、主菜单、中英文局域网房间设置与规则页、底栏、HUD 复选框、启动方式弹层、ComboBox 弹出窗口、阻塞进度弹窗和加载窗口，确认紧凑宽度、原字段值显示、模式占位符和进度轨道可见。不再验证系统/浅色主题切换（界面已固定为旧 HUD 深色）。
- 离线测试 **93 项**（Core 82 + Application 11）继续覆盖门禁、会话、更新与数据兼容；`LanguageSupport` 补充双战区主菜单新增中英文文案断言；`ApplicationUpdateNotesFollowLanguage` 验证缓存清单切换中英文时 `NotesDocument` 立即跟随且不回退提示，并验证 `OpenNotesLinkAsync` 只放行 HTTP(S)、拒绝 `javascript:` 与相对地址；新增 Core `release notes markdown subset` 覆盖标题去重、列表、粗体/斜体、行内代码保护、安全链接、引用、围栏代码块、分隔线、CRLF 与未闭合标记的降级；`ApplicationReleasePageDoesNotDependOnManifest` 验证无缓存/无清单时更新页会直接配置仓库的 Releases 页面；既有 API 测试补充 `GetServerPageAsync(1)` 的页数据/分页元数据验证。应用层回归继续验证人机插件顶部按钮随安装状态和语言切换，以及导航历史 Start/MainMenu 返回、跳过失效历史等行为。UI 冒烟在启动页确认 `UpdateNotesView` 已绑定，并构造临时 `ReleaseNotesView` 探针核对 H2、列表、行内代码块的实际原生渲染与共用纯色分隔线资源；HUD/目录/更新日志改动不改协议或业务语义。
