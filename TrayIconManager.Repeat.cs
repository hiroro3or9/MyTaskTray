using MyTaskTray.Services;

namespace MyTaskTray;

public sealed partial class TrayIconManager
{
    private RepeatMonitor? _repeat;
    private RepeatNotice? _notice;
    private (string Excluded, bool KeysOnly) _repeatOptions;

    private void ShowRepeatSettings()
    {
        ShowSettingsWindow();
        _settingsWindow?.OpenRepeatSettings();
    }

    private void StopRepeat()
    {
        _repeat?.Dispose();
        _repeat = null;
        _notice?.Close();
        _notice = null;
    }

    private void ConfigureRepeat(bool reset = false)
    {
        var options = (_settings.RepeatExcludedApps ?? "", _settings.RepeatKeysOnly);
        bool enabled = !_disposed && !_settings.IsFallback && _settings.RepeatEnabled;
        if (!reset && enabled && _repeat != null && options == _repeatOptions) return;
        StopRepeat();
        if (!enabled) return;
        _repeatOptions = options;
        try
        {
            _repeat = new(_repeatOptions.Excluded, _repeatOptions.KeysOnly,
                () => !_disposed && !_swapCopyRunning && !_choiceChainActive && !_actionSessions.HasActiveSession
                    && _quickAddWindow == null && _settingsWindow == null, NotifyRepeat);
            if (_repeat.Start()) return;
        }
        catch (Exception) { }
        StopRepeat();
        ToastWindow.ShowToast("繰り返しコピー", "監視を開始できません。設定を確認してください。");
    }

    private void NotifyRepeat(string hash)
    {
        if (_repeat is not { } monitor) return;
        _notice?.Close();
        var notice = _notice = new RepeatNotice();
        notice.Closed += (_, _) => { if (_notice == notice) _notice = null; };
        notice.Settings.Click += (_, _) => { notice.Close(); ShowRepeatSettings(); };
        notice.Register.Click += async (_, _) =>
        {
            notice.Close();
            var current = await monitor.Verify(hash);
            if (monitor != _repeat || _disposed) return;
            if (current == null)
            {
                ToastWindow.ShowToast("登録を中止しました", "コピー内容またはコピー元を確認できませんでした。");
                return;
            }
            string text = TemplateEngine.EscapeLiteral(current);
            if (FindItemByText(text) != null)
            {
                ToastWindow.ShowToast("登録を中止しました", "同じ内容がすでに登録されています。");
                return;
            }
            OpenRegistrationWindow(current, text, TemplateEngine.NeedsEscaping(current), null);
        };
        notice.Show();
    }
}
