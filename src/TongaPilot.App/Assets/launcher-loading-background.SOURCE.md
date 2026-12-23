# launcher-loading-background.png

- 用途：0.27.4 起紧凑启动加载窗口（`LauncherLoadingView`）的 2× 背景，对应 560×300 逻辑尺寸。
- 来源：由仓库已有的 `launcher-background.png`（BFV 背景）覆盖裁剪后，叠加与 `LauncherBackdrop` 同风格的深色遮罩、HUD 网格、扫描线、内框、角标和中心刻度导出；未引入新的外部素材。
- 维护：不包含启动器图标、文字或动画元素；这些由 `LauncherLoadingView` 实时绘制。若调整主背景视觉风格，应同步评估此派生图。不要替换为需要同步解码 1920×1080 原图的加载路径。
