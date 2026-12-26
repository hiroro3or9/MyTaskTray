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

        internal void FocusMenuHotKey() => FocusAndSelect(AppSettingsPage.HotKeys, HotKeyBox);

        internal void FocusSwapCopyHotKey() => FocusAndSelect(AppSettingsPage.HotKeys, SwapCopyHotKeyBox);

        internal void FocusSprintAnchor() => FocusAndSelect(AppSettingsPage.Values, SprintAnchorBox);

        internal void ShowRepeatSettings()
        {
            ShowPage(AppSettingsPage.Features);
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => RepeatSection.BringIntoView()));
        }

        private void FocusAndSelect(AppSettingsPage page, TextBox box)
        {
            ShowPage(page);

            // 直前まで隠れていたページは、配置が終わるまでフォーカスを受け取れない
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    box.Focus();
                    box.SelectAll();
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

        private void OnOpenFolder(object sender, RoutedEventArgs e)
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
                MessageBox.Show(
                    "設定フォルダーを開けませんでした。\n" + ex.Message,
                    "MyTaskTray",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }

        // ==================================================================
        // ホットキー
        // ==================================================================

        /// <summary>ホットキー欄で単体指定できるキーを押したら、その名前を入力する。</summary>
        private void OnKeyBoxPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (sender is not TextBox box || !TryGetStandaloneKeyName(e.Key, out string name))
            {
                return;
            }

            e.Handled = true;
            box.Text = name;
            box.CaretIndex = name.Length;
        }

        /// <summary>
        /// 修飾キーなしで指定できるキーの表記。押して入れられるものだけを並べる。
        ///
        /// <para>
        /// 無変換と変換は、この欄が全角入力を避けるため IME を切っており、
        /// 「無変換」という文字自体を打てない。ローマ字（muhenkan / henkan）でも
        /// 指定できるが、押して入れられるほうが早く、打ち間違いも起きない。
        /// アプリケーションキー・Pause・F13〜F24 も同じ扱いにする。
        /// </para>
        /// </summary>
        private static bool TryGetStandaloneKeyName(Key key, out string name)
        {
            if (key is >= Key.F13 and <= Key.F24)
            {
                name = "F" + (13 + (key - Key.F13));
                return true;
            }

            name = key switch
            {
                Key.ImeNonConvert => "無変換",
                Key.ImeConvert => "変換",
                Key.Apps => "アプリケーション",
                Key.Pause => "Pause",
                _ => string.Empty,
            };

            return name.Length > 0;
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
            if (MessageBox.Show(Host, "使用回数と最終使用日時を今すぐ消去しますか？ お気に入りは残ります。",
                "利用履歴", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes
                && !PaletteHistory.Local.Clear()) MessageBox.Show(Host, "利用履歴を消去できませんでした。");
        }

        private void ClearRepeat(object sender, RoutedEventArgs e)
        {
            ResetRepeat?.Invoke();
            MessageBox.Show(Host, "繰り返しコピーの記録と通知を消去しました。");
        }
    }
}
