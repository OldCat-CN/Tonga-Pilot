using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Single-canvas start page. The hero card, status card, bot card, update card
/// and their buttons are painted into this one control; only the native
/// multiline update-notes editor remains a child window (a controlled hybrid
/// layer for text selection, copy, scrolling and IME).
/// </summary>
internal sealed class StartPageCanvas : Control
{
    private readonly HudSplitButton _startGameButton;
    private readonly Button _startSettingsButton;
    private readonly Button _updateBotsButton;
    private readonly Button _cancelWaitButton;
    private readonly Label _startStatusLabel;
    private readonly Control _startupCleanupSection;
    private readonly Button _cleanupProcessesButton;
    private readonly BotPluginStatusCard _botPluginCard;
    private readonly LauncherUpdateCard _launcherUpdateCard;
    private readonly UiTextBox _notes;
    private readonly List<StartPageButton> _buttons = new();
    private readonly System.Windows.Forms.Timer _animationTimer = new() { Interval = 55 };

    private RectangleF _heroCard;
    private RectangleF _updateCard;
    private RectangleF _heroContent;
    private RectangleF _statusCard;
    private RectangleF _botCard;
    private RectangleF _footer;
    private RectangleF _splitButton;
    private RectangleF _settingsButtonRect;
    private RectangleF _updateBotsButtonRect;
    private RectangleF _cancelWaitButtonRect;
    private RectangleF _techRect;
    private RectangleF _titleRect;
    private RectangleF _versionRect;
    private RectangleF _subtitleRect;
    private RectangleF _dividerRect;
    private RectangleF _instructionRect;
    private RectangleF _statusCaptionRect;
    private RectangleF _statusTextRect;
    private RectangleF _cleanupDividerRect;
    private RectangleF _cleanupLabelRect;
    private RectangleF _cleanupButtonRect;
    private bool _cleanupVisible;
    private float _scale = 1f;
    private StartPageAction? _hoverAction;
    private StartPageAction? _pressedAction;
    private StartPageAction? _focusedAction;

    internal StartPageCanvas(
        HudSplitButton startGameButton,
        Button startSettingsButton,
        Button updateBotsButton,
        Button cancelWaitButton,
        Label startStatusLabel,
        Control startupCleanupSection,
        Button cleanupProcessesButton,
        BotPluginStatusCard botPluginCard,
        LauncherUpdateCard launcherUpdateCard,
        UiTextBox notes,
        Control stateRoot)
    {
        _startGameButton = startGameButton;
        _startSettingsButton = startSettingsButton;
        _updateBotsButton = updateBotsButton;
        _cancelWaitButton = cancelWaitButton;
        _startStatusLabel = startStatusLabel;
        _startupCleanupSection = startupCleanupSection;
        _cleanupProcessesButton = cleanupProcessesButton;
        _botPluginCard = botPluginCard;
        _launcherUpdateCard = launcherUpdateCard;
        _notes = notes;

        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor |
            ControlStyles.Selectable,
            true);
        BackColor = Color.Transparent;
        TabStop = true;
        AccessibleRole = AccessibleRole.Grouping;
        AccessibleName = Loc.T("启动页");

        // Keep the original control tree as a hidden state holder inside the
        // canvas. It must not stay a direct child of the page: its existing
        // preferred size would otherwise keep the page from shrinking.
        stateRoot.Parent?.Controls.Remove(stateRoot);
        stateRoot.Visible = false;
        Controls.Add(stateRoot);
        _notes.Parent?.Controls.Remove(_notes);
        // The original card layout used Dock=Fill. Leaving that on a child of
        // this canvas lets the WinForms layout engine stretch the editor over
        // the whole page during an interactive resize; the canvas positions it
        // explicitly from CanvasNotesBounds instead.
        _notes.Dock = DockStyle.None;
        _notes.Anchor = AnchorStyles.Top | AnchorStyles.Left;
        Controls.Add(_notes);
        _notes.Visible = true;
        _notes.TabStop = false;
        _notes.BringToFront();

        _animationTimer.Tick += (_, _) =>
        {
            if (NeedsAnimation())
                Invalidate();
            else
                _animationTimer.Stop();
        };

        WatchState(stateRoot);
        UiInteractiveResize.Ended += OnInteractiveResizeEnded;
    }

    internal Rectangle SplitButtonScreenBounds =>
        RectangleToScreen(Rectangle.Round(_splitButton));

    /// <summary>
    /// Adds the card backgrounds painted directly by this canvas to the
    /// off-thread card overlay prewarm. The four rectangles use the same
    /// colors and rounding as OnPaint/DrawCardBackground.
    /// </summary>
    internal void CollectOverlayCacheKeys(ICollection<CardOverlayKey> keys)
    {
        if (IsDisposed)
            return;

        Add(_heroCard, Color.FromArgb(178, 2, 9, 16), UiTheme.CardBorder);
        Add(_updateCard, _launcherUpdateCard.CardColor, _launcherUpdateCard.BorderColor);
        Add(_statusCard, UiTheme.PanelSurface, UiTheme.CardBorder);
        Add(_botCard, _botPluginCard.CardColor, _botPluginCard.BorderColor);

        void Add(RectangleF bounds, Color cardColor, Color borderColor)
        {
            var width = Math.Max(3, (int)Math.Round(bounds.Width));
            var height = Math.Max(3, (int)Math.Round(bounds.Height));
            if (width <= 3 || height <= 3)
                return;
            keys.Add(new CardOverlayKey(
                width,
                height,
                DeviceDpi,
                cardColor,
                borderColor,
                ShowDecorations: true));
        }
    }

    internal void FocusStartPrimary()
    {
        Focus();
        _focusedAction = StartPageAction.StartPrimary;
        Invalidate();
    }

    internal void RefreshLanguage()
    {
        Relayout();
        Invalidate();
        UpdateAnimation();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Relayout();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        Relayout();
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UiFonts.SetActiveDpi(DeviceDpi);
        // Refresh the native notes editor and the hidden state tree here as
        // well; do not rely on the form-level DPI handler running before this
        // child event or on WinForms' own font rescale.
        UiFonts.ApplyToTree(this);
        Relayout();
        Invalidate();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UiFonts.ApplyToTree(this);
        Relayout();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var clip = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
        if (clip.Width <= 0 || clip.Height <= 0)
            return;
        CachedSurfacePainter.PaintBackdrop(this, e.Graphics, clip);
        // The notes editor is a transparent child of this canvas. When it
        // repaints its transparent corners, WinForms asks the canvas for the
        // parent background; supply the update-card surface there as well so
        // the cut corners keep matching the card instead of the window image.
        if (e.ClipRectangle != ClientRectangle)
        {
            StartPagePainting.DrawCardBackground(
                e.Graphics,
                _updateCard,
                DeviceDpi,
                _launcherUpdateCard.CardColor,
                _launcherUpdateCard.BorderColor);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        StartPagePainting.DrawCardBackground(
            g,
            _heroCard,
            DeviceDpi,
            Color.FromArgb(178, 2, 9, 16),
            UiTheme.CardBorder);
        StartPagePainting.DrawCardBackground(
            g,
            _updateCard,
            DeviceDpi,
            _launcherUpdateCard.CardColor,
            _launcherUpdateCard.BorderColor);
        StartPagePainting.DrawCardBackground(
            g,
            _statusCard,
            DeviceDpi,
            UiTheme.PanelSurface,
            UiTheme.CardBorder);
        StartPagePainting.DrawCardBackground(
            g,
            _botCard,
            DeviceDpi,
            _botPluginCard.CardColor,
            _botPluginCard.BorderColor);

        DrawHeroText(g);
        DrawHeroButtons(g);
        DrawStatusCard(g);
        _botPluginCard.DrawCanvas(g, _hoverAction, _pressedAction, _focusedAction);
        _launcherUpdateCard.DrawCanvas(g, _hoverAction, _pressedAction, _focusedAction);
        StartPagePainting.DrawSingleLine(
            g,
            Loc.T("RCON // TCP   LAN // UDP 42618   RUNTIME // TONGA.DLL"),
            UiTheme.TechFont,
            Rectangle.Round(_footer),
            UiTheme.TextMuted);
    }

    private void DrawHeroText(Graphics g)
    {
        StartPagePainting.DrawSingleLine(
            g,
            Loc.T("// TONGA-PILOT  //  LAUNCH TERMINAL"),
            UiTheme.TechBoldFont,
            Rectangle.Round(_techRect),
            UiTheme.Accent);
        StartPagePainting.DrawSingleLine(
            g,
            "TONGA-PILOT",
            UiTheme.HeroFont,
            Rectangle.Round(_titleRect),
            UiTheme.TextPrimary,
            TextFormatFlags.Left);
        StartPagePainting.DrawSingleLine(
            g,
            LauncherVersion.Display,
            UiTheme.DisplaySmallFont,
            Rectangle.Round(_versionRect),
            UiTheme.Accent);
        StartPagePainting.DrawSingleLine(
            g,
            Loc.T("Battlefield V 私有服务器启动器"),
            UiTheme.SubtitleFont,
            Rectangle.Round(_subtitleRect),
            UiTheme.TextSecondary);
        StartPagePainting.DrawDivider(g, _dividerRect, _scale);
        StartPagePainting.DrawWrapped(
            g,
            Loc.T("先启动游戏，再进入在线或局域网模式。"),
            UiTheme.SubtitleFont,
            Rectangle.Round(_instructionRect),
            UiTheme.TextPrimary);
    }

    private void DrawHeroButtons(Graphics g)
    {
        StartPagePainting.DrawSplitButton(
            g,
            _splitButton,
            _startGameButton.Text,
            _startGameButton.Enabled,
            _hoverAction == StartPageAction.StartPrimary,
            _hoverAction == StartPageAction.StartDropdown,
            _pressedAction == StartPageAction.StartPrimary,
            _pressedAction == StartPageAction.StartDropdown,
            _focusedAction is StartPageAction.StartPrimary or StartPageAction.StartDropdown,
            _scale);

        if (ControlPrewarm.IsOwnVisible(_startSettingsButton))
        {
            DrawButton(g, _startSettingsButton, _settingsButtonRect, StartPageAction.Settings);
        }
        if (ControlPrewarm.IsOwnVisible(_updateBotsButton))
        {
            DrawButton(g, _updateBotsButton, _updateBotsButtonRect, StartPageAction.UpdateBots);
        }
        if (ControlPrewarm.IsOwnVisible(_cancelWaitButton))
        {
            DrawButton(g, _cancelWaitButton, _cancelWaitButtonRect, StartPageAction.CancelWait);
        }
    }

    private void DrawButton(Graphics g, Button button, RectangleF bounds, StartPageAction action)
    {
        StartPagePainting.DrawStandardButton(
            g,
            bounds,
            button.Text,
            button is UiButton ui ? ui.Variant : UiButtonVariant.Secondary,
            button.Enabled,
            _hoverAction == action,
            _pressedAction == action,
            _focusedAction == action,
            _scale);
    }

    private void DrawStatusCard(Graphics g)
    {
        StartPagePainting.DrawSingleLine(
            g,
            "STATUS",
            UiTheme.TechBoldFont,
            Rectangle.Round(_statusCaptionRect),
            UiTheme.Accent);
        StartPagePainting.DrawWrapped(
            g,
            _startStatusLabel.Text,
            UiTheme.BodyFont,
            Rectangle.Round(_statusTextRect),
            _startStatusLabel.ForeColor);

        if (!_cleanupVisible)
            return;

        StartPagePainting.DrawDivider(g, _cleanupDividerRect, _scale);
        StartPagePainting.DrawWrapped(
            g,
            Loc.T("多次启动失败时可尝试清理；会结束 BFV / EA 后台进程。"),
            UiTheme.BodyFont,
            Rectangle.Round(_cleanupLabelRect),
            UiTheme.TextMuted);
        DrawButton(
            g,
            _cleanupProcessesButton,
            _cleanupButtonRect,
            StartPageAction.CleanupProcesses);
    }

    private void Relayout()
    {
        _buttons.Clear();
        if (IsDisposed)
            return;

        var scale = Math.Max(1f, DeviceDpi / 96f);
        _scale = scale;
        var width = ClientSize.Width - (float)Math.Round(36f * scale);
        var height = ClientSize.Height - (float)Math.Round(26f * scale);
        if (width <= 10f || height <= 10f)
            return;

        var left = 18f * scale;
        var top = 12f * scale;
        var gap = 12f * scale;
        // Keep the update/notes card at a stable logical width so its text
        // wrap, buttons and scrollbar do not jump as the window is resized.
        var rightWidth = Math.Min(460f * scale, Math.Max(0f, width - gap));
        var leftWidth = Math.Max(0f, width - gap - rightWidth);
        _heroCard = new RectangleF(left, top, leftWidth, height);
        _updateCard = new RectangleF(_heroCard.Right + gap, top, rightWidth, height);

        _heroContent = new RectangleF(
            _heroCard.Left + 30f * scale,
            _heroCard.Top + 26f * scale,
            Math.Max(0f, _heroCard.Width - 60f * scale),
            Math.Max(0f, _heroCard.Height - 50f * scale));

        var y = _heroContent.Top;
        var techSize = TextRenderer.MeasureText(Loc.T("// TONGA-PILOT  //  LAUNCH TERMINAL"), UiTheme.TechBoldFont);
        _techRect = new RectangleF(_heroContent.Left, y, _heroContent.Width, techSize.Height);
        y += techSize.Height + 6f * scale;

        var titleSize = TextRenderer.MeasureText("TONGA-PILOT", UiTheme.HeroFont);
        var versionSize = TextRenderer.MeasureText(LauncherVersion.Display, UiTheme.DisplaySmallFont);
        var titleHeight = Math.Max(titleSize.Height, versionSize.Height);
        _titleRect = new RectangleF(_heroContent.Left, y, titleSize.Width, titleHeight);
        _versionRect = new RectangleF(
            _titleRect.Right + 10f * scale,
            y + Math.Max(0f, titleHeight - versionSize.Height - 5f * scale),
            versionSize.Width,
            versionSize.Height);
        y += titleHeight;

        var subtitleSize = TextRenderer.MeasureText(Loc.T("Battlefield V 私有服务器启动器"), UiTheme.SubtitleFont);
        _subtitleRect = new RectangleF(_heroContent.Left, y + 2f * scale, _heroContent.Width, subtitleSize.Height);
        y = _subtitleRect.Bottom + 8f * scale;

        _dividerRect = new RectangleF(_heroContent.Left, y + 2f * scale, _heroContent.Width, 14f * scale);
        y += 28f * scale;

        var instructionWidth = (int)Math.Round(Math.Min(_heroContent.Width, 520f * scale));
        var instructionSize = StartPagePainting.MeasureWrapped(
            Loc.T("先启动游戏，再进入在线或局域网模式。"),
            UiTheme.SubtitleFont,
            instructionWidth);
        _instructionRect = new RectangleF(_heroContent.Left, y, instructionWidth, instructionSize.Height);
        y += instructionSize.Height + 18f * scale;

        var rowX = _heroContent.Left;
        var rowTop = y;
        var rowHeight = 0f;
        RectangleF NextButton(float buttonWidth, float buttonHeight, float gapAfter)
        {
            if (rowX > _heroContent.Left && rowX + buttonWidth > _heroContent.Right + 0.5f)
            {
                y += rowHeight + 8f * scale;
                rowX = _heroContent.Left;
                rowTop = y;
                rowHeight = 0f;
            }

            var rect = new RectangleF(rowX, rowTop, buttonWidth, buttonHeight);
            rowX += buttonWidth + gapAfter;
            rowHeight = Math.Max(rowHeight, buttonHeight);
            return rect;
        }

        var splitSize = new SizeF(
            (UiTheme.LargeButtonMinWidth + UiTheme.SplitArrowWidth) * scale,
            UiTheme.LargeButtonMinHeight * scale);
        _splitButton = NextButton(splitSize.Width, splitSize.Height, 12f * scale);
        var arrowWidth = Math.Max(28f, (float)Math.Round(UiTheme.SplitArrowWidth * scale));
        var splitPrimary = new RectangleF(
            _splitButton.X,
            _splitButton.Y,
            Math.Max(0f, _splitButton.Width - arrowWidth),
            _splitButton.Height);
        var splitArrow = new RectangleF(
            _splitButton.Right - arrowWidth,
            _splitButton.Y,
            arrowWidth,
            _splitButton.Height);
        _buttons.Add(new StartPageButton(StartPageAction.StartPrimary, splitPrimary, _startGameButton.Enabled));
        _buttons.Add(new StartPageButton(StartPageAction.StartDropdown, splitArrow, _startGameButton.Enabled));

        if (ControlPrewarm.IsOwnVisible(_startSettingsButton))
        {
            var size = StartPagePainting.MeasureStandardButton(_startSettingsButton.Text, scale);
            _settingsButtonRect = NextButton(size.Width, size.Height, 8f * scale);
            _buttons.Add(new StartPageButton(StartPageAction.Settings, _settingsButtonRect, _startSettingsButton.Enabled));
        }
        if (ControlPrewarm.IsOwnVisible(_updateBotsButton))
        {
            var size = StartPagePainting.MeasureStandardButton(_updateBotsButton.Text, scale);
            _updateBotsButtonRect = NextButton(size.Width, size.Height, 8f * scale);
            _buttons.Add(new StartPageButton(StartPageAction.UpdateBots, _updateBotsButtonRect, _updateBotsButton.Enabled));
        }
        if (ControlPrewarm.IsOwnVisible(_cancelWaitButton))
        {
            var size = StartPagePainting.MeasureStandardButton(_cancelWaitButton.Text, scale);
            _cancelWaitButtonRect = NextButton(size.Width, size.Height, 8f * scale);
            _buttons.Add(new StartPageButton(StartPageAction.CancelWait, _cancelWaitButtonRect, _cancelWaitButton.Enabled));
        }
        y += rowHeight + 8f * scale;

        var statusTop = y + 6f * scale;
        var statusLeft = _heroContent.Left + 12f * scale;
        var statusWidth = Math.Max(0f, _heroContent.Width - 24f * scale);
        var statusInnerTop = statusTop + 10f * scale;
        var statusCaptionSize = TextRenderer.MeasureText("STATUS", UiTheme.TechBoldFont);
        var statusTextLeft = statusLeft + statusCaptionSize.Width + 12f * scale;
        var statusTextWidth = Math.Max(1f, statusLeft + statusWidth - statusTextLeft);
        var statusTextSize = StartPagePainting.MeasureWrapped(
            _startStatusLabel.Text,
            UiTheme.BodyFont,
            (int)Math.Round(statusTextWidth));
        var statusRowHeight = Math.Max(statusCaptionSize.Height + 2f * scale, statusTextSize.Height);
        _statusCaptionRect = new RectangleF(statusLeft, statusInnerTop + 2f * scale, statusCaptionSize.Width, statusCaptionSize.Height);
        _statusTextRect = new RectangleF(statusTextLeft, statusInnerTop, statusTextWidth, Math.Max(1f, statusRowHeight));

        _cleanupVisible = ControlPrewarm.IsOwnVisible(_startupCleanupSection);
        var statusContentBottom = statusInnerTop + statusRowHeight;
        if (_cleanupVisible)
        {
            var cleanupTop = statusContentBottom + 8f * scale;
            _cleanupDividerRect = new RectangleF(statusLeft, cleanupTop + 2f * scale, statusWidth, 14f * scale);
            var cleanupRowTop = _cleanupDividerRect.Bottom + 6f * scale;
            var cleanupButtonSize = StartPagePainting.MeasureStandardButton(_cleanupProcessesButton.Text, scale);
            var cleanupLabelWidth = Math.Max(1f, statusWidth - cleanupButtonSize.Width - 12f * scale);
            var cleanupLabelSize = StartPagePainting.MeasureWrapped(
                Loc.T("多次启动失败时可尝试清理；会结束 BFV / EA 后台进程。"),
                UiTheme.BodyFont,
                (int)Math.Round(cleanupLabelWidth));
            _cleanupLabelRect = new RectangleF(statusLeft, cleanupRowTop, cleanupLabelWidth, cleanupLabelSize.Height);
            _cleanupButtonRect = new RectangleF(
                statusLeft + statusWidth - cleanupButtonSize.Width,
                cleanupRowTop,
                cleanupButtonSize.Width,
                cleanupButtonSize.Height);
            _buttons.Add(new StartPageButton(
                StartPageAction.CleanupProcesses,
                _cleanupButtonRect,
                _cleanupProcessesButton.Enabled));
            statusContentBottom = Math.Max(_cleanupLabelRect.Bottom, _cleanupButtonRect.Bottom);
        }
        _statusCard = new RectangleF(_heroContent.Left, statusTop, _heroContent.Width, statusContentBottom + 10f * scale - statusTop);
        y = _statusCard.Bottom + 14f * scale;

        var botHeight = _botPluginCard.MeasureCanvas(_heroContent.Width, scale);
        _botCard = new RectangleF(_heroContent.Left, y, _heroContent.Width, Math.Max(0f, botHeight));
        _botPluginCard.LayoutCanvas(_botCard, scale);
        _buttons.AddRange(_botPluginCard.CanvasButtons);
        y += _botCard.Height + 12f * scale;

        var footerSize = TextRenderer.MeasureText(
            Loc.T("RCON // TCP   LAN // UDP 42618   RUNTIME // TONGA.DLL"),
            UiTheme.TechFont);
        _footer = new RectangleF(
            _heroContent.Left,
            _heroContent.Bottom - footerSize.Height,
            _heroContent.Width,
            footerSize.Height);

        _launcherUpdateCard.LayoutCanvas(_updateCard, scale);
        _buttons.AddRange(_launcherUpdateCard.CanvasButtons);
        var notesBounds = _launcherUpdateCard.CanvasNotesBounds;
        _notes.Visible = notesBounds.Width > 2f && notesBounds.Height > 2f;
        if (_notes.Visible)
        {
            var target = Rectangle.Round(notesBounds);
            if (UiInteractiveResize.IsActive && _notes.Width > 2 && _notes.Height > 2)
            {
                // Keep the native overlay's size fixed while dragging; moving
                // it does not require the EDIT to reflow or repaint its plate.
                // The final bounds are applied from UiInteractiveResize.Ended.
                if (_notes.Location != target.Location)
                    _notes.Location = target.Location;
            }
            else if (_notes.Bounds != target)
            {
                _notes.Bounds = target;
            }
        }

        if (_focusedAction is { } focused && !IsEnabled(focused))
            _focusedAction = FirstEnabledAction();
        UpdateAnimation();
    }

    private void WatchState(Control root)
    {
        foreach (Control child in root.Controls)
        {
            if (child is LauncherUpdateCard updateCard)
            {
                // The update card raises StateChanged once after its complete
                // visual transition. Watching its internal labels as well
                // caused several synchronous relayouts and native-EDIT resizes
                // for a single status change.
                updateCard.StateChanged += OnCanvasStateChanged;
                continue;
            }

            child.TextChanged += OnCanvasStateChanged;
            child.VisibleChanged += OnCanvasStateChanged;
            child.EnabledChanged += OnCanvasStateChanged;
            child.ForeColorChanged += OnCanvasStateChanged;
            if (child is BotPluginStatusCard botCard)
                botCard.StateChanged += OnCanvasStateChanged;
            WatchState(child);
        }
    }

    private void OnCanvasStateChanged(object? sender, EventArgs e)
    {
        if (IsDisposed)
            return;
        Relayout();
        Invalidate();
        UpdateAnimation();
    }

    private void OnInteractiveResizeEnded(object? sender, EventArgs e)
    {
        if (IsDisposed)
            return;
        Relayout();
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiInteractiveResize.Ended -= OnInteractiveResizeEnded;
            _animationTimer.Stop();
            _animationTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private bool NeedsAnimation() =>
        _launcherUpdateCard.CanvasNeedsAnimation || _botPluginCard.CanvasNeedsAnimation;

    private void UpdateAnimation()
    {
        if (IsDisposed)
            return;

        var shouldRun = NeedsAnimation() && Visible && IsHandleCreated;
        if (_animationTimer.Enabled == shouldRun)
            return;
        if (shouldRun)
            _animationTimer.Start();
        else
            _animationTimer.Stop();
    }

    private StartPageAction? HitTest(Point point)
    {
        for (var i = _buttons.Count - 1; i >= 0; i--)
        {
            var button = _buttons[i];
            if (button.Enabled && button.Bounds.Contains(point))
                return button.Action;
        }
        return null;
    }

    private bool IsEnabled(StartPageAction action)
    {
        foreach (var button in _buttons)
        {
            if (button.Action == action)
                return button.Enabled;
        }
        return false;
    }

    private StartPageAction? FirstEnabledAction()
    {
        foreach (var button in _buttons)
        {
            if (button.Enabled)
                return button.Action;
        }
        return null;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Enabled)
            return;
        var action = HitTest(e.Location);
        if (action == _hoverAction)
            return;
        _hoverAction = action;
        Cursor = action is not null ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_pressedAction is not null)
            return;
        if (_hoverAction is null)
            return;
        _hoverAction = null;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Enabled || e.Button != MouseButtons.Left)
            return;
        var action = HitTest(e.Location);
        if (action is null)
            return;
        Focus();
        _hoverAction = action;
        _pressedAction = action;
        Capture = true;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left)
            return;
        var action = _pressedAction;
        _pressedAction = null;
        if (Capture)
            Capture = false;
        if (action is { } pressed && HitTest(e.Location) == pressed)
        {
            _focusedAction = pressed;
            InvokeAction(pressed);
        }
        Invalidate();
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture && _pressedAction is not null)
        {
            _pressedAction = null;
            Invalidate();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UpdateAnimation();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        _focusedAction ??= StartPageAction.StartPrimary;
        if (!IsEnabled(_focusedAction.Value))
            _focusedAction = FirstEnabledAction();
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        _focusedAction = null;
        _hoverAction = null;
        Invalidate();
    }

    private bool IsInputKeyCore(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        return key is Keys.Enter or Keys.Space || (key == Keys.Down && (keyData & Keys.Alt) != 0) || key == Keys.F4;
    }

    protected override bool IsInputKey(Keys keyData) =>
        IsInputKeyCore(keyData) || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!Enabled || e.Handled)
            return;

        if ((e.Alt && e.KeyCode == Keys.Down) || e.KeyCode == Keys.F4)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            InvokeAction(StartPageAction.StartDropdown);
            return;
        }

        if (e.KeyCode is Keys.Enter or Keys.Space)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (_focusedAction is { } action)
                InvokeAction(action);
        }
    }

    protected override bool ProcessDialogKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (Focused && key == Keys.Tab && _buttons.Count > 0)
        {
            var backwards = (keyData & Keys.Shift) != 0;
            var current = _focusedAction;
            var index = -1;
            if (current is { } action)
            {
                for (var i = 0; i < _buttons.Count; i++)
                {
                    if (_buttons[i].Action == action)
                    {
                        index = i;
                        break;
                    }
                }
            }

            var start = index < 0 ? (backwards ? _buttons.Count : -1) : index;
            for (var i = start + (backwards ? -1 : 1);
                 i >= 0 && i < _buttons.Count;
                 i += backwards ? -1 : 1)
            {
                if (!_buttons[i].Enabled)
                    continue;
                _focusedAction = _buttons[i].Action;
                Invalidate();
                return true;
            }
        }
        return base.ProcessDialogKey(keyData);
    }

    private void InvokeAction(StartPageAction action)
    {
        switch (action)
        {
            case StartPageAction.StartPrimary:
                _startGameButton.PerformPrimaryAction();
                break;
            case StartPageAction.StartDropdown:
                _startGameButton.PerformDropDownAction();
                break;
            case StartPageAction.Settings:
                PerformButton(_startSettingsButton);
                break;
            case StartPageAction.UpdateBots:
                PerformButton(_updateBotsButton);
                break;
            case StartPageAction.CancelWait:
                PerformButton(_cancelWaitButton);
                break;
            case StartPageAction.CleanupProcesses:
                PerformButton(_cleanupProcessesButton);
                break;
            case StartPageAction.BotCheck:
            case StartPageAction.BotUninstall:
                _botPluginCard.PerformCanvasAction(action);
                break;
            case StartPageAction.UpdateCheck:
            case StartPageAction.UpdateRelease:
            case StartPageAction.UpdateNow:
            case StartPageAction.UpdateCancel:
                _launcherUpdateCard.PerformCanvasAction(action);
                break;
        }
    }

    private static void PerformButton(Button button)
    {
        if (button is UiButton uiButton)
            uiButton.PerformCanvasAction();
    }
}
