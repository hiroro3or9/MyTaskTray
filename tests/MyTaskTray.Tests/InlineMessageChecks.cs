using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using MyTaskTray.Models;
using MyTaskTray.Services;
using MyTaskTray.ViewModels;
using Xunit;

namespace MyTaskTray.Tests;

/// <summary>
/// OK を押させる代わりに、画面の中や通知で伝える表示の確認。
/// Application は 1 プロセスに 1 つしか作れないため、<see cref="SequentialProgressWindowTests"/> から両テーマで呼ぶ。
/// </summary>
internal static class InlineMessageChecks
{
    internal static void Run()
    {
        CheckFieldError();
        CheckForm();
        CheckEditors();
        CheckNoticeBar();
        CheckToast();
        CheckConfirm();
        CheckSettingsErrors();
    }

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Arrange(FrameworkElement root, double width = 980, double height = 800)
    {
        root.Measure(new Size(width, height));
        root.Arrange(new Rect(0, 0, width, height));
        root.UpdateLayout();
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
    }

    private static Brush BorderOf(Control field, string part)
        => field.Template.FindName(part, field) switch
        {
            Border border => border.BorderBrush,
            Control control => control.BorderBrush,
            _ => throw new InvalidOperationException(part),
        };

    private static void CheckFieldError()
    {
        TextBox box = new();
        ComboBox combo = new() { ItemsSource = new[] { "A", "B" } };
        FieldError boxError = new() { Target = box };
        FieldError comboError = new() { Target = combo };
        StackPanel panel = new() { Children = { box, boxError, combo, comboError } };
        Arrange(panel);
        Assert.Equal(Visibility.Collapsed, boxError.Visibility);

        boxError.ShowAndFocus("名前を入力してください。");
        comboError.Show("選択してください。");
        Arrange(panel);
        Assert.Equal(Visibility.Visible, boxError.Visibility);
        Assert.Equal("名前を入力してください。", boxError.Text);
        Assert.Equal("名前を入力してください。", AutomationProperties.GetHelpText(box));
        Assert.Equal(Brush("Brush.Danger").ToString(), boxError.Foreground.ToString());
        Assert.Equal(Brush("Brush.Danger").ToString(), BorderOf(box, "Bd").ToString());
        Assert.Equal(Brush("Brush.Danger").ToString(), BorderOf(combo, "DropDownToggle").ToString());

        // 直し始めた欄だけ、枠と理由が一緒に消える
        box.Text = "案件";
        Arrange(panel);
        Assert.Equal(Visibility.Collapsed, boxError.Visibility);
        Assert.False(FieldError.GetIsInvalid(box));
        Assert.Empty(AutomationProperties.GetHelpText(box));
        Assert.Equal(Brush("Brush.Border.Strong").ToString(), BorderOf(box, "Bd").ToString());
        Assert.Equal(Visibility.Visible, comboError.Visibility);
        combo.SelectedIndex = 1;
        Assert.Equal(Visibility.Collapsed, comboError.Visibility);
        Assert.False(FieldError.GetIsInvalid(combo));

        // 日付欄は中に入力欄を持つ。カレンダーで選んでも消える
        DatePicker date = new();
        FieldError dateError = new() { Target = date };
        StackPanel dates = new() { Children = { date, dateError } };
        Arrange(dates);
        dateError.Show("日付を選んでください。");
        Arrange(dates);
        Assert.Equal(Brush("Brush.Danger").ToString(), date.BorderBrush.ToString());
        date.SelectedDate = new DateTime(2026, 4, 6);
        Arrange(dates);
        Assert.Equal(Visibility.Collapsed, dateError.Visibility);
    }

    private static void CheckForm()
    {
        FormControls form = new(new() { UseForms = true, OptionalFields = ["備考"], Text = "{ask:件名}{number:金額}{ask:備考}" });
        StackPanel panel = new();
        form.Build(panel);
        Arrange(panel, 400);
        TextBox[] boxes = [.. panel.Children.OfType<TextBox>()];
        FieldError[] errors = [.. panel.Children.OfType<FieldError>()];
        boxes[1].Text = "千円";

        // 直す欄は 1 つずつではなく、まとめて示す
        Assert.False(form.Validate());
        Assert.Equal([Visibility.Visible, Visibility.Visible, Visibility.Collapsed], errors.Select(e => e.Visibility));
        Assert.Contains("件名", errors[0].Text);
        Assert.Contains("金額", errors[1].Text);

        boxes[0].Text = "見積";
        boxes[1].Text = "1000";
        Assert.All(errors, e => Assert.Equal(Visibility.Collapsed, e.Visibility));
        Assert.True(form.Validate());
        Assert.Equal("1000", form.Answers["金額"]);
    }

    private static void CheckEditors()
    {
        Dictionary<string, string> values = new() { ["部署"] = "開発" };
        using (VariablesWindow variables = new([], values))
        {
            Arrange((FrameworkElement)variables.Content);
            Click(variables.Submit);
            Assert.Equal(Visibility.Visible, variables.KeyError.Visibility);
            Assert.Single(values);

            // 文字が入っていない欄のままでも、別の行に移れば消える
            variables.Rows.SelectedIndex = 0;
            Assert.Equal(Visibility.Collapsed, variables.KeyError.Visibility);
            variables.Close();
        }

        SelectionRulesWindow rules = new([new("user-1", "", Search: "a"), new("user-2", "番号", Search: "(", Regex: true)]);
        try
        {
            Arrange((FrameworkElement)rules.Content);
            Click(Descendants<Button>(rules).Single(b => Equals(b.Content, "設定画面に反映")));
            Assert.Equal(Visibility.Visible, rules.NameError.Visibility);
            rules.RuleName.Text = "置換";
            Assert.Equal(Visibility.Collapsed, rules.NameError.Visibility);

            // 誤りのある行へ移ってから示す
            Click(Descendants<Button>(rules).Single(b => Equals(b.Content, "設定画面に反映")));
            Assert.Equal(1, rules.Rows.SelectedIndex);
            Assert.Equal(Visibility.Visible, rules.SearchError.Visibility);
            rules.UseRegex.IsChecked = false;
            rules.UseRegex.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
            Assert.Equal(Visibility.Collapsed, rules.SearchError.Visibility);
        }
        finally { rules.Close(); }

        WorkSet set = new() { Steps = [new() { Kind = WorkStepKind.Template, Argument = "本文" }, new() { Kind = WorkStepKind.Copy }] };
        using WorkSetRunWindow run = new(set, new(), "", 1, ForegroundApp.Unknown, DateTime.Today, (window, _, _) =>
        {
            window.Notice.ShowError("コピーできませんでした。");
            return false;
        });
        Arrange((FrameworkElement)run.Content);
        Click(run.Build);
        Click(run.Run);

        // 結果は取り下げるが、理由は次に確認するまで残す
        Assert.False(run.Run.IsEnabled);
        Assert.Equal(Visibility.Visible, run.Notice.Visibility);
        Click(run.Build);
        Assert.Equal(Visibility.Collapsed, run.Notice.Visibility);
        run.Close();
    }

    private static void CheckNoticeBar()
    {
        NoticeBar notice = new();
        StackPanel panel = new() { Children = { notice } };
        Arrange(panel);
        Assert.Equal(Visibility.Collapsed, notice.Visibility);
        notice.ShowError("設定を保存できませんでした。");
        Arrange(panel);
        Assert.Equal(Brush("Brush.Danger").ToString(), notice.BorderBrush.ToString());
        notice.ShowInfo("保存後にトレイから入力してください。");
        Assert.Equal("保存後にトレイから入力してください。", notice.Message);
        Assert.Equal(Brush("Brush.Accent").ToString(), notice.BorderBrush.ToString());
        Click(Descendants<Button>(notice).Single());
        Assert.Equal(Visibility.Collapsed, notice.Visibility);
    }

    private static void CheckToast()
    {
        ToastWindow plain = ToastWindow.Create("コピーしました", "本文");
        Assert.Equal(Visibility.Collapsed, plain.Actions.Visibility);
        Assert.False(plain.ShowActivated);
        plain.Close();

        ToastWindow noRetry = ToastWindow.CreateFailure("失敗", "理由", null, stay: true);
        Assert.Equal(Visibility.Visible, noRetry.Actions.Visibility);
        Assert.Equal(Visibility.Collapsed, noRetry.RetryButton.Visibility);
        noRetry.Close();

        int retried = 0;
        ToastWindow failure = ToastWindow.CreateFailure("コピーできませんでした", new string('長', 200), () => retried++, stay: false);
        Arrange((FrameworkElement)failure.Content, 400, 400);
        Assert.Equal(TextWrapping.Wrap, failure.BodyText.TextWrapping);
        Click(failure.RetryButton);
        Click(failure.RetryButton);
        Assert.Equal(1, retried);
    }

    private static void CheckConfirm()
    {
        MessageBoxResult Answer(MessageBoxButton buttons, MessageBoxResult initial, int? index)
        {
            ConfirmWindow window = new("削除しますか？", "確認", buttons, initial);
            Arrange((FrameworkElement)window.Content, 440, 400);
            Button[] choices = [.. window.Actions.Children.OfType<Button>()];

            // Enter と Esc で選ばれる答えは、必ず 1 つずつある
            Assert.Single(choices, b => b.IsDefault);
            Assert.Single(choices, b => b.IsCancel);
            if (index is { } i) Click(choices[i]);
            else window.Close();
            return window.Answer;
        }

        Assert.Equal(MessageBoxResult.Yes, Answer(MessageBoxButton.YesNo, MessageBoxResult.No, 0));
        Assert.Equal(MessageBoxResult.No, Answer(MessageBoxButton.YesNo, MessageBoxResult.No, 1));
        Assert.Equal(MessageBoxResult.No, Answer(MessageBoxButton.YesNo, MessageBoxResult.Yes, null));
        Assert.Equal(MessageBoxResult.OK, Answer(MessageBoxButton.OKCancel, MessageBoxResult.OK, 0));
        Assert.Equal(MessageBoxResult.Cancel, Answer(MessageBoxButton.OKCancel, MessageBoxResult.OK, null));
        Assert.Equal(MessageBoxResult.No, Answer(MessageBoxButton.YesNoCancel, MessageBoxResult.Yes, 1));
        Assert.Equal(MessageBoxResult.Cancel, Answer(MessageBoxButton.YesNoCancel, MessageBoxResult.Yes, 2));
        Assert.Equal(MessageBoxResult.Cancel, Answer(MessageBoxButton.YesNoCancel, MessageBoxResult.Yes, null));
    }

    private static void CheckSettingsErrors()
    {
        SettingsWindow window = new(new AppSettings
        {
            Items =
            [
                new() { Id = "a", Name = "普通", Text = "本文" },
                new() { Id = "b", Name = "合図", Text = "本文" },
            ],
        });
        SettingsViewModel vm = (SettingsViewModel)window.DataContext;
        FrameworkElement root = (FrameworkElement)window.Content;
        bool reached = false;

        // どの誤りも保存の手前で止まる。通り抜けても、実際の設定ファイルには書かない
        window.SaveWithKeys = _ => { reached = true; return false; };
        void Save()
        {
            Click(window.SaveButton);
            Arrange(root);
            Assert.False(reached);
        }

        try
        {
            Arrange(root);

            // 選んでいない項目の誤りでも、その項目を開いて欄の下に出す
            vm.Items[1].ExpansionTrigger = "sig";
            Save();
            Assert.Equal("b", vm.SelectedItem?.Id);
            Assert.True(window.TextExpansionExpander.IsExpanded);
            Assert.Equal(Visibility.Visible, window.TriggerError.Visibility);
            Assert.True(FieldError.GetIsInvalid(window.ExpansionTriggerBox));

            // 別の項目には持ち越さない
            vm.SelectedItem = vm.Items[0];
            Arrange(root);
            Assert.Equal(Visibility.Collapsed, window.TriggerError.Visibility);
            Assert.False(FieldError.GetIsInvalid(window.ExpansionTriggerBox));
            vm.Items[1].ExpansionTrigger = "";

            vm.Items[1].ClipboardCondition = ClipboardMatchKind.Regex;
            vm.Items[1].ClipboardPattern = "(";
            Save();
            Assert.True(FieldError.GetIsInvalid(window.ClipboardPatternBox));
            window.ClipboardPatternBox.Text = "(a)";
            Assert.False(FieldError.GetIsInvalid(window.ClipboardPatternBox));
            vm.Items[1].AppTitlePattern = "[";
            Save();
            Assert.True(FieldError.GetIsInvalid(window.AppTitleBox));
            Assert.False(FieldError.GetIsInvalid(window.ClipboardPatternBox));
            vm.Items[1].AppTitlePattern = "";
            vm.Items[1].ClipboardCondition = ClipboardMatchKind.Always;

            vm.Items[0].UseForms = true;
            vm.Items[0].Text = "{select:場所}";
            Save();
            Assert.Equal("a", vm.SelectedItem?.Id);
            Assert.Equal(Visibility.Visible, window.ContentError.Visibility);
            Click(window.CopyPreviewButton);
            Assert.Equal(Visibility.Visible, window.PreviewNotice.Visibility);
            Click(window.EditFieldsButton);
            Assert.Equal(Visibility.Visible, window.FieldsNotice.Visibility);
            window.TextBox_Content.Text = "本文";
            Assert.Equal(Visibility.Collapsed, window.ContentError.Visibility);
            Assert.Equal(Visibility.Collapsed, window.PreviewNotice.Visibility);
            Assert.Equal(Visibility.Collapsed, window.FieldsNotice.Visibility);
            vm.Items[0].UseForms = false;

            vm.SprintAnchorText = "4/6";
            Save();
            Assert.Equal(AppSettingsPage.Values, window.AppPages.CurrentPage);
            Assert.True(FieldError.GetIsInvalid(window.AppPages.SprintAnchorBox));
            Assert.Equal(Brush("Brush.Danger").ToString(), window.AppPages.SprintStatusText.Foreground.ToString());
            vm.SprintAnchorText = "2026-04-06";
            vm.SprintLengthText = "0";
            Save();
            Assert.False(FieldError.GetIsInvalid(window.AppPages.SprintAnchorBox));
            Assert.True(FieldError.GetIsInvalid(window.AppPages.SprintLengthBox));
            vm.SprintLengthText = "14";
            Arrange(root);
            Assert.Equal(Brush("Brush.Text.Secondary").ToString(), window.AppPages.SprintStatusText.Foreground.ToString());

            // 欄を指せない誤りは、消えない帯で伝える
            vm.WorkSets = [new() { Name = "空の作業" }];
            Save();
            Assert.Equal(AppSettingsPage.Features, window.AppPages.CurrentPage);
            Assert.Equal(Visibility.Visible, window.Notice.Visibility);
            Assert.Contains("空の作業", window.Notice.Message);
        }
        finally
        {
            vm.MarkSaved();
            window.Close();
        }
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject node) where T : DependencyObject
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())
        {
            if (child is T match) yield return match;
            foreach (T descendant in Descendants<T>(child)) yield return descendant;
        }
    }
}
