using MyTaskTray.Services;
using MyTaskTray.Models;

namespace MyTaskTray;

public sealed partial class TrayIconManager
{
    private static void CheckMemoryOnResume(object sender, Microsoft.Win32.PowerModeChangedEventArgs e)
    {
        if (e.Mode == Microsoft.Win32.PowerModes.Resume) TemporaryMemory.Current.Snapshot();
    }

    private void CopyVariableItem(ClipItem item, ForegroundApp app, string source,
        IReadOnlyList<IReadOnlyDictionary<string, string>> rows, uint sequence)
    {
        if (_disposed || _swapCopyRunning || !_settings.Items.Contains(item)) return;
        using var run = new SelectionSession(_menuHost.Handle);
        if (!_actionSessions.TryStart(TrayActionIds.Memory, "変数の入力", run)) return;
        try
        {
            var now = DateTime.Now;
            var catalog = new PaletteCatalog(_settings, app, source, now);
            var entry = new PaletteEntry("item:" + item.Id, item.DisplayLabel, Item: item, Rows: rows);
            var output = catalog.Preview(entry);
            if (output.NeedsInput) output = PaletteInputs.Ask(null, entry, catalog, now);
            if (output == null || _disposed || !_settings.Items.Contains(item)) return;
            if (output.CanExecute && output.ExpandSequence != null)
            {
                _actionSessions.Complete(TrayActionIds.Memory, run);
                RunSequence(item, sequence, output);
                return;
            }
            if (!output.CanExecute || output.Expired ||
                !new WorkflowClipboard(sequence, null).WriteFormats(output.Payload ?? WorkflowClipboard.Payload(output.Text, item.Format), _menuHost.Handle))
            {
                ToastWindow.ShowToast("コピーを中止しました", output.CanExecute ? "期限またはクリップボードを確認してください。" : output.Error);
                return;
            }
            SaveRequestedVariables(output);
            CommitItem(item);
            if (_settings.ShowCopyNotification) ToastWindow.ShowToast("コピーしました", item.DisplayLabel);
        }
        catch (Exception) { ToastWindow.ShowToast("コピーを中止しました", "入力内容を確認してください。"); }
        finally { _actionSessions.Complete(TrayActionIds.Memory, run); }
    }

    private void SaveRequestedVariables(PaletteOutput output)
    {
        if (output.SaveAfterOutput is not { Count: > 0 } requested) return;
        List<string> added = [];
        foreach (var (key, value) in requested)
        {
            if (key.StartsWith("memory:", StringComparison.Ordinal))
                TemporaryMemory.Current.Put(key[7..], value, MemoryDuration.Session);
            else if (_settings.FixedVariables.TryAdd(key[4..], value)) added.Add(key[4..]);
        }
        if (added.Count == 0) return;
        if (_settingsWindow == null && TrySaveSettings()) return;
        foreach (string name in added) _settings.FixedVariables.Remove(name);
        ToastWindow.ShowToast("固定変数を保存できません", "出力は完了しました。設定画面を確認してください。");
    }

    private void OpenMemory()
    {
        if (_disposed || _swapCopyRunning || _choiceChainActive) return;
        if (_settingsWindow != null)
        {
            ToastWindow.ShowToast("一時メモリ", "参照先の編集が競合するため、設定画面を閉じてからお試しください。");
            return;
        }
        var settings = _settings;
        var items = settings.Items.Select(i => i.Clone()).ToArray();
        var sets = settings.WorkSets.Select(set => set.Copy()).ToList();
        using var window = new VariablesWindow(items, sets: sets);
        if (!_actionSessions.TryStart(TrayActionIds.Memory, window.Title, window))
        {
            ToastWindow.ShowToast("一時メモリ", BuildActiveSessionBlockedReason());
            return;
        }
        try
        {
            window.ShowDialog();
            if (_disposed || !window.Changed) return;
            RecordUsage("tool:" + TrayActionIds.Memory);
            SaveRenames();
        }
        finally { _actionSessions.Complete(TrayActionIds.Memory, window); }

        // 保存できないと、項目は改名前の名前を指したままになる。画面はもう閉じているため、通知は閉じるまで残す
        void SaveRenames()
        {
            if (_disposed) return;
            const string title = "参照の改名を保存できませんでした";
            if (settings != _settings || _settingsWindow != null)
            {
                ToastWindow.ShowFailure(title, "設定が変更されたか、設定画面を開いています。一時メモリは更新済みです。"
                    + "項目の本文で名前を直してください。", settings == _settings ? SaveRenames : null, stay: true);
                return;
            }
            var edits = settings.Items.Join(items, a => a.Id, b => b.Id, (a,b) => (First:a, Second:b))
                .Where(p => p.First.Text != p.Second.Text).ToList();
            var originals = settings.WorkSets;
            if (edits.Count == 0 && originals.SelectMany(s => s.Steps).SequenceEqual(sets.SelectMany(s => s.Steps))) return;
            settings.WorkSets = sets;
            var old = edits.Select(p => (p.First, p.First.Text)).ToList();
            foreach (var (item, edited) in edits) item.Text = edited.Text;
            if (!TrySaveSettings())
            {
                settings.WorkSets = originals;
                foreach (var (item, text) in old) item.Text = text;
                ToastWindow.ShowFailure(title, "一時メモリは更新済みです。設定ファイルを他のアプリが使用中の可能性があります。", SaveRenames, stay: true);
            }
        }
    }
}
