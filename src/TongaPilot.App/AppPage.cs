using System;
using System.Drawing;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// A feature page owns its controls and state. The shell only knows this
/// lifecycle contract, not the page's private members.
/// </summary>
internal abstract class AppPage : IDisposable
{
    protected AppPage(string id, string title, ILauncherHost host)
    {
        Id = id;
        Host = host ?? throw new ArgumentNullException(nameof(host));
        View = new LauncherTabPage(title)
        {
            BackColor = Color.Transparent,
            Padding = new Padding(8)
        };
    }

    public string Id { get; }
    public LauncherTabPage View { get; }
    protected ILauncherHost Host { get; }

    /// <summary>The page is part of the RCON-gated feature page set.</summary>
    public virtual bool IsFeaturePage => true;

    /// <summary>
    /// Optional state validation before navigation. Pages that depend on a
    /// live room session override this; the shell never selects a blocked page.
    /// </summary>
    public virtual bool CanEnter(out string? blockedReason)
    {
        blockedReason = null;
        return true;
    }

    public virtual void OnActivated()
    {
    }

    /// <summary>
    /// Optional first-display warm-up for page-owned visual state that is not
    /// covered by the shell's hidden layout/handle/cache prewarm. Called on
    /// the UI thread while the page is still hidden.
    /// </summary>
    public virtual void PrewarmVisuals()
    {
    }

    public virtual void OnDeactivated()
    {
    }

    public virtual void OnFeatureAccessChanged(bool granted)
    {
    }

    public virtual void RefreshLanguage()
    {
    }

    public virtual object? CaptureLanguageState() => null;

    public virtual void RestoreLanguageState(object? state)
    {
    }

    public virtual void OnDpiChanged()
    {
    }

    public virtual void BindFromSettings()
    {
    }

    public virtual void SaveToSettings()
    {
    }

    /// <summary>
    /// Gives a page with unsaved work a chance to confirm or save before the
    /// host window closes. The default keeps the existing unconditional close.
    /// </summary>
    public virtual bool ConfirmClose() => true;

    public virtual void Dispose()
    {
    }

    protected void RunOnUi(Action action)
    {
        if (View.IsDisposed)
            return;

        try
        {
            var root = Host.UiRoot;
            if (root.IsHandleCreated && root.InvokeRequired)
                root.BeginInvoke(action);
            else
                action();
        }
        catch (ObjectDisposedException)
        {
        }
        catch (InvalidOperationException)
        {
        }
    }
}
