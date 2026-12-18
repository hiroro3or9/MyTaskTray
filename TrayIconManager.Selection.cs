using System.Windows;
using MyTaskTray.Services;

namespace MyTaskTray;

public sealed partial class TrayIconManager
{
    private TextExpansionTarget _selectionTarget;

    private async void StartSelection(TextExpansionTarget target)
    {
        if (_disposed || _swapCopyRunning) return;
        using var run = new SelectionSession(_menuHost.Handle);
        if (!_actionSessions.TryStart(TrayActionIds.Selection, "選択文字列のその場変換", run))
        {
            ToastWindow.ShowToast("変換を開始できません", BuildActiveSessionBlockedReason());
            return;
        }

        bool Active() => !_disposed && _actionSessions.IsCurrent(TrayActionIds.Selection, run);
        void Stop(string message)
        {
            if (Active()) ToastWindow.ShowToast("選択文字列のその場変換", message);
        }

        try
        {
            var settings = _settings.Clone();
            DateTime now = DateTime.Now;
            uint before = ClipboardService.GetSequenceNumber();
            // メニュー終了後のフォーカス復帰とホットキーの離上を待つ。
            await Task.Delay(60);
            for (int i = 0; i < 40 && Active() && InputInjector.ModifiersDown; i++) await Task.Delay(25);
            if (!Active()) return;
            var selection = await Task.Run(() => SelectionTarget.Read(target)).WaitAsync(TimeSpan.FromSeconds(2));
            if (!Active()) return;
            if (selection == null)
            {
                Stop("編集可能な選択範囲を確認できません。10 万文字以内を選択し、専用キーでお試しください。");
                return;
            }
            var app = ForegroundWindowInfo.Capture(target.Window);
            string? error = ClipboardService.CaptureFormats(out var original, out bool incomplete, allowEmpty: true);
            bool restore = error == null && !incomplete;
            if (!restore && MessageBox.Show((error ?? "復元できない形式があります。") +
                " 取消時も復元できません。続けますか？", "選択文字列のその場変換", MessageBoxButton.YesNo,
                MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            if (!Active()) return;
            WorkflowClipboard clipboard = new(before, restore ? original : null);
            run.Clipboard = clipboard;
            if (!await Task.Run(selection.StillSelected).WaitAsync(TimeSpan.FromSeconds(2))
                || !Active() || InputInjector.ModifiersDown || !clipboard.Current
                || target != TextExpansionTarget.Capture() || !InputInjector.TrySendCopy())
            {
                Stop("入力先またはクリップボードを確認できず、取得を中止しました。");
                return;
            }
            uint number = before;
            for (int i = 0; i < 50 && number == before && Active(); i++)
            {
                await Task.Delay(20);
                number = ClipboardService.GetSequenceNumber();
            }
            if (!Active()) return;
            if (number == before || !selection.OwnsCopy(before, number))
            {
                Stop("選択範囲とコピー元の一致を確認できません。クリップボードはそのままにしました。");
                return;
            }
            clipboard.AdoptSelection(number);
            var token = run.Token;
            var choices = await Task.Run(() => SelectionTransforms.Candidates(settings, app, selection.Text, now, token).ToList())
                .WaitAsync(TimeSpan.FromSeconds(5));
            if (!Active() || !clipboard.Current) { Stop("別のコピーがあったため中止しました。"); return; }
            if (target != TextExpansionTarget.Capture())
            {
                Stop("入力先が変わったため中止しました。");
                return;
            }
            SelectionWindow window = new(choices);
            window.Closing += (_, _) =>
            {
                if (Active() && window.IsActive && window.DialogResult == true && !window.CopyOnly && IsWindow(target.Window))
                    SetForegroundWindow(target.Window);
            };
            if (window.ShowDialog() != true || !Active()) return;
            string result = window.Result;
            bool copyOnly = window.CopyOnly;
            if (!copyOnly)
            {
                if (GetForegroundWindow() != target.Window && GetForegroundWindow() == _menuHost.Handle)
                    SetForegroundWindow(target.Window);
                await Task.Delay(80);
                bool valid = Active() && await Task.Run(selection.StillSelected).WaitAsync(TimeSpan.FromSeconds(2));
                if (!Active()) return;
                if (!valid || target != TextExpansionTarget.Capture() || InputInjector.ModifiersDown)
                {
                    if (!clipboard.Current) { Stop("別のコピーを優先しました。"); return; }
                    if (MessageBox.Show("元の選択範囲を確認できません。変換結果をコピーだけしますか？",
                        "選択文字列のその場変換", MessageBoxButton.YesNo, MessageBoxImage.Question,
                        MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    copyOnly = true;
                }
            }
            if (!Active() || !clipboard.Write(result, _menuHost.Handle))
            {
                Stop("クリップボードが変更されたか、使用中のため中止しました。");
                return;
            }
            if (copyOnly)
            {
                clipboard.KeepResult();
                RecordUsage("tool:" + TrayActionIds.Selection);
                Stop("変換結果をコピーしました。");
                return;
            }
            if (!await Task.Run(selection.StillSelected).WaitAsync(TimeSpan.FromSeconds(2))
                || !Active() || !clipboard.Current || target != TextExpansionTarget.Capture() || InputInjector.ModifiersDown
                || !InputInjector.TrySendPaste())
            {
                Stop("入力先が変わったか、貼り付けを送信できませんでした。");
                return;
            }
            RecordUsage("tool:" + TrayActionIds.Selection);
            if (!settings.RestoreSelectionClipboard) clipboard.KeepResult();
            await Task.Delay(350);
            Stop("貼り付けを送信しました。");
        }
        catch (TimeoutException) { Stop("入力先の確認または変換が時間切れになりました。"); }
        catch (Exception) { Stop("変換を中止しました。入力先とクリップボードを確認してください。"); }
        finally
        {
            if (Active())
            {
                _actionSessions.Cancel(TrayActionIds.Selection, run);
                RebuildMenu();
            }
        }
    }
}
