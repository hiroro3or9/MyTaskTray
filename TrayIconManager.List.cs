using System.Windows;
using MyTaskTray.Services;

namespace MyTaskTray;

public sealed partial class TrayIconManager
{
    private WorkflowWindow? _listWindow;

    private void OpenList(bool join)
    {
        if (_disposed || _swapCopyRunning) return;
        if (_listWindow != null) { _listWindow.Activate(); return; }
        var session = _actionSessions.Get<SequentialCopyPasteSession>(TrayActionIds.SequentialCopyPaste);
        if (_actionSessions.HasActiveSession && (!join || session is not
            { Phase: SequentialCopyPastePhase.Capturing, CapturedCount: > 0 }))
        {
            ToastWindow.ShowToast("開始できません", BuildActiveSessionBlockedReason());
            return;
        }
        string id = join ? TrayActionIds.Join : TrayActionIds.Split;
        session?.Pause(true);
        try
        {
            uint sequence = ClipboardService.GetSequenceNumber();
            string? source = null;
            WorkflowList? captured = null;
            if (session != null)
            {
                CloseSequentialProgressPanel();
                captured = new(session.Queue.Items.Select(item => new WorkflowValue(item.Value)));
            }
            else
            {
                var read = ClipboardService.TryReadForCapture(out source);
                if (read != ClipboardReadResult.Text)
                    throw new FormatException(read == ClipboardReadResult.MonitoringExcluded
                        ? "コピー元が保存を制限しています。" : "文字列をコピーしてから開始してください。");
                if (!WorkflowClipboard.Matches(sequence, ClipboardService.GetSequenceNumber()))
                    throw new FormatException("クリップボードが変わりました。もう一度開始してください。");
            }
            _listWindow = new WorkflowWindow(source, captured, join, Submit);
            if (session == null && !_actionSessions.TryStart(id, _listWindow.Title, _listWindow)) return;
            if (_listWindow.ShowDialog() == true && session != null)
                _actionSessions.Cancel(TrayActionIds.SequentialCopyPaste, session);

            bool Submit(WorkflowList values, string? text, bool tab)
            {
                if (_disposed || _listWindow == null || (session != null && !_actionSessions.IsCurrent(TrayActionIds.SequentialCopyPaste, session)))
                    return false;
                if (!WorkflowClipboard.Matches(sequence, ClipboardService.GetSequenceNumber()))
                {
                    _listWindow.Notice.ShowError("別のコピーを検出しました。上書きを避けるため、閉じてからやり直してください。");
                    return false;
                }
                if (text != null)
                {
                    if (new WorkflowClipboard(sequence, null).Write(text, _menuHost.Handle))
                    {
                        RecordUsage("tool:" + TrayActionIds.Join);
                        return true;
                    }
                    _listWindow.Notice.ShowError("コピーできませんでした。他のアプリがクリップボードを使用中の可能性があります。もう一度押すとやり直せます。");
                    return false;
                }

                Dictionary<string, byte[]>? original = null;
                if (_settings.RestoreSplitClipboard)
                {
                    string? error = ClipboardService.CaptureFormats(out var formats, out bool incomplete);
                    if (error == null && !incomplete) original = formats;
                    else if (ConfirmWindow.Ask(_listWindow, (error ?? "復元できない形式があります。")
                        + " 復元せずに続けますか？", "分割して貼り付け", MessageBoxButton.YesNo,
                        MessageBoxResult.No) != MessageBoxResult.Yes) return false;
                }
                if (!_actionSessions.Complete(id, _listWindow)) return false;
                if (StartSequentialCopyPaste(new(values, new(sequence, original), tab))) return true;
                _actionSessions.TryStart(id, _listWindow.Title, _listWindow);
                return false;
            }
        }
        catch (FormatException ex) { ToastWindow.ShowToast("一覧を開けません", ex.Message); }
        finally
        {
            _actionSessions.Complete(id, _listWindow);
            _listWindow = null;
            session?.Pause(false);
            if (!_disposed) RebuildMenu();
        }
    }
}
