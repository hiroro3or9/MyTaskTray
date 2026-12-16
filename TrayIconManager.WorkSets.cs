using System.Windows;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public sealed partial class TrayIconManager
{
    private void RunWorkSet(WorkSet set, string source, uint number, ForegroundApp app, DateTime now)
    {
        var settings = _settings;
        const string id = TrayActionIds.WorkSets;
        using var dialog = new WorkSetRunWindow(set.Copy(), settings.Clone(), source, number, app, now, Output);
        if (!_actionSessions.TryStart(id, set.Name, dialog)) return;
        try { dialog.ShowDialog(); }
        finally { _actionSessions.Complete(id, dialog); }

        bool Output(WorkSetRunWindow dialog, WorkResult result, uint expected)
        {
            bool Active() => !_disposed && settings == _settings && _actionSessions.IsCurrent(id, dialog)
                && !result.Expired;
            if (!Active()) { MessageBox.Show(dialog, "設定変更または期限切れのため再実行してください。"); return false; }
            var final = result.Final;
            var value = result.Values.Items[0].Value;
            void Sent(int index)
            {
                if (result.SequenceIds.ElementAtOrDefault(index) is string key &&
                    _settings.Items.FirstOrDefault(i => i.Id == key) is { } item) AdvanceSequence(item);
            }
            if (final.Kind == WorkStepKind.Memory)
            {
                string name = final.Argument.Trim();
                if (TemporaryMemory.Current.Snapshot().ContainsKey(name) && MessageBox.Show(dialog, $"「{name}」を上書きしますか？",
                    set.Name, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
                if (!Active()) return false;
                TemporaryMemory.Current.Put(name, value, MemoryDuration.Session);
            }
            else
            {
                if (!WorkflowClipboard.Matches(expected, ClipboardService.GetSequenceNumber()))
                {
                    MessageBox.Show(dialog, "別のコピーを検出しました。出力を中止します。");
                    return false;
                }
                if (final.Kind == WorkStepKind.Paste)
                {
                    Dictionary<string,byte[]>? original = null;
                    if (settings.RestoreWorkSetClipboard)
                    {
                        var error = ClipboardService.CaptureFormats(out var formats, out bool incomplete, allowEmpty:true);
                        if (error == null && !incomplete) original = formats;
                        else if (MessageBox.Show(dialog, (error ?? "復元できない形式があります。") + " 復元なしで続けますか？",
                            set.Name, MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
                    }
                    if (!Active() || !_actionSessions.Complete(id, dialog)) return false;
                    if (StartSequentialCopyPaste(new(result.Values, new(expected, original), false, set.Id, Sent))) return true;
                    _actionSessions.TryStart(id, set.Name, dialog);
                    return false;
                }
                if (!new WorkflowClipboard(expected, null).Write(value, _menuHost.Handle))
                {
                    MessageBox.Show(dialog, "コピーできませんでした。");
                    return false;
                }
            }
            Sent(0);
            RecordUsage("set:" + set.Id);
            return true;
        }
    }
}
