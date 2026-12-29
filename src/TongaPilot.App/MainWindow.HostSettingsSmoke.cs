using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TongaPilot.Controls;
using TongaPilot.Core;
using TongaPilot.ViewModels;

namespace TongaPilot;

public sealed partial class MainWindow
{
    private async Task VerifyHostSettingsBindingsAsync(FrameworkElement page, ServerRulesViewModel rules)
    {
        if (page.FindName("HostEditorHost") is not ContentControl container ||
            container.Content is not HostSettingsEditor initialEditor)
            throw new InvalidOperationException("The room setup page is missing its host editor.");
        var host = initialEditor.ViewModel;
        var original = host.Read(out _);
        try
        {
            for (var revision = 0; revision < 4; revision++)
            {
                // Reconstruct the editor with the retained draft, as on a return visit.
                var editor = new HostSettingsEditor(host);
                container.Content = editor;
                if (!await WaitForSmokeConditionAsync(() => editor.IsLoaded))
                    throw new InvalidOperationException("The recreated host editor did not load.");
                if (editor.FindName("ServerNameBox") is not TextBox name ||
                    editor.FindName("ServerPasswordBox") is not PasswordBox password ||
                    editor.FindName("RefreshRateBox") is not HudComboBox refreshRate ||
                    editor.FindName("DisablePreRoundBox") is not CheckBox preRound ||
                    editor.FindName("SpectatorBox") is not CheckBox spectator ||
                    editor.FindName("UseProxyBox") is not CheckBox proxy)
                    throw new InvalidOperationException("A room setting is missing its bound control.");
                var enabled = revision % 2 == 0;
                name.Text = "Offline room " + revision;
                password.Password = enabled ? "offline-test-password" : "";
                refreshRate.SelectedIndex = revision % 3;
                preRound.IsChecked = enabled;
                spectator.IsChecked = !enabled;
                proxy.IsChecked = enabled;
                if (!await WaitForSmokeConditionAsync(() =>
                        host.ServerName == name.Text && host.ServerPassword == password.Password &&
                        host.SelectedRefreshRateIndex == refreshRate.SelectedIndex &&
                        host.DisablePreRound == enabled && host.IsSpectator == !enabled && host.UseProxy == enabled))
                    throw new InvalidOperationException("A room setting did not update its draft after revisiting the editor.");
                var values = host.Read(out var error);
                if (error is not null)
                    throw new InvalidOperationException("The offline host draft is invalid.");
                rules.ApplyHostRuntimeOptions(values);
                rules.ApplyLauncherValues(values);
                var command = RconCommands.Server(values);
                if ((string?)command["m_ServerName"] != name.Text ||
                    (string?)command["m_Password"] != password.Password ||
                    (string?)command["m_Tickrate"] != host.TickRate.ToString(System.Globalization.CultureInfo.InvariantCulture) ||
                    (string?)command["m_DisablePreRound"] != (enabled ? "1" : "0") ||
                    (string?)command["m_IsSpectator"] != (enabled ? "0" : "1") ||
                    (string?)command["m_UseProxy"] != (enabled ? "1" : "0"))
                    throw new InvalidOperationException("The room request differs from the current editor values.");
            }
        }
        finally
        {
            host.Bind(original, original.UseProxy, original.Level, original.Mode);
            rules.ApplyHostRuntimeOptions(original);
            container.Content = initialEditor;
        }
    }
}
