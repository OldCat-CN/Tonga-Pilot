using System;
using System.Drawing;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Central visual tokens and control styling for the dark HUD / Sci-Fi FUI
/// launcher theme. Neon cyan lines, cut corners, technical markers and
/// translucent plates are derived from these tokens so the background image
/// stays visible through every page.
/// </summary>
internal static class UiTheme
{
    public static readonly Color WindowFallback = Color.FromArgb(2, 7, 12);

    public static readonly Color TextPrimary = Color.FromArgb(232, 250, 255);
    public static readonly Color TextSecondary = Color.FromArgb(176, 220, 233);
    public static readonly Color TextMuted = Color.FromArgb(126, 170, 188);
    public static readonly Color Success = Color.FromArgb(92, 242, 195);
    public static readonly Color Error = Color.FromArgb(255, 99, 119);
    public static readonly Color Warning = Color.FromArgb(255, 203, 125);
    public static readonly Color LightSurfaceInk = Color.FromArgb(18, 38, 48);

    public static readonly Color Accent = Color.FromArgb(0, 224, 244);
    public static readonly Color AccentHover = Color.FromArgb(104, 242, 255);
    public static readonly Color AccentPressed = Color.FromArgb(0, 167, 188);
    public static readonly Color AccentBorder = Color.FromArgb(92, 234, 255);
    public static readonly Color HoloBlue = Color.FromArgb(66, 145, 255);
    public static readonly Color AccentSoft = Color.FromArgb(34, 0, 157, 186);
    public static readonly Color PrimarySurface = Color.FromArgb(48, 0, 166, 191);
    public static readonly Color PrimaryHover = Color.FromArgb(82, 0, 161, 185);
    public static readonly Color PrimaryPressed = Color.FromArgb(70, 0, 90, 110);

    public static readonly Color SecondarySurface = Color.FromArgb(13, 27, 38);
    public static readonly Color SecondaryHover = Color.FromArgb(12, 46, 60);
    public static readonly Color SecondaryPressed = Color.FromArgb(7, 25, 35);
    public static readonly Color SecondaryBorder = Color.FromArgb(101, 156, 180);

    public static readonly Color DangerSurface = Color.FromArgb(45, 11, 18);
    public static readonly Color DangerHover = Color.FromArgb(84, 17, 28);
    public static readonly Color DangerPressed = Color.FromArgb(58, 10, 16);
    public static readonly Color DangerBorder = Color.FromArgb(255, 107, 127);

    public static readonly Color InputSurface = Color.FromArgb(4, 14, 22);
    public static readonly Color InputSurfaceFocus = Color.FromArgb(6, 29, 40);
    public static readonly Color InputDisabled = Color.FromArgb(7, 16, 23);
    public static readonly Color InputBorder = Color.FromArgb(45, 104, 125);
    public static readonly Color FocusRing = Color.FromArgb(125, 246, 255);

    public static readonly Color CardFill = Color.FromArgb(194, 2, 9, 16);
    public static readonly Color CardFillSoft = Color.FromArgb(150, 2, 11, 19);
    public static readonly Color CardBorder = Color.FromArgb(126, 0, 206, 232);
    public static readonly Color PanelSurface = Color.FromArgb(202, 3, 17, 27);
    public static readonly Color HeaderSurface = Color.FromArgb(8, 26, 37);
    public static readonly Color RowAlternate = Color.FromArgb(6, 19, 28);
    public static readonly Color SelectionBack = Color.FromArgb(11, 65, 81);
    public static readonly Color SelectionBackSoft = Color.FromArgb(11, 43, 55);
    public static readonly Color DisabledText = Color.FromArgb(70, 102, 118);
    public static readonly Color DisabledSurface = Color.FromArgb(8, 22, 31);
    public static readonly Color Separator = Color.FromArgb(54, 110, 130);
    public static readonly Color Glow = Color.FromArgb(72, 0, 224, 244);

    // 统一的字号层级：标题使用带工业感的 Bahnschrift，正文仍使用中文可读的
    // Microsoft YaHei UI；等宽及 HUD 小标记统一使用 Consolas。
    public const string FontFamilyName = "Microsoft YaHei UI";
    public const string MonoFontFamilyName = "Consolas";
    public const string DisplayFontFamilyName = "Bahnschrift";
    public const int StandardButtonMinWidth = 96;
    public const int StandardButtonMinHeight = 32;
    public const int LargeButtonMinWidth = 232;
    public const int LargeButtonMinHeight = 54;
    public const int SplitArrowWidth = 44;
    public const int CommandRailButtonMinWidth = 250;
    public const int CommandRailButtonMaxWidth = 320;
    public const int CommandRailButtonHeight = 40;
    public const int InputHeight = 30;

    // These resolve to pixel-unit fonts for the current monitor's DeviceDpi.
    // Do not assign the point-unit design templates to controls or use them
    // for measuring geometry; see UiFonts for the per-monitor font set.
    public static Font BodyFont => UiFonts.Active[UiFontKind.Body];
    public static Font SubtitleFont => UiFonts.Active[UiFontKind.Subtitle];
    public static Font SectionFont => UiFonts.Active[UiFontKind.Section];
    public static Font PageTitleFont => UiFonts.Active[UiFontKind.PageTitle];
    public static Font HeroFont => UiFonts.Active[UiFontKind.Hero];
    public static Font LargeButtonFont => UiFonts.Active[UiFontKind.LargeButton];
    public static Font MonoFont => UiFonts.Active[UiFontKind.Mono];
    public static Font TechFont => UiFonts.Active[UiFontKind.Tech];
    public static Font TechBoldFont => UiFonts.Active[UiFontKind.TechBold];
    public static Font DisplaySmallFont => UiFonts.Active[UiFontKind.DisplaySmall];
    public static Font LoadingTitleFont => UiFonts.Active[UiFontKind.LoadingTitle];
    public static Font MonoValueFont => UiFonts.Active[UiFontKind.MonoValue];

    private static readonly ConditionalWeakTable<Control, object> StyledControls = new();
    private static readonly ConditionalWeakTable<ListView, ColumnHeader> HeaderFillers = new();
    private static readonly object Marker = new();
    private static readonly PropertyInfo? DoubleBufferedProperty =
        typeof(Control).GetProperty(
            "DoubleBuffered",
            BindingFlags.Instance | BindingFlags.NonPublic);

    // ListView owner-draw runs for every visible row on every scroll frame.
    // Reuse these GDI+ objects instead of allocating per cell (2+ objects per
    // cell) and let the native list control double-buffer row scrolling.
    private static readonly SolidBrush InputSurfaceBrush = new(InputSurface);
    private static readonly SolidBrush RowAlternateBrush = new(RowAlternate);
    private static readonly SolidBrush SelectionBackBrush = new(SelectionBack);
    private static readonly SolidBrush HeaderSurfaceBrush = new(HeaderSurface);
    private static readonly Pen HeaderBorderPen = new(CardBorder, 1f);
    private static readonly Pen RowSeparatorPen = new(Color.FromArgb(42, Accent), 1f);

    /// <summary>
    /// FlowLayoutPanel aligns children to the top of their row. Mixed rows
    /// (labels, inputs and buttons) therefore look offset when their heights
    /// differ. Add balanced top/bottom margins so every child is visually
    /// centered in the tallest row.
    /// </summary>
    public static void CenterFlowChildren(FlowLayoutPanel flow)
    {
        var maxHeight = 0;
        foreach (Control child in flow.Controls)
            maxHeight = Math.Max(maxHeight, child.PreferredSize.Height);

        if (maxHeight <= 0)
            return;

        var rowHeight = maxHeight + 4;
        foreach (Control child in flow.Controls)
        {
            var height = child.PreferredSize.Height;
            var vertical = Math.Max(0, (rowHeight - height) / 2);
            var margin = child.Margin;
            child.Margin = new Padding(margin.Left, vertical, margin.Right, vertical);
        }
    }

    /// <summary>
    /// Places a single control in a table row with vertical centering. Inputs
    /// keep their native height instead of being stretched to the row height.
    /// </summary>
    public static void CenterRowControl(Control control, bool stretchWidth)
    {
        control.Dock = DockStyle.None;
        control.Anchor = stretchWidth
            ? AnchorStyles.Left | AnchorStyles.Right
            : AnchorStyles.Left;
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? subAppName, string? subIdList);

    public static void ApplyToPage(Control page)
    {
        if (page is not Form)
            page.BackColor = Color.Transparent;
        UiFonts.ApplyToTree(page);
        EnableDoubleBuffering(page);
        ApplyTree(page);
    }

    /// <summary>
    /// 为透明容器和自绘控件启用 WinForms 自身双缓冲。这里不使用
    /// WS_EX_COMPOSITED：整窗离屏合成在拉伸时会重绘所有子窗口，帧开销远高于
    /// 每个窗口各自双缓冲。原生输入/下拉/列表控件保留其自身绘制路径。
    /// </summary>
    internal static void EnableDoubleBuffering(Control control)
    {
        if (control is not (TextBoxBase or ComboBox or ListControl or Form))
            DoubleBufferedProperty?.SetValue(control, true);
        foreach (Control child in control.Controls)
            EnableDoubleBuffering(child);
    }

    /// <summary>
    /// Wraps a functional page in a translucent rounded card. The page header
    /// remains outside the card on the start page only.
    /// </summary>
    public static void WrapContentInCard(Panel page)
    {
        if (page.Controls.Count != 1)
            return;

        var content = page.Controls[0];
        var scrollable = content.Dock != DockStyle.Fill;
        page.Controls.Remove(content);

        var card = new LauncherCardPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(22, 20, 22, 20),
            Margin = new Padding(0),
            AutoScroll = scrollable,
            CardColor = CardFill,
            BorderColor = CardBorder
        };

        card.Controls.Add(content);
        page.Controls.Add(card);

        if (scrollable)
        {
            // Keep the rounded card fixed in the viewport and scroll its
            // content instead of scrolling the card itself.
            page.AutoScroll = false;
            UpdateCardScrollRange();

            void UpdateCardScrollRange()
            {
                // 只在滚动范围真正变化时写入；否则每次拉伸都会无意义地触发
                // 自动滚动布局和整张卡片的额外失效。
                var wanted = new Size(0, content.Height + card.Padding.Vertical);
                if (card.AutoScrollMinSize != wanted)
                    card.AutoScrollMinSize = wanted;
            }

            content.SizeChanged += (_, _) => UpdateCardScrollRange();
            card.ClientSizeChanged += (_, _) => UpdateCardScrollRange();
        }
    }

    public static void StylePrimaryButton(Button button)
    {
        StyleButton(button, primary: true, danger: false);
    }

    public static void StyleSecondaryButton(Button button)
    {
        StyleButton(button, primary: false, danger: false);
    }

    public static void StyleDangerButton(Button button)
    {
        StyleButton(button, primary: false, danger: true);
    }

    /// <summary>
    /// 页面内普通按钮的统一尺寸：所有普通/主操作按钮使用相同字号、内边距和最小高度，
    /// 宽度由文字自动决定，切换语言后不会裁切文案。
    /// </summary>
    public static void StyleStandardButton(Button button, bool primary = false, bool danger = false)
    {
        StyleButton(button, primary, danger);
        button.AutoSize = true;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.Font = BodyFont;
        button.Padding = new Padding(16, 5, 16, 5);
        button.MinimumSize = new Size(StandardButtonMinWidth, StandardButtonMinHeight);
        button.Margin = new Padding(0, 2, 8, 2);
    }

    /// <summary>
    /// 启动页主操作等少量强调按钮的统一尺寸。字号层级与普通按钮区分，
    /// 但同一层级的所有按钮保持一致。
    /// </summary>
    public static void StyleLargePrimaryButton(Button button)
    {
        StyleButton(button, primary: true, danger: false);
        button.AutoSize = true;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.Font = LargeButtonFont;
        button.Padding = new Padding(26, 13, 26, 13);
        button.MinimumSize = new Size(LargeButtonMinWidth, LargeButtonMinHeight);
        button.Margin = new Padding(0, 0, 12, 0);
    }

    private static void StyleButton(Button button, bool primary, bool danger)
    {
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.Cursor = Cursors.Hand;

        if (button is UiButton custom)
        {
            custom.Variant = danger ? UiButtonVariant.Danger
                : primary ? UiButtonVariant.Primary
                : UiButtonVariant.Secondary;
            custom.BackColor = Color.Transparent;
            custom.ForeColor = TextPrimary;
            StyledControls.TryAdd(button, Marker);
            custom.NotifyThemeChanged();
            return;
        }

        var normalBack = danger ? DangerSurface
            : primary ? Accent : SecondarySurface;
        var hoverBack = danger ? DangerHover
            : primary ? AccentHover : SecondaryHover;
        var pressedBack = danger ? DangerPressed
            : primary ? AccentPressed : SecondaryPressed;
        var border = danger ? DangerBorder
            : primary ? AccentBorder : SecondaryBorder;

        button.BackColor = normalBack;
        button.ForeColor = TextPrimary;
        button.FlatAppearance.BorderSize = primary ? 0 : 1;
        button.FlatAppearance.BorderColor = border;
        button.FlatAppearance.MouseOverBackColor = hoverBack;
        button.FlatAppearance.MouseDownBackColor = pressedBack;

        if (!StyledControls.TryGetValue(button, out _))
        {
            StyledControls.Add(button, Marker);
            button.EnabledChanged += (_, _) =>
            {
                if (button.Enabled)
                {
                    button.BackColor = normalBack;
                    button.ForeColor = TextPrimary;
                }
                else
                {
                    button.BackColor = DisabledSurface;
                    button.ForeColor = DisabledText;
                }
            };
        }
    }

    private static void ApplyTree(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            switch (child)
            {
                case UiWindowButton:
                    continue;
                case UiTextBox:
                case UiNumericUpDown:
                    // These controls paint their own HUD frame and manage the
                    // native edit child themselves. Styling the nested child as
                    // a generic TextBox would restore its bright Windows border.
                    continue;
                case Button button:
                    EnsureFallbackButtonTheme(button);
                    continue;
                case Label:
                case CheckBox:
                case RadioButton:
                    ApplyTextControl(child);
                    break;
                case TextBoxBase:
                    ApplyTextBox((TextBoxBase)child);
                    continue;
                case ComboBox combo:
                    ApplyComboBox(combo);
                    continue;
                case NumericUpDown numeric:
                    ApplyNumeric(numeric);
                    continue;
                case ListView list:
                    ApplyListView(list);
                    continue;
                case LauncherCardPanel:
                case LauncherTabControl:
                    break;
                case TableLayoutPanel:
                case FlowLayoutPanel:
                case Panel:
                    if (child.BackColor != Color.Transparent)
                        child.BackColor = Color.Transparent;
                    if (child is ScrollableControl { AutoScroll: true })
                        EnableDarkScrollBarTheme(child);
                    break;
            }

            ApplyTree(child);
        }
    }

    private static void EnsureFallbackButtonTheme(Button button)
    {
        if (StyledControls.TryGetValue(button, out _))
            return;

        // A button not created by the shared helpers (for example a future
        // custom dialog) receives the secondary style rather than a bright
        // system button.
        StyleSecondaryButton(button);
    }

    private static void ApplyTextControl(Control control)
    {
        if (IsLightSurface(control.BackColor))
        {
            // An explicit light surface is kept readable rather than being
            // made transparent; normal labels become transparent.
            if (IsLightColor(control.ForeColor))
                control.ForeColor = LightSurfaceInk;
            return;
        }

        control.BackColor = Color.Transparent;
        control.ForeColor = ToThemeForeColor(control.ForeColor);
    }

    private static void ApplyTextBox(TextBoxBase textBox)
    {
        textBox.BorderStyle = BorderStyle.FixedSingle;
        textBox.BackColor = InputSurface;
        // Pure white keeps text legible across themed and unthemed Windows
        // edit controls; the semantic near-white is reserved for labels.
        textBox.ForeColor = Color.White;
        EnableDarkControlTheme(textBox, "DarkMode_CFD");

        if (StyledControls.TryAdd(textBox, Marker))
        {
            textBox.Enter += (_, _) =>
            {
                if (textBox.Enabled)
                    textBox.BackColor = InputSurfaceFocus;
            };
            textBox.Leave += (_, _) => textBox.BackColor = textBox.Enabled ? InputSurface : InputDisabled;
            textBox.EnabledChanged += (_, _) =>
            {
                textBox.BackColor = textBox.Enabled ? InputSurface : InputDisabled;
                textBox.ForeColor = textBox.Enabled ? Color.White : DisabledText;
            };
        }
    }

    internal static void ApplyComboBox(ComboBox combo)
    {
        combo.FlatStyle = FlatStyle.Flat;
        combo.BackColor = InputSurface;
        combo.ForeColor = Color.White;
        EnableDarkControlTheme(combo, "DarkMode_CFD");

        if (StyledControls.TryAdd(combo, Marker))
        {
            combo.DrawMode = DrawMode.OwnerDrawFixed;
            combo.ItemHeight = Math.Max(18, combo.Font.Height + 5);
            combo.FontChanged += (_, _) => combo.ItemHeight = Math.Max(18, combo.Font.Height + 5);
            combo.DrawItem += (_, e) =>
            {
                if (e.Index < 0)
                    return;

                var selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;
                using var brush = new SolidBrush(selected ? SelectionBack : InputSurface);
                e.Graphics.FillRectangle(brush, e.Bounds);
                var text = combo.GetItemText(combo.Items[e.Index]);
                var padding = (int)Math.Round(8f * Math.Max(1f, combo.DeviceDpi / 96f));
                var textBounds = new Rectangle(
                    e.Bounds.X + padding,
                    e.Bounds.Y,
                    Math.Max(0, e.Bounds.Width - padding),
                    e.Bounds.Height);
                TextRenderer.DrawText(
                    e.Graphics,
                    text,
                    combo.Font,
                    textBounds,
                    Color.White,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if ((e.State & DrawItemState.Focus) == DrawItemState.Focus)
                {
                    using var pen = new Pen(FocusRing, 1f);
                    var focus = e.Bounds;
                    focus.Width = Math.Max(0, focus.Width - 1);
                    focus.Height = Math.Max(0, focus.Height - 1);
                    e.Graphics.DrawRectangle(pen, focus);
                }
            };
            combo.Enter += (_, _) => combo.BackColor = InputSurfaceFocus;
            combo.Leave += (_, _) => combo.BackColor = combo.Enabled ? InputSurface : InputDisabled;
            combo.EnabledChanged += (_, _) =>
            {
                combo.BackColor = combo.Enabled ? InputSurface : InputDisabled;
                combo.ForeColor = combo.Enabled ? Color.White : DisabledText;
            };
        }
    }

    private static void ApplyNumeric(NumericUpDown numeric)
    {
        numeric.BackColor = InputSurface;
        numeric.ForeColor = Color.White;
        numeric.BorderStyle = BorderStyle.FixedSingle;
        EnableDarkControlTheme(numeric, "DarkMode_CFD");

        foreach (Control child in numeric.Controls)
        {
            if (child is TextBox textBox)
            {
                textBox.BorderStyle = BorderStyle.None;
                textBox.BackColor = numeric.BackColor;
                textBox.ForeColor = numeric.ForeColor;
            }
        }

        if (StyledControls.TryAdd(numeric, Marker))
        {
            numeric.Enter += (_, _) =>
            {
                if (!numeric.Enabled)
                    return;
                numeric.BackColor = InputSurfaceFocus;
                foreach (Control child in numeric.Controls)
                    if (child is TextBox box)
                        box.BackColor = InputSurfaceFocus;
            };
            numeric.Leave += (_, _) =>
            {
                numeric.BackColor = numeric.Enabled ? InputSurface : InputDisabled;
                foreach (Control child in numeric.Controls)
                    if (child is TextBox box)
                        box.BackColor = InputSurface;
            };
            numeric.EnabledChanged += (_, _) =>
            {
                var back = numeric.Enabled ? InputSurface : InputDisabled;
                numeric.BackColor = back;
                numeric.ForeColor = numeric.Enabled ? Color.White : DisabledText;
                foreach (Control child in numeric.Controls)
                    if (child is TextBox box)
                    {
                        box.BackColor = back;
                        box.ForeColor = numeric.ForeColor;
                    }
            };
        }
    }

    private static void ApplyListView(ListView list)
    {
        list.BackColor = InputSurface;
        list.ForeColor = Color.White;
        list.BorderStyle = BorderStyle.FixedSingle;
        // Native gridlines ignore the owner-drawn palette and arrive as bright
        // white lines. Draw 1px HUD separators in DrawSubItem instead.
        list.GridLines = false;
        EnableDarkControlTheme(list, "DarkMode_Explorer");
        EnableDarkScrollBarTheme(list);

        if (!StyledControls.TryAdd(list, Marker))
            return;

        list.OwnerDraw = true;
        list.DrawColumnHeader += (_, e) =>
        {
            e.Graphics.FillRectangle(HeaderSurfaceBrush, e.Bounds);
            e.Graphics.DrawLine(HeaderBorderPen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
            TextRenderer.DrawText(
                e.Graphics,
                e.Header?.Text ?? string.Empty,
                list.Font,
                e.Bounds,
                TextSecondary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        list.DrawItem += (_, e) =>
        {
            e.DrawDefault = false;
            var background = e.Item?.Selected == true
                ? SelectionBackBrush
                : (e.ItemIndex & 1) == 1 ? RowAlternateBrush : InputSurfaceBrush;
            e.Graphics.FillRectangle(background, e.Bounds);
            e.Graphics.DrawLine(RowSeparatorPen, e.Bounds.Left, e.Bounds.Bottom - 1,
                e.Bounds.Right, e.Bounds.Bottom - 1);
        };
        list.DrawSubItem += (_, e) =>
        {
            var bounds = e.Bounds;
            e.Graphics.DrawLine(RowSeparatorPen, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom);

            var text = e.SubItem?.Text ?? string.Empty;
            var align = ColumnAlignment(list, e.ColumnIndex);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
                        TextFormatFlags.NoPrefix;
            flags |= align == HorizontalAlignment.Right ? TextFormatFlags.Right
                : align == HorizontalAlignment.Center ? TextFormatFlags.HorizontalCenter
                : TextFormatFlags.Left;
            TextRenderer.DrawText(e.Graphics, text, list.Font, bounds, Color.White, flags);
        };

        EnsureHeaderFillerColumn(list);
    }

    /// <summary>
    /// The owner-drawn header only paints real column headers; the unused part
    /// to the right of the last column is left to the native header control and
    /// shows up as a bright white strip under the dark theme. Add an empty
    /// filler column sized to the remaining header width so every pixel of the
    /// header goes through DrawColumnHeader.
    /// </summary>
    private static void EnsureHeaderFillerColumn(ListView list)
    {
        if (list.View != View.Details || list.Columns.Count == 0 ||
            HeaderFillers.TryGetValue(list, out _))
        {
            return;
        }

        var filler = new ColumnHeader { Text = string.Empty, Width = 0 };
        list.Columns.Add(filler);
        HeaderFillers.Add(list, filler);

        list.HandleCreated += (_, _) => FitHeaderFiller(list);
        list.Resize += (_, _) => FitHeaderFiller(list);
        list.ClientSizeChanged += (_, _) => FitHeaderFiller(list);
        list.VisibleChanged += (_, _) => FitHeaderFiller(list);
        list.ColumnWidthChanged += (_, e) =>
        {
            if (HeaderFillers.TryGetValue(list, out var filler) && e.ColumnIndex == filler.Index)
                return;
            FitHeaderFiller(list);
        };
        FitHeaderFiller(list);
    }

    internal static void RefreshListViewHeaderFiller(ListView list) => FitHeaderFiller(list);

    /// <summary>
    /// Number of page-defined columns. The empty header filler column owned by
    /// <see cref="EnsureHeaderFillerColumn"/> is not part of the page's column
    /// schema and must not be counted by DPI/width calculations.
    /// </summary>
    internal static int GetListViewDataColumnCount(ListView list)
    {
        if (list is null || list.IsDisposed)
            return 0;
        return list.Columns.Count - (HeaderFillers.TryGetValue(list, out _) ? 1 : 0);
    }

    internal static bool IsListViewHeaderFiller(ListView? list, int columnIndex)
        => list is not null && !list.IsDisposed &&
           HeaderFillers.TryGetValue(list, out var filler) &&
           filler.Index == columnIndex;

    private static void FitHeaderFiller(ListView list)
    {
        if (list.IsDisposed || !HeaderFillers.TryGetValue(list, out var filler))
            return;

        // Use the client width (which excludes the vertical scrollbar) rather
        // than the native header width: sizing the filler to the header would
        // make the total column width exceed the row area and introduce a
        // horizontal scrollbar. Any header pixels right of this width are in
        // the scrollbar gutter and are not part of the viewport.
        var available = list.ClientSize.Width;
        var otherWidth = 0;
        foreach (ColumnHeader column in list.Columns)
        {
            if (!ReferenceEquals(column, filler))
                otherWidth += column.Width;
        }

        filler.Width = Math.Max(0, available - otherWidth);
    }

    private static HorizontalAlignment ColumnAlignment(ListView list, int columnIndex)
    {
        if (columnIndex >= 0 && columnIndex < list.Columns.Count)
            return list.Columns[columnIndex].TextAlign;
        return HorizontalAlignment.Left;
    }

    internal static void ApplyDarkControlTheme(Control control, string theme)
    {
        if (control is null || control.IsDisposed || !control.IsHandleCreated)
            return;
        try { SetWindowTheme(control.Handle, theme, null); } catch { }
    }

    internal static void ApplyDarkScrollBarTheme(Control control)
    {
        if (control is null || control.IsDisposed || !control.IsHandleCreated)
            return;
        ApplyDarkScrollBarTheme(control.Handle);
    }

    internal static void ApplyDarkScrollBarTheme(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
            return;
        try { SetWindowTheme(hWnd, "DarkMode_Explorer", "ScrollBar"); } catch { }
    }

    /// <summary>
    /// Dark theme for a multiline EDIT window. Passing the "ScrollBar" sub-ID
    /// list to a native multiline edit makes Windows lose the already-painted
    /// text on a partial scroll and repaint only the newly exposed strip, so
    /// text boxes must use the theme without a sub-ID list. The scrollbar is
    /// still painted dark in this form.
    /// </summary>
    internal static void ApplyDarkEditTheme(Control control)
    {
        if (control is null || control.IsDisposed || !control.IsHandleCreated)
            return;
        ApplyDarkEditTheme(control.Handle);
    }

    internal static void ApplyDarkEditTheme(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero)
            return;
        try { SetWindowTheme(hWnd, "DarkMode_Explorer", null); } catch { }
    }

    private static void EnableDarkControlTheme(Control control, string theme)
    {
        control.HandleCreated += (_, _) => ApplyDarkControlTheme(control, theme);
    }

    private static void EnableDarkScrollBarTheme(Control control)
    {
        control.HandleCreated += (_, _) => ApplyDarkScrollBarTheme(control);
    }

    private static Color ToThemeForeColor(Color color)
    {
        // Semantic HUD tokens are intentionally dark enough to fail a naive
        // luminance cutoff, so preserve them explicitly.
        if (color == TextPrimary ||
            color == TextSecondary ||
            color == TextMuted ||
            color == Success ||
            color == Error ||
            color == Warning ||
            color == Accent ||
            color == AccentHover ||
            color == AccentPressed ||
            color == AccentBorder ||
            color == AccentSoft ||
            color == HoloBlue ||
            color == Separator ||
            color == LightSurfaceInk)
        {
            return color;
        }

        if (IsLightColor(color))
            return color;
        if (color == Color.DimGray)
            return TextMuted;
        if (color == Color.FromArgb(55, 65, 81))
            return TextPrimary;
        if (color == Color.ForestGreen)
            return Success;
        if (color == Color.Firebrick)
            return Error;
        return TextPrimary;
    }

    private static bool IsLightSurface(Color color)
    {
        return color.A >= 200 && IsLightColor(color);
    }

    private static bool IsLightColor(Color color)
    {
        var luminance = 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;
        return luminance >= 160;
    }
}
