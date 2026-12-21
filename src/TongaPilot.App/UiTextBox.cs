using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TongaPilot;

/// <summary>
/// Single-line text box with a native cue banner. WinForms'
/// <see cref="TextBox.PlaceholderText"/> invalidates its own window twice while
/// handling WM_PAINT, so an empty, unfocused field keeps repainting itself and
/// the transparent page behind it. The native EM_SETCUEBANNER renders the same
/// hint without that loop.
/// </summary>
internal sealed class UiTextBox : TextBox
{
    private const int EmSetCueBanner = 0x1501;
    private string _hintText = string.Empty;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

    /// <summary>
    /// Hint shown while the field is empty and unfocused. Only single-line
    /// fields are supported by the native cue banner.
    /// </summary>
    public string HintText
    {
        get => _hintText;
        set
        {
            value ??= string.Empty;
            if (string.Equals(_hintText, value, StringComparison.Ordinal))
                return;

            _hintText = value;
            ApplyHintText();
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyHintText();
    }

    private void ApplyHintText()
    {
        if (IsDisposed || !IsHandleCreated)
            return;

        // wParam = 0 mirrors PlaceholderText: hide the cue while focused.
        SendMessage(Handle, EmSetCueBanner, IntPtr.Zero, _hintText);
    }
}
