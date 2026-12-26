using System.Windows;
using System.Windows.Controls;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class SettingsWindow
{
    private Window FieldDialog(string title, StackPanel fields, string submit, Func<bool> accept)
    {
        var panel = new DockPanel { Margin = new Thickness(16) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var dialog = new Window
        {
            Title = title, Width = 480, Height = 370, Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Background, Foreground = Foreground, FontFamily = FontFamily, Content = panel
        };
        actions.Children.Add(new Button { Content = "キャンセル", IsCancel = true });
        var ok = new Button { Content = submit, Style = (Style)FindResource("AccentButton"), Margin = new Thickness(8,8,0,8) };
        actions.Children.Add(ok);
        ok.Click += (_, _) => { if (accept()) dialog.DialogResult = true; };
        return dialog;
    }

    private void InsertField(object sender, RoutedEventArgs e)
    {
        InsertPopup.IsOpen = false;
        if (_vm.SelectedItem is not { } item) return;
        string[] types = ["ask", "multiline", "number", "calendar", "timepicker", "select", "check"];
        var fields = new StackPanel();
        var kind = new ComboBox { ItemsSource = new[] { "1 行", "複数行", "数値", "日付", "時刻", "選択", "チェック" }, SelectedIndex = 0 };
        var name = new TextBox();
        var args = new TextBox();
        fields.Children.Add(new TextBlock { Text = "入力の種類" });
        fields.Children.Add(kind);
        fields.Children.Add(new TextBlock { Text = "欄名", Margin = new Thickness(0,8,0,4) });
        fields.Children.Add(name);
        var nameError = new FieldError { Target = name };
        fields.Children.Add(nameError);
        fields.Children.Add(new TextBlock { Text = "1 行の初期値、選択候補（例　東京|大阪）、チェック時の文", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0,8,0,4) });
        fields.Children.Add(args);
        var argsError = new FieldError { Target = args };
        fields.Children.Add(argsError);
        kind.SelectionChanged += (_, _) =>
        {
            argsError.Clear();
            args.IsEnabled = kind.SelectedIndex is 0 or 5 or 6;
        };
        int caret = TextBox_Content.SelectionStart;
        string token = "";
        var dialog = FieldDialog("穴埋め入力欄", fields, "挿入", () =>
        {
            if (!TemporaryMemory.ValidName(name.Text))
            {
                nameError.ShowAndFocus("欄名を入力してください。改行、波括弧、縦棒、コロンは使えません。");
                return false;
            }
            token = "{" + types[kind.SelectedIndex] + ":" + name.Text.Trim()
                + (args.IsEnabled && args.Text.Length > 0 ? "|" + args.Text : "") + "}";
            try { if (TemplateEngine.FormFields(token).Count == 1) return true; }
            catch (FormatException) { }

            // 欄名は確かめてあるため、残る原因は種類ごとの内容だけ
            argsError.ShowAndFocus(kind.SelectedIndex switch
            {
                5 => "選択候補を縦棒で区切って 2 つ以上入力してください（例　東京|大阪）。波括弧は使えません。",
                6 => "チェック時の文を入力してください。波括弧と縦棒は使えません。",
                _ => "初期値を 1 行で入力してください。波括弧と縦棒は使えません。",
            });
            return false;
        });
        if (dialog.ShowDialog() != true) return;
        item.UseForms = true;
        TextBox_Content.SelectedText = token;
        TextBox_Content.CaretIndex = caret + token.Length;
        TextBox_Content.Focus();
    }

    private void EditFields(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedItem is not { } item) return;
        FieldsNotice.Clear();
        List<FormField> definitions;
        try { definitions = TemplateEngine.FormFields(item.Text); }
        catch (FormatException error) { FieldsNotice.ShowError("本文の" + error.Message); return; }
        if (definitions.Count == 0)
        {
            FieldsNotice.ShowInfo("本文に入力欄がありません。「差し込みを挿入」から穴埋め入力欄を追加してください。");
            return;
        }
        var fields = new StackPanel();
        fields.Children.Add(new TextBlock { Text = "前回値は出力に成功したときだけ記憶し、終了時に消去します。", TextWrapping = TextWrapping.Wrap });
        List<(string Name, CheckBox Optional, CheckBox Remember)> rows = [];
        foreach (var field in definitions)
        {
            fields.Children.Add(new TextBlock { Text = field.Name, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0,10,0,5) });
            var row = new WrapPanel();
            var optional = new CheckBox { Content = "任意", IsEnabled = field.Type != "check",
                IsChecked = field.Type == "check" || item.OptionalFields.Contains(field.Name) };
            var remember = new CheckBox { Content = "前回値を使う", IsChecked = item.RememberFields.Contains(field.Name), Margin = new Thickness(18,0,0,0) };
            row.Children.Add(optional);
            row.Children.Add(remember);
            fields.Children.Add(row);
            rows.Add((field.Name, optional, remember));
        }
        if (FieldDialog("入力欄の設定", fields, "設定画面に反映", () => true).ShowDialog() != true) return;
        item.UseForms = true;
        item.OptionalFields = rows.Where(r => r.Optional.IsChecked == true).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        item.RememberFields = rows.Where(r => r.Remember.IsChecked == true).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _vm.TemplateOptionsEdited();
    }
}
