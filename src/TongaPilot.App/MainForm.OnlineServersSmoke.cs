using System;
using System.Linq;
using System.Windows.Forms;
using TongaPilot.Core;

namespace TongaPilot;

public sealed partial class MainForm
{
    /// <summary>
    /// Offline probe for the online room list toolbar: the manual link prompt
    /// entry is gone in both languages while the directory actions remain.
    /// </summary>
    private void VerifyOnlineServersToolbar()
    {
        var originalLanguage = LauncherLocalization.CurrentLanguage;
        try
        {
            foreach (var language in new[] { LauncherLocalization.SimplifiedChinese, LauncherLocalization.English })
            {
                LauncherLocalization.SetLanguage(language);
                using var page = new OnlineServersPage(this, new OnlineRoomDetailContext());
                using var view = page.View;
                UiLocalization.Apply(view);
                var controls = RoomControlDescendants(view).ToArray();
                var buttons = controls.OfType<Button>().ToArray();
                if (buttons.Count(button => button.Text == Loc.T("刷新目录")) != 1 ||
                    !controls.OfType<CheckBox>().Any(check => check.Text == Loc.T("自动刷新（30 秒）")))
                {
                    throw new InvalidOperationException(
                        "The online room list must keep its directory refresh and auto-refresh actions.");
                }
                if (buttons.Any(button => button.Text is "打开 TONGA 链接..." or "Open TONGA Link..."))
                {
                    throw new InvalidOperationException(
                        "The online room list must not expose the manual TONGA link prompt button.");
                }
            }
        }
        finally
        {
            LauncherLocalization.SetLanguage(originalLanguage);
        }
    }
}
