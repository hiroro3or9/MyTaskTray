using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MyTaskTray.Models;
using MyTaskTray.Services;
using MyTaskTray.ViewModels;

namespace MyTaskTray
{
    /// <summary>プレビューのコピー、保存前検証と設定保存を扱う。</summary>
    public partial class SettingsWindow
    {
        private void OnCopyPreview(object sender, RoutedEventArgs e)
        {
            PreviewNotice.Clear();
            if (_vm.SelectedItem is { } selected &&
                VariableValues.Read(selected, _vm.FixedVariables) is { Missing.Count: > 0 })
            {
                PreviewNotice.ShowInfo("未登録の変数があります。検索パレットで入力してからコピーしてください。");
                return;
            }
            if (_vm.SelectedItem is { UseForms: true })
            {
                PreviewNotice.ShowInfo("穴埋め式テンプレートは保存後にトレイまたは検索パレットから入力してください。");
                return;
            }
            if (_vm.SelectedItem is { UsesInputs: true })
            {
                PreviewNotice.ShowInfo(
                    "{input:名前} を含む項目は、トレイメニューから選んでコピー操作を行うと完成します。\n"
                        + "正規表現で絞り込む場合は {input:名前:/正規表現/} と書けます。");
                return;
            }

            string value = _vm.BuildPreview(out var rich);
            if (_vm.SelectedItem?.IsRichTemplate == true && rich == null)
            {
                PreviewNotice.ShowError(RichTemplate.Error);
                return;
            }
            if (rich == null && string.IsNullOrEmpty(value))
            {
                return;
            }

            // プレビューは既に形式ごとの後処理を通してあるので、ここでは載せ方だけを合わせる
            ClipFormat format = _vm.SelectedItem?.Format ?? ClipFormat.Plain;
            CopyOrOfferRetry(
                () => rich != null
                    ? ClipboardService.RestoreRegistered(rich.Payload, Handle)
                    : ClipboardService.TryCopy(value, format),
                "コピーしました",
                TemplateEngine.ToSingleLine(value, 120));
        }

        private IntPtr Handle => new System.Windows.Interop.WindowInteropHelper(this).Handle;

        /// <summary>
        /// コピーして結果を通知する。失敗の多くは他のアプリが一瞬つかんでいるだけなので、
        /// 同じ内容をそのまま送り直せるようにする。
        /// </summary>
        private void CopyOrOfferRetry(Func<bool> copy, string title, string body)
        {
            if (copy())
            {
                ToastWindow.ShowToast(title, body);
                return;
            }

            // 設定画面を閉じたあとは、クリップボードへ書き込むためのウィンドウがない
            Action? retry = Handle == IntPtr.Zero ? null : () => CopyOrOfferRetry(copy, title, body);
            ToastWindow.ShowFailure("コピーできませんでした", "他のアプリがクリップボードを使用中の可能性があります。", retry);
        }

        // ==================================================================
        // 保存・終了
        // ==================================================================

        private void OnSave(object sender, RoutedEventArgs e)
        {
            if (TrySave())
            {
                Close();
            }
        }

        private void OnCancel(object sender, RoutedEventArgs e)
        {
            Close();
        }

        /// <summary>
        /// 開いたばかりの折りたたみの中の欄へ移り、すぐ下の理由まで見える位置に出す。
        /// 欄を赤くするのは、選んだ項目の内容が欄に入ってからにする。先に付けると、その書き換えで消えてしまう。
        /// </summary>
        private void FocusEditorField(Control field, Action mark)
            => Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    mark();
                    field.Focus();

                    // 本文はまるごと選ぶと、続けて打った 1 文字で全部消えてしまう
                    if (field is TextBox { AcceptsReturn: false } box) box.SelectAll();
                    field.BringIntoView(new Rect(0, 0, field.ActualWidth, field.ActualHeight + 110));
                }),
                DispatcherPriority.Input);

        private bool TrySave()
        {
            Notice.Clear();

            // 誤りの理由は欄の下に出すため、ダイアログは重ねずに直す欄へ移る
            if (_vm.HasHotKeyErrors)
            {
                ShowView(appSettings: true);
                AppPages.FocusHotKeyError();
                return false;
            }

            if (!_vm.TryGetSprintSchedule(out SprintSchedule? validatedSprint, out string sprintError))
            {
                ShowView(appSettings: true);
                AppPages.FocusSprintError(sprintError);
                return false;
            }

            foreach (var item in _vm.Items.Where(i => i.UseForms && !i.IsSeparator))
            {
                try { TemplateEngine.FormFields(item.Text); }
                catch (FormatException error)
                {
                    ShowItem(item);
                    FocusEditorField(TextBox_Content, () => ContentError.Show(error.Message));
                    return false;
                }
            }
            if (!TextExpansionMatcher.TryValidate(_vm.Items, out ClipItem? expansionItem, out string expansionError))
            {
                ShowItem(expansionItem);
                TextExpansionExpander.IsExpanded = true;
                FocusEditorField(ExpansionTriggerBox, () => TriggerError.Show(expansionError));
                return false;
            }

            if (!_vm.TryValidateSmartConditions(out ClipItem? invalidItem, out string conditionError))
            {
                // 正規表現はスマートアクションとアプリ条件の両方にあるため、
                // どちらの入力欄を直せばよいかを見分けてから案内する
                bool appProblem = invalidItem is not null
                    && !AppContextMatcher.TryValidateTitlePattern(invalidItem.AppTitlePattern, out _);
                Control field = appProblem ? AppTitleBox
                    : invalidItem?.IsRegexCondition == true ? ClipboardPatternBox : ClipboardConditionBox;

                // 理由は、もともと欄の下にある説明が同じ文で伝えている
                ShowItem(invalidItem);
                ConditionExpander.IsExpanded = true;
                FocusEditorField(field, () => FieldError.Mark(field, conditionError));
                return false;
            }

            // 画面の項目そのものを整えてから写す。
            // 写したあとで整えると、保存した内容と画面の表示が食い違ったままになる
            NormalizeItems();
            _vm.NormalizeHotKeys();

            AppSettings settings = _vm.ToSettings(
                _vm.MenuHotKey, _vm.SwapCopyHotKey, validatedSprint);

            foreach (var set in settings.WorkSets)
            {
                try { new WorkSetEngine(set, settings).Validate(); }
                catch (FormatException error)
                {
                    ShowAppPage(AppSettingsPage.Features);
                    Notice.ShowError($"作業セット「{set.Name}」を確認してください。{error.Message}");
                    return false;
                }
            }

            // 設定画面を開いている間にトレイからコピーされて進んだ連番を取り込む
            AdoptExternalSequenceValues(settings);

            try
            {
                if (SaveWithKeys == null) SettingsStore.Save(settings);
                else if (!SaveWithKeys(settings))
                {
                    // 他のアプリが使っているキーなど、登録できなかった理由は通知で伝えてある
                    ShowAppPage(AppSettingsPage.HotKeys);
                    return false;
                }

                Saved = true;
                _vm.MarkSaved();
                return true;
            }
            catch (Exception ex)
            {
                Notice.ShowError("設定を保存できませんでした。変更した内容はこの画面に残っています。\n" + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// 保存前に項目の内容を整える。画面に見えている項目そのものを直すため、
        /// 保存したあとも表示とファイルの内容が一致する。
        /// </summary>
        private void NormalizeItems()
        {
            foreach (ClipItem item in _vm.Items)
            {
                // 表示名が空の項目はコピー文字列を名前として使う
                if (!item.IsSeparator && string.IsNullOrWhiteSpace(item.Name))
                {
                    item.Name = item.IsSnapshot ? "クリップボードの内容" : item.Text.Trim();
                }

                // 見た目で区別できない前後の空白でカテゴリが分かれないようにする
                item.Category = item.Category.Trim();

                // アプリ条件は空欄が「条件なし」を意味するため、空白だけの入力は空にそろえる
                item.AppProcess = item.AppProcess.Trim();
                item.AppTitlePattern = item.AppTitlePattern.Trim();

                if (item.SequenceStep == 0)
                {
                    item.SequenceStep = 1;
                }

                // 画面で追加した項目にはまだ Id が無い。連番の引き継ぎに使うため採番しておく
                if (string.IsNullOrEmpty(item.Id))
                {
                    item.Id = ClipItem.NewId();
                }
            }
        }

        /// <summary>
        /// 設定画面は開いた時点の内容を編集しているため、そのまま保存すると
        /// 開いている間にトレイからコピーされて進んだ連番を巻き戻してしまう。
        /// <see cref="ClipItem.Id"/> で突き合わせ、ファイル側の新しい連番を取り込む。
        /// 画面上で「次の番号」を直接編集した項目は、ユーザーの指定を優先して対象外にする。
        /// </summary>
        private void AdoptExternalSequenceValues(AppSettings settings)
        {
            AppSettings latest;
            try
            {
                latest = SettingsStore.Load();
            }
            catch (Exception)
            {
                // 読み直せない場合は画面の内容をそのまま保存する
                return;
            }

            // 読めずに既定値が返ってきた場合、取り込むと連番が既定値に戻ってしまう
            if (latest.IsFallback)
            {
                return;
            }

            Dictionary<string, int> sequences = new(StringComparer.Ordinal);
            foreach (ClipItem item in latest.Items)
            {
                if (!string.IsNullOrEmpty(item.Id))
                {
                    sequences[item.Id] = item.SequenceValue;
                }
            }

            foreach (ClipItem item in settings.Items)
            {
                if (string.IsNullOrEmpty(item.Id) || _vm.SequenceEditedIds.Contains(item.Id))
                {
                    continue;
                }

                if (sequences.TryGetValue(item.Id, out int value))
                {
                    item.SequenceValue = value;
                }
            }
        }
    }
}
