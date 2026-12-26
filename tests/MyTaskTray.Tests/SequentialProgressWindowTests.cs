using System.Runtime.ExceptionServices;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

[CollectionDefinition("WPF application", DisableParallelization = true)]
public sealed class WpfApplicationCollection;

[Collection("WPF application")]
public sealed class SequentialProgressWindowTests
{
    [Fact]
    public void WindowBindsAndLaysOutAcrossCapturePasteAndEmptyStatesInBothThemes()
    {
        RunOnStaThread(() =>
        {
            // HWND を表示せず、本番の XAML とバインディングをレイアウトまで評価する。
            Application app = new() { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            try
            {
                foreach (string theme in new[] { "Light", "Dark" })
                {
                    app.Resources.MergedDictionaries.Clear();
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri($"/MyTaskTray;component/Themes/{theme}.xaml", UriKind.Relative),
                    });
                    app.Resources.MergedDictionaries.Add(new ResourceDictionary
                    {
                        Source = new Uri("/MyTaskTray;component/Themes/Controls.xaml", UriKind.Relative),
                    });
                    CheckRichEditor();
                    CheckSettingsPages();
                    InlineMessageChecks.Run();
                    using (var sequence = new SequenceWindow(new() { Text = "{seq}", SequenceValue = 7, SequenceStep = -2 }))
                    {
                        Layout(sequence);
                        Assert.Equal(1, sequence.Range.Count);
                        sequence.EndNumber.Text = "8";
                        Assert.False(sequence.Paste.IsEnabled);
                        Assert.False(sequence.Copy.IsEnabled);
                        sequence.EndNumber.Text = "";
                        Assert.False(sequence.Copy.IsEnabled);
                        sequence.EndNumber.Text = "2";
                        Assert.True(sequence.Paste.IsEnabled);
                        Assert.True(sequence.Copy.IsEnabled);
                        Assert.Equal(3, sequence.Range.Count);
                        Assert.Equal(3, sequence.Range.Last);
                        sequence.Close();
                    }
                    RepeatNotice notice = new();
                    Layout(notice);
                    Assert.False(notice.ShowActivated);
                    notice.Close();
                    Models.WorkSet set = new() { Steps = [new() { Kind = Models.WorkStepKind.Template, Argument = "本文" },
                        new() { Kind = Models.WorkStepKind.Copy }] };
                    WorkSetEditor editor = new(new() { WorkSets = [set] });
                    Layout(editor);
                    Assert.Equal(2, editor.Steps.Items.Count);
                    editor.Close();
                    using (var run = new WorkSetRunWindow(set, new(), "", 1, ForegroundApp.Unknown, DateTime.Today, (_,_,_) => false))
                    {
                        Layout(run);
                        run.Build.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Contains("本文", run.Preview.Text);
                        Assert.True(run.Run.IsEnabled);
                        run.Close();
                    }
                    using (var examples = new ExampleRulesWindow())
                    {
                        Layout(examples);
                        Assert.False(examples.Submit.IsEnabled);
                        Assert.Single(examples.Pairs.Children.Cast<UIElement>());
                        examples.Close();
                    }
                    var form = new FormControls(new() { UseForms = true,
                        Text = "{ask:タイトル}{calendar:日付}{number:金額}{check:資料|添付}{select:場所|A|B}" });
                    var fields = new StackPanel();
                    form.Build(fields);
                    fields.Measure(new Size(400, 600));
                    fields.Arrange(new Rect(0, 0, 400, 600));
                    // 5 欄それぞれに、見出し・入力欄・その下の誤り
                    Assert.Equal(15, fields.Children.Count);
                    using (var variables = new VariablesWindow([], new() { ["部署"] = "開発" }))
                    {
                        Layout(variables);
                        variables.Rows.SelectedIndex = 0;
                        Assert.Equal("開発", variables.ValueBox.Text);
                        Assert.Equal(Visibility.Collapsed, variables.TemporaryOptions.Visibility);
                        variables.Close();
                    }
                    var palette = new PaletteWindow(new PaletteSearch([new("a", "カイギ")]),
                        new() { PaletteCopyOnEnter = true }, new Dictionary<string, PaletteUsage>(),
                        entry => new(entry.Name), _ => false);
                    try
                    {
                        Layout(palette);
                        palette.Query.Text = "ｶｲｷﾞ";
                        Assert.Equal("カイギ", palette.Preview.Text);
                        Assert.Equal("コピー  Enter", palette.Copy.Content);
                        palette.Toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Equal(Visibility.Collapsed, palette.Pane.Visibility);
                        palette.Query.Text = "対象なし";
                        Assert.False(palette.Run.IsEnabled);
                        Assert.False(palette.Copy.IsEnabled);
                    }
                    finally { palette.Close(); }
                    SelectionWindow selection = new([new("変換", "確認"), new("無効", "", "空の結果")]);
                    SelectionRulesWindow rules = new(SelectionTransforms.Normalize([]));
                    try
                    {
                        Layout(selection);
                        Layout(rules);
                        Assert.Equal("確認", selection.Preview.Text);
                        selection.Options.SelectedIndex = 1;
                        Assert.False(selection.Replace.IsEnabled);
                        Assert.False(selection.Copy.IsEnabled);
                        rules.Rows.SelectedIndex = 1;
                        Assert.False(rules.Fields.IsEnabled);
                    }
                    finally
                    {
                        selection.Close();
                        rules.Close();
                    }
                    using (WorkflowWindow list = new("A\t\tC", null, false, (_, _, _) => false))
                    {
                        FrameworkElement root = (FrameworkElement)list.Content;
                        root.Measure(new Size(824, 568));
                        root.Arrange(new Rect(0, 0, 824, 568));
                        Assert.Equal(3, list.Rows.Items.Count);
                        list.ToJoin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        list.Kind.SelectedIndex = 1;
                        Assert.Equal("A,,C", list.Preview.Text);
                        list.Editor.Text = "変更";
                        Assert.Equal("変更,,C", list.Preview.Text);
                        list.Back.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Equal("A", list.Editor.Text);
                        list.Commit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Assert.Null(list.DialogResult);
                    }
                    SequentialProgressWindow window = new();
                    try
                    {
                        SequentialCopyPasteQueue queue = new();
                        window.Update(queue);
                        Layout(window);
                        SavePreview(window, theme, "empty");
                        Assert.False(window.ShowActivated);
                        Assert.False(window.ShowInTaskbar);

                        queue.Capture("株式会社サンプル");
                        queue.Capture("東京都千代田区サンプル 1-2-3");
                        queue.Capture("注文番号: TEST-003\r\n2行目もそのまま保持");
                        window.Update(queue);
                        Layout(window);
                        SavePreview(window, theme, "capturing");
                        ((Expander)window.FindName("Details")).IsExpanded = true;
                        Layout(window);
                        SavePreview(window, theme, "expanded");

                        Assert.True(queue.TryBeginPasting());
                        queue.Advance();
                        window.Update(queue);
                        Layout(window);
                        SavePreview(window, theme, "pasting");
                        ProgressBar progress = FindDescendant<ProgressBar>((DependencyObject)window.Content)!;
                        Assert.NotNull(progress);
                        Assert.Equal(1, progress.Value);
                        Assert.Equal(3, progress.Maximum);
                        Assert.Equal(Visibility.Visible, progress.Visibility);

                        SequentialCopyPasteQueue longQueue = new();
                        longQueue.Capture("2 行目\r\n" + new string('長', 1000));
                        window.Update(longQueue);
                        Layout(window);
                        SavePreview(window, theme, "long-text");
                    }
                    finally
                    {
                        window.Close();
                    }
                }
            }
            finally { app.Shutdown(); }
        });
    }

    private static void CheckSettingsPages()
    {
        var window = new SettingsWindow(new Models.AppSettings
        {
            Items = [new() { Id = "item", Name = "項目", Text = "本文" }],
        });
        var vm = (ViewModels.SettingsViewModel)window.DataContext;
        try
        {
            // 検索欄や名前欄で Enter を押しただけで、保存して閉じない
            Assert.DoesNotContain(LogicalDescendants<Button>(window), button => button.IsDefault);
            Assert.Equal(Visibility.Visible, window.ItemsView.Visibility);
            Assert.Equal(Visibility.Collapsed, window.AppPages.Visibility);

            window.ViewTabs.SelectedIndex = 1;
            Assert.Equal(Visibility.Collapsed, window.ItemsView.Visibility);
            Assert.Equal(Visibility.Visible, window.AppPages.Visibility);

            // 左の一覧と、開くページの対応
            (AppSettingsPage Page, FrameworkElement Content)[] pages =
            [
                (AppSettingsPage.General, window.AppPages.GeneralPage),
                (AppSettingsPage.HotKeys, window.AppPages.HotKeyPage),
                (AppSettingsPage.MenuActions, window.AppPages.MenuActionsPage),
                (AppSettingsPage.Clipboard, window.AppPages.ClipboardPage),
                (AppSettingsPage.Features, window.AppPages.FeaturesPage),
                (AppSettingsPage.Values, window.AppPages.ValuesPage),
            ];
            Assert.Equal(pages.Length, window.AppPages.Nav.Items.Count);
            foreach (var (page, content) in pages)
            {
                window.AppPages.ShowPage(page);
                Assert.Equal(page, window.AppPages.CurrentPage);
                Assert.Same(content, Assert.Single(pages, p => p.Content.Visibility == Visibility.Visible).Content);
            }

            // ページを移っても、保存前の入力は残る
            var root = (FrameworkElement)window.Content;
            root.Measure(new Size(980, 800));
            root.Arrange(new Rect(0, 0, 980, 800));
            root.UpdateLayout();
            Assert.False(vm.IsDirty);
            window.AppPages.ShowPage(AppSettingsPage.HotKeys);
            root.UpdateLayout();
            TextBox keyBox = FindDescendant<TextBox>(window.AppPages.HotKeyList)!;
            keyBox.Text = "Ctrl+Alt+V";
            window.AppPages.ShowPage(AppSettingsPage.General);
            window.ViewTabs.SelectedIndex = 0;
            Assert.Equal("Ctrl+Alt+V", vm.MenuHotKey);
            Assert.True(vm.IsDirty);

            window.OpenRepeatSettings();
            Assert.Equal(1, window.ViewTabs.SelectedIndex);
            Assert.Equal(AppSettingsPage.Features, window.AppPages.CurrentPage);

            // トレイから追加した項目は、項目の一覧に戻って見せる
            window.AddItem(new() { Id = "added", Name = "追加" });
            Assert.Equal(0, window.ViewTabs.SelectedIndex);
            Assert.Equal("added", vm.SelectedItem?.Id);
        }
        finally
        {
            vm.MarkSaved();
            window.Close();
        }
    }

    private static IEnumerable<T> LogicalDescendants<T>(DependencyObject node) where T : DependencyObject
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (T descendant in LogicalDescendants<T>(child)) yield return descendant;
        }
    }

    private static void CheckRichEditor()
    {
        var snapshot = WorkflowClipboard.Payload("田中 連絡", Models.ClipFormat.Plain);
        snapshot["HTML Format"] = System.Text.Encoding.UTF8.GetBytes(
            CfHtml.Build("<span data-mention='1'>田中</span> <b>連絡</b>") + "\0");
        var window = new SettingsWindow(new Models.AppSettings
        {
            Items = [new() { Id = "rich", Name = "書式", Snapshot = snapshot }, new() { Id = "plain", Text = "普通" }]
        });
        var vm = (ViewModels.SettingsViewModel)window.DataContext;
        void Refresh()
        {
            var root = (FrameworkElement)window.Content;
            root.Measure(new Size(980, 800));
            root.Arrange(new Rect(0, 0, 980, 800));
            root.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }
        try
        {
            vm.SelectedItem = vm.Items[0];
            Refresh();
            window.RichEditButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Refresh();
            Assert.Equal("連絡", window.TextBox_Content.Text);
            Assert.Equal(0, window.RichSectionBox.SelectedIndex);
            vm.MarkSaved();
            Assert.False(window.PlainRichLineBox.IsChecked);
            window.PlainRichLineBox.IsChecked = true;
            Refresh();
            Assert.True(vm.SelectedItem!.IsRichLinePlain);
            Assert.True(vm.IsDirty);
            window.TextBox_Content.SelectAll();
            window.TextBox_Content.SelectedText = "{seq}";
            window.RichSectionBox.SelectedIndex = 1;
            Refresh();
            Assert.False(window.PlainRichLineBox.IsChecked);
            Assert.Empty(window.TextBox_Content.Text);
            window.TextBox_Content.SelectedText = " です";
            Refresh();
            Assert.Equal("田中 1 です", vm.Preview);
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            window.RichSectionBox.SelectedIndex = 0;
            Refresh();
            Assert.False(vm.IsDirty);
            Assert.True(window.PlainRichLineBox.IsChecked);
            Assert.Equal("{seq}", window.TextBox_Content.Text);
            vm.SelectedItem = vm.Items[1];
            Refresh();
            Assert.Equal("普通", window.TextBox_Content.Text);
            window.TextBox_Content.SelectAll();
            window.TextBox_Content.SelectedText = "変更";
            Assert.Equal("変更", vm.SelectedItem.Text);
        }
        finally
        {
            vm.MarkSaved();
            window.Close();
        }
    }

    private static void Layout(Window window)
    {
        FrameworkElement content = (FrameworkElement)window.Content;
        // ScrollViewer のスクロール範囲・クリップの更新は Dispatcher へ遅延される。
        // 未表示の Window では親による再配置がないので、更新後にも明示的に配置する。
        for (int pass = 0; pass < 2; pass++)
        {
            content.InvalidateMeasure();
            content.Measure(new Size(392, 720));
            content.Arrange(new Rect(0, 0, 392, content.DesiredSize.Height));
            content.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
        }
        Assert.InRange(content.ActualHeight, 100, 720);
    }

    private static void SavePreview(Window window, string theme, string state)
    {
        // 指定したときだけ、実際の WPF 描画を目視確認用に出力する。
        string? output = Environment.GetEnvironmentVariable("MYTASKTRAY_PROGRESS_QA_DIR");
        if (string.IsNullOrEmpty(output)) return;
        Directory.CreateDirectory(output);
        FrameworkElement content = (FrameworkElement)window.Content;
        RenderTargetBitmap bitmap = new((int)Math.Ceiling(content.ActualWidth + content.Margin.Left + content.Margin.Right),
            (int)Math.Ceiling(content.ActualHeight + content.Margin.Top + content.Margin.Bottom), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(content);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using FileStream stream = File.Create(Path.Combine(output, $"{theme}-{state}.png"));
        encoder.Save(stream);
    }

    private static T? FindDescendant<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T result) return result;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            T? child = FindDescendant<T>(VisualTreeHelper.GetChild(node, i));
            if (child is not null) return child;
        }
        return null;
    }

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(15)), "画面のレイアウトが時間内に完了しませんでした。");
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
