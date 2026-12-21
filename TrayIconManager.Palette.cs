using System.Windows;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public sealed partial class TrayIconManager
{
    private void PrunePalette()
    {
        if (_settings.IsFallback) return;
        var ids = PaletteHistory.ValidIds(_settings, _menuComposer.Definitions);
        _settings.PaletteFavorites ??= [];
        if (_settings.PaletteFavorites.RemoveWhere(id => !ids.Contains(id)) > 0) TrySaveSettings();
        PaletteHistory.Local.Prune(ids);
    }

    private void RecordUsage(string id)
    {
        if (!_settings.IsFallback && !PaletteHistory.Local.Record(id, DateTimeOffset.UtcNow))
            ToastWindow.ShowToast("利用履歴", "使用回数を保存できませんでした。");
    }

    private bool ToggleFavorite(string id)
    {
        var favorites = _settings.PaletteFavorites;
        bool added = favorites.Add(id);
        if (!added) favorites.Remove(id);
        if (TrySaveSettings())
        {
            _settingsWindow?.UpdateFavorites(favorites);
            return true;
        }
        if (added) favorites.Remove(id);
        else favorites.Add(id);
        ToastWindow.ShowToast("お気に入り", "設定を保存できませんでした。");
        return false;
    }

    private async void StartPalette(TextExpansionTarget target, ForegroundApp? menuApp = null, ClipItem? formItem = null, bool formsOnly = false, bool setsOnly = false)
    {
        if (_disposed || _swapCopyRunning || _choiceChainActive) return;
        const string id = TrayActionIds.Palette;
        const string title = "検索パレット";
        using var run = new SelectionSession(_menuHost.Handle);
        if (!_actionSessions.TryStart(id, title, run))
        {
            ToastWindow.ShowToast(title, BuildActiveSessionBlockedReason());
            return;
        }

        var settings = _settings;
        bool Active() => !_disposed && _actionSessions.IsCurrent(id, run) && settings == _settings;
        void Stop(string text) { if (!_disposed) ToastWindow.ShowToast(title, text); }
        try
        {
            var now = DateTime.Now;
            uint number = ClipboardService.GetSequenceNumber();
            var app = menuApp ?? ForegroundWindowInfo.Capture(GetForegroundWindow());
            await Task.Delay(60);
            if (!Active()) return;
            SelectionTarget? destination = null;
            try
            {
                destination = await Task.Run(() => SelectionTarget.Read(target, allowCaret: true))
                    .WaitAsync(TimeSpan.FromSeconds(2));
            }
            catch (TimeoutException) { } // 照合不能でもコピーのみ利用できる。
            if (!Active()) return;
            var source = ClipboardService.TryReadForCapture(out var text) == ClipboardReadResult.Text ? text : "";
            bool Current() => WorkflowClipboard.Matches(number, ClipboardService.GetSequenceNumber());
            if (!Current()) { Stop("クリップボードが変わりました。もう一度開いてください。"); return; }

            // パレットを閉じてから起動するため、他の作業がない状態で対象を評価する。
            using var idle = new ActionSessionManager();
            var context = new TrayActionContext(() => source, app, idle, settings.IsActionVisible);
            var menu = _menuComposer.Compose(context);
            var catalog = new PaletteCatalog(settings, app, source, now);
            var search = await Task.Run(() => new PaletteSearch(catalog.Entries(menu, setsOnly)
                .Where(e => (!formsOnly || e.Item?.UseForms == true) && (formItem == null || e.Item == formItem))));
            if (!Active()) return;
            if (!Current()) { Stop("別のコピーを優先して中止しました。"); return; }
            if (destination != null && target != TextExpansionTarget.Capture()) destination = null;
            var window = new PaletteWindow(search, settings, PaletteHistory.Local.Data, e => catalog.Preview(e),
                key => Active() && ToggleFavorite(key))
            {
                Ask = (owner, entry) => PaletteInputs.Ask(owner, entry, catalog, now)
            };
            if (setsOnly)
            {
                if (settings.WorkSets.Count == 0)
                {
                    _actionSessions.Complete(id, run);
                    ShowSettingsWindow();
                    _settingsWindow?.EditSets();
                    return;
                }
                window.Title = "作業セット";
            }
            if (formsOnly) window.Title = "穴埋め式テンプレート";
            if (formItem != null) window.PrepareForm();
            window.Closing += (_, _) =>
            {
                if (Active() && window.IsActive && !window.Editing && IsWindow(target.Window))
                    SetForegroundWindow(target.Window);
            };
            if (window.ShowDialog() != true || !Active() || window.Selected is not { } entry) return;
            if (window.Editing)
            {
                _actionSessions.Complete(id, run);
                ShowSettingsWindow();
                _settingsWindow?.EditPaletteEntry(entry);
                return;
            }
            if (window.Result.CapturedSequence is uint accepted) number = accepted;
            if (!Current()) { Stop("別のコピーを優先して中止しました。"); return; }
            if (entry.Set != null)
            {
                _actionSessions.Complete(id, run);
                RunWorkSet(entry.Set, source, number, app, now);
                return;
            }
            if (entry.Launch && entry.Tool is { } tool)
            {
                _actionSessions.Complete(id, run);
                if (tool.Id == TrayActionIds.Selection) StartSelection(target);
                else ExecuteTrayAction(tool, new(() => source, app, _actionSessions, settings.IsActionVisible));
                return;
            }

            if (entry.Item != null && window.Result.ExpandSequence != null)
            {
                _actionSessions.Complete(id, run);
                RunSequence(entry.Item, number, window.Result);
                return;
            }
            bool copy = window.CopyOnly;
            async Task<bool> Verify()
            {
                if (destination == null || !Active() || target != TextExpansionTarget.Capture()) return false;
                try
                {
                    return await Task.Run(destination.StillSelected).WaitAsync(TimeSpan.FromSeconds(2))
                        && Active() && !InputInjector.ModifiersDown && target == TextExpansionTarget.Capture()
                        && (entry.Item is not { HasAppCondition: true } conditional ||
                            (ForegroundWindowInfo.Capture(target.Window) is { IsKnown: true } current &&
                                AppContextMatcher.Matches(conditional, current)));
                }
                catch (TimeoutException) { return false; }
            }

            if (!copy)
            {
                await Task.Delay(80);
                for (int i = 0; i < 40 && Active() && InputInjector.ModifiersDown; i++) await Task.Delay(25);
                if (!await Verify())
                {
                    if (!Active() || !Current() || MessageBox.Show("元の入力先を確認できません。コピーだけしますか？",
                        title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes)
                        return;
                    copy = true;
                }
            }
            if (!Current() || !Active()) { Stop("設定またはクリップボードが変わったため中止しました。"); return; }
            var error = ClipboardService.CaptureFormats(out var original, out bool incomplete, allowEmpty: true);
            bool backedUp = error == null && !incomplete;
            if (!copy && !backedUp && MessageBox.Show((error ?? "復元できない形式があります。") +
                " 元に戻せません。続けますか？", title, MessageBoxButton.YesNo, MessageBoxImage.Warning,
                MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var clipboard = new WorkflowClipboard(number, backedUp ? original : null);
            run.Clipboard = clipboard;
            var payload = window.Result.Payload ?? WorkflowClipboard.Payload(window.Result.Text, entry.Item?.Format ?? ClipFormat.Plain);
            if (!await PaletteDelivery.TryOutput(clipboard, _menuHost.Handle, payload, copy,
                formItem == null && !formsOnly ? settings.RestorePaletteClipboard : settings.RestoreFormClipboard, () => Active() && !window.Result.Expired, Verify, InputInjector.TrySendPaste))
            {
                Stop(window.Result.Expired ? "一時メモリが失効しました。もう一度入力してください。" :
                    "出力を中止しました。入力先とクリップボードを確認してください。");
                return;
            }
            if (entry.Item != null && window.Result.FormAnswers != null)
                FormHistory.Commit(entry.Item, window.Result.FormAnswers);
            SaveRequestedVariables(window.Result);
            if (entry.Item != null) CommitItem(entry.Item);
            else RecordUsage(entry.Id);
            if (!copy) await Task.Delay(350);
            if (settings.ShowCopyNotification) Stop(copy ? "コピーしました。" : "貼り付けを送信しました。");
        }
        catch (Exception) { Stop("操作を中止しました。入力先とクリップボードを確認してください。"); }
        finally
        {
            _actionSessions.Cancel(id, run);
        }
    }
}
