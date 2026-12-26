using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using MyTaskTray.Models;
using MyTaskTray.Services;
using MyTaskTray.ViewModels;

namespace MyTaskTray
{
    /// <summary>アプリ設定のページ。左の一覧と同じ並びにする。</summary>
    internal enum AppSettingsPage
    {
        General,
        HotKeys,
        MenuActions,
        Clipboard,
        Features,
        Values,
    }

    /// <summary>
    /// 設定画面の「アプリ設定」。値の保持と検証は <see cref="SettingsViewModel"/> に任せ、
    /// ここではページの切り替えと、別ウィンドウで編集する設定の入口だけを扱う。
    /// </summary>
    public partial class AppSettingsView : UserControl
    {
        public AppSettingsView()
        {
            InitializeComponent();
            SettingsPath.Text = SettingsStore.FilePath;
        }

        /// <summary>繰り返しコピーの記録を消す処理。記録はトレイ側が持つため、開くときに渡される。</summary>
        internal Action? ResetRepeat { get; set; }

        internal AppSettingsPage CurrentPage => (AppSettingsPage)Nav.SelectedIndex;

        private SettingsViewModel ViewModel => (SettingsViewModel)DataContext;

        private Window Host => Window.GetWindow(this)!;

        internal void ShowPage(AppSettingsPage page) => Nav.SelectedIndex = (int)page;

        /// <summary>誤りのある最初のホットキーへ移る。</summary>
        internal void FocusHotKeyError()
        {
            if (ViewModel.HotKeys.FirstOrDefault(row => row.HasError) is { } row)
            {
                FocusAndSelect(AppSettingsPage.HotKeys, () => FindKeyBox(row));
            }
        }

        /// <summary>スプリントの欄のうち、直すほうを赤くして移る。理由は欄の下の説明に出ている。</summary>
        internal void FocusSprintError(string message)
        {
            TextBox box = ViewModel.IsSprintLengthInvalid ? SprintLengthBox : SprintAnchorBox;
            FieldError.Unmark(SprintAnchorBox);
            FieldError.Unmark(SprintLengthBox);
            FocusAndSelect(AppSettingsPage.Values, () =>
            {
                // 開いたばかりのページでは、欄に値が入ってから赤くする。先に付けると、その書き換えで消えてしまう
                FieldError.Mark(box, message);
                return box;
            });
        }

        internal void ShowRepeatSettings()
        {
            ShowPage(AppSettingsPage.Features);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => RepeatSection.BringIntoView()));
        }

        private void FocusAndSelect(AppSettingsPage page, Func<TextBox?> find)
        {
            ShowPage(page);

            // 直前まで隠れていたページは、配置が終わるまで欄が作られず、フォーカスも受け取れない
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    TextBox? box = find();
                    box?.Focus();
                    box?.SelectAll();
                }),
                DispatcherPriority.Input);
        }

        private void OnPageSelected(object sender, SelectionChangedEventArgs e)
        {
            // XAML の読み込み中は、まだページが作られていない
            if (Pages is null)
            {
                return;
            }

            for (int i = 0; i < Pages.Children.Count; i++)
            {
                Pages.Children[i].Visibility = i == Nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
            }

            Scroller.ScrollToTop();
        }

        private void OnOpenFolder(object sender, RoutedEventArgs e) => OpenFolder();

        private static void OpenFolder()
        {
            try
            {
                Directory.CreateDirectory(SettingsStore.DirectoryPath);
                Process.Start(new ProcessStartInfo
                {
                    FileName = SettingsStore.DirectoryPath,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex)
            {
                ToastWindow.ShowFailure("設定フォルダーを開けませんでした", ex.Message, OpenFolder);
            }
        }

        // ==================================================================
        // ホットキー
        // ==================================================================

        private TextBox? FindKeyBox(HotKeyRow row)
            => HotKeyList.ItemContainerGenerator.ContainerFromItem(row) is ContentPresenter { ContentTemplate: { } template } container
                ? template.FindName("KeyBox", container) as TextBox
                : null;

        private void OnClearHotKey(object sender, RoutedEventArgs e)
        {
            if (sender is Button { DataContext: HotKeyRow row })
            {
                row.Value = string.Empty;

                // ボタンは消えるため、続けて入力できるよう欄へ戻す
                FindKeyBox(row)?.Focus();
            }
        }

        /// <summary>ホットキーに使える組み合わせを押したら、その表記を入力する。</summary>
        private void OnKeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
        {
            // Alt と一緒に押したキーは SystemKey に入る
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (sender is not TextBox box || !TryGetGesture(key, Keyboard.Modifiers, out HotKeyGesture gesture))
            {
                return;
            }

            e.Handled = true;
            box.Text = gesture.DisplayName;
            box.CaretIndex = box.Text.Length;
        }

        /// <summary>
        /// 押したキーを、登録できるホットキーとして読む。
        ///
        /// <para>
        /// 無変換と変換は、この欄が全角入力を避けるため IME を切っており、
        /// 「無変換」という文字自体を打てない。ローマ字（muhenkan / henkan）でも
        /// 指定できるが、押して入れられるほうが早く、打ち間違いも起きない。
        /// </para>
        /// </summary>
        internal static bool TryGetGesture(Key key, ModifierKeys modifiers, out HotKeyGesture gesture)
        {
            gesture = default;

            // 欄の編集（全選択・コピー・切り取り・貼り付け・元に戻す・やり直し）、保存、
            // ウィンドウを閉じる操作は奪わない。どうしても登録したい場合は文字で入力できる
            if ((modifiers == ModifierKeys.Control
                    && key is Key.A or Key.C or Key.X or Key.V or Key.Z or Key.Y or Key.S)
                || (modifiers == ModifierKeys.Alt && key == Key.F4))
            {
                return false;
            }

            string? name = key switch
            {
                >= Key.A and <= Key.Z => key.ToString(),
                >= Key.D0 and <= Key.D9 => (key - Key.D0).ToString(),
                >= Key.F1 and <= Key.F24 => "F" + (1 + (key - Key.F1)),
                Key.ImeNonConvert => "無変換",
                Key.ImeConvert => "変換",
                Key.Apps => "アプリケーション",
                Key.Pause => "Pause",
                _ => null,
            };
            if (name is null)
            {
                return false;
            }

            List<string> parts = [];
            if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
            if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
            if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
            if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
            parts.Add(name);

            // 修飾キーなしの文字など、登録できない組み合わせはふつうの入力として欄に渡る
            return HotKeyGesture.TryParse(string.Join("+", parts), out gesture, out _);
        }

        // ==================================================================
        // 別ウィンドウで編集する設定と、記録の消去
        // ==================================================================

        private void EditWorkSets(object sender, RoutedEventArgs e) => ShowWorkSets(null);

        internal void ShowWorkSets(string? id)
        {
            foreach (var item in ViewModel.Items)
                if (string.IsNullOrWhiteSpace(item.Id)) item.Id = ClipItem.NewId();
            WorkSetEditor editor = new(ViewModel.ToSettings("", "", null)) { Owner = Host };
            if (id != null) editor.Sets.SelectedIndex = Math.Max(0, editor.Results.FindIndex(s => s.Id == id));
            if (editor.ShowDialog() == true)
            {
                ViewModel.WorkSets = editor.Results;
                ViewModel.TemplateOptionsEdited();
            }
        }

        private void EditFixedVariables(object sender, RoutedEventArgs e)
        {
            using var window = new VariablesWindow(ViewModel.Items, ViewModel.FixedVariables, ViewModel.WorkSets) { Owner = Host };
            window.ShowDialog();
            if (window.Changed) ViewModel.TemplateOptionsEdited();
        }

        private void EditSelectionRules(object sender, RoutedEventArgs e) => ShowSelectionRules(null);

        internal void ShowSelectionRules(string? ruleId)
        {
            SelectionRulesWindow editor = new(ViewModel.SelectionRules) { Owner = Host };
            if (ruleId != null) editor.Rows.SelectedIndex = Math.Max(0, editor.Rules.FindIndex(r => r.Id == ruleId));
            if (editor.ShowDialog() == true && !ViewModel.SelectionRules.SequenceEqual(editor.Rules))
                ViewModel.SelectionRules = editor.Rules;
        }

        private void ClearPaletteHistory(object sender, RoutedEventArgs e)
        {
            if (ConfirmWindow.Ask(Host, "使用回数と最終使用日時を今すぐ消去しますか？ お気に入りは残ります。",
                "利用履歴", MessageBoxButton.YesNo, MessageBoxResult.No) == MessageBoxResult.Yes) Clear();

            static void Clear()
            {
                if (PaletteHistory.Local.Clear()) ToastWindow.ShowToast("利用履歴を消去しました", "お気に入りは残っています。");
                else ToastWindow.ShowFailure("利用履歴を消去できませんでした", "", Clear);
            }
        }

        private void ClearRepeat(object sender, RoutedEventArgs e)
        {
            ResetRepeat?.Invoke();
            ToastWindow.ShowToast("記録を消去しました", "繰り返しコピーの記録と通知を消しました。");
        }
    }
}
