using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public sealed partial class TrayIconManager
{
    private void RunSequence(ClipItem item, uint expected, PaletteOutput output)
    {
        if (_disposed || !_settings.Items.Contains(item) || output.ExpandSequence == null) return;
        const string id = "sequence-range";
        using var dialog = new SequenceWindow(item);
        if (!_actionSessions.TryStart(id, dialog.Title, dialog))
        {
            ToastWindow.ShowToast("連番を開始できません", BuildActiveSessionBlockedReason());
            return;
        }
        try
        {
            if (dialog.ShowDialog() != true || _disposed || !_actionSessions.IsCurrent(id, dialog)
                || !_settings.Items.Contains(item)) return;
            var range = dialog.Range;
            var clipboard = new WorkflowClipboard(expected, null);
            if (item.SequenceValue != range.Start || !clipboard.Current || output.Expired)
            {
                ToastWindow.ShowToast("連番の出力を中止しました", "番号、クリップボードまたは一時メモリが変わりました。");
                return;
            }

            var list = range.Expand(output.ExpandSequence);
            void SaveInputs()
            {
                if (output.FormAnswers != null) FormHistory.Commit(item, output.FormAnswers);
                SaveRequestedVariables(output);
                RecordUsage("item:" + item.Id);
            }

            if (dialog.Sequential)
            {
                _actionSessions.Complete(id, dialog);
                if (StartSequentialCopyPaste(new(list, clipboard, false, Sent: index =>
                {
                    if (index == 0) SaveInputs();
                    AdvanceSequence(item);
                }, Format: item.Format, Expires: output.Expires, IsSequence: true)))
                    ToastWindow.ShowToast("連続貼り付け", $"Ctrl+V で 1 件ずつ貼り付けます（全 {range.Count} 件）");
                return;
            }

            string text = string.Join("\r\n", list.Items.Select(i => i.Value));
            if (output.Expired || !clipboard.WriteFormats(WorkflowClipboard.Payload(text, item.Format), _menuHost.Handle))
            {
                ToastWindow.ShowToast("コピーできませんでした", "一時メモリの期限とクリップボードを確認してください。");
                return;
            }
            AdvanceSequence(item, range.Count);
            SaveInputs();
            if (_settings.ShowCopyNotification) ToastWindow.ShowToast($"{range.Count} 件をコピーしました", item.DisplayLabel);
        }
        catch (FormatException ex) { ToastWindow.ShowToast("連番を出力できません", ex.Message); }
        finally { _actionSessions.Complete(id, dialog); }
    }
}
