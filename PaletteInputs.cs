using System.Windows;
using System.Windows.Controls;
using MyTaskTray.Services;

namespace MyTaskTray;

// パレットでは元クリップを固定するため、追加入力をクリップ監視なしで受け取る。
internal static class PaletteInputs
{
    public static PaletteOutput? Ask(Window? owner, PaletteEntry entry, PaletteCatalog catalog, DateTime now)
    {
        var item = entry.Item!;
        var definitions = TemplateEngine.GetChoiceDefinitions(item.Text);
        Dictionary<string, string[]>? selected = null;
        var active = item;
        if (item.UseForms && definitions.Count > 0 && owner != null)
        {
            selected = FormControls.SelectBranches(owner, definitions);
            if (selected == null) return null;
            active = item.Clone();
            active.Text = TemplateEngine.ActiveFormText(item.Text, selected);
        }
        var variables = catalog.Variables(active);
        if (selected != null && item.UseVariables && variables == null)
            variables = new(new(StringComparer.OrdinalIgnoreCase), [], null);
        var form = new FormControls(active);
        var values = catalog.Values(item) with { Matches = entry.Rows?.FirstOrDefault(), Variables = variables?.Resolved };
        var fields = new StackPanel();
        var panel = new DockPanel { Margin = new Thickness(16) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        var notice = new NoticeBar { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(notice, Dock.Bottom);
        panel.Children.Add(notice);
        panel.Children.Add(new ScrollViewer { Content = fields, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var window = new Window
        {
            Owner = owner, Title = item.DisplayLabel, Width = 470, Height = 390, Content = panel,
            FontFamily = new System.Windows.Media.FontFamily("Yu Gothic UI"),
            WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        window.SetResourceReference(Window.BackgroundProperty, "Brush.Window.Bg");
        window.SetResourceReference(Window.ForegroundProperty, "Brush.Text");
        Dictionary<string, TextBox> missing = [];
        Dictionary<string, CheckBox> save = [];
        if (variables is { Missing.Count: > 0 })
        {
            fields.Children.Add(new TextBlock { Text = "未登録の変数（既定は今回のみ）", FontWeight = FontWeights.SemiBold });
            foreach (var key in variables.Missing)
            {
                fields.Children.Add(new TextBlock { Text = "{" + key + "}", Margin = new Thickness(0, 6, 0, 4) });
                missing[key] = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
                fields.Children.Add(missing[key]);
                save[key] = new CheckBox { Content = key.StartsWith("var:", StringComparison.Ordinal)
                    ? "出力後、固定変数に平文で保存（バックアップにも含まれます）"
                    : "出力後、終了まで一時メモリに登録" };
                fields.Children.Add(save[key]);
            }
        }
        Dictionary<string, Func<string>> choices = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<InputCaptureDefinition, TextBox> inputs = [];
        Dictionary<InputCaptureDefinition, FieldError> inputErrors = [];
        foreach (var choice in definitions)
        {
            string Resolve(string option) => TemplateEngine.ResolveChoiceOption(option, now, item.SequenceValue, values);
            if (selected != null)
            {
                var chosen = selected[choice.Name];
                choices[choice.Name] = () => choice.AllowMultiple
                    ? string.Join(TemplateEngine.ChoicesSeparator, chosen.Select(Resolve).Where(s => s.Length > 0))
                    : Resolve(chosen[0]);
                continue;
            }
            fields.Children.Add(new TextBlock { Text = choice.Name, Margin = new Thickness(0, 6, 0, 4) });
            var options = choice.Options.Select(Resolve).ToList();
            List<string> FinalOptions() => missing.Count == 0 && !item.UseForms ? options : choice.Options.Select(Resolve).ToList();
            if (choice.AllowMultiple)
            {
                var boxes = options.Select(o => new CheckBox { Content = new TextBlock { Text = o } }).ToArray();
                foreach (var box in boxes) fields.Children.Add(box);
                choices[choice.Name] = () => TemplateEngine.JoinChoices(FinalOptions(),
                    Enumerable.Range(0, boxes.Length).Where(i => boxes[i].IsChecked == true).ToArray());
            }
            else
            {
                var combo = new ComboBox { ItemsSource = options, SelectedIndex = 0 };
                fields.Children.Add(combo);
                choices[choice.Name] = () => combo.SelectedIndex < 0 ? "" : FinalOptions()[combo.SelectedIndex];
            }
        }
        form.Build(fields);
        foreach (var input in TemplateEngine.GetInputDefinitions(item.Text))
        {
            fields.Children.Add(new TextBlock { Text = input.Name, Margin = new Thickness(0, 6, 0, 4) });
            var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 36 };
            inputs.Add(input, box);
            fields.Children.Add(box);
            inputErrors.Add(input, new FieldError { Target = box });
            fields.Children.Add(inputErrors[input]);
        }

        buttons.Children.Add(new Button { Content = "キャンセル", IsCancel = true });
        var confirm = new Button { Content = owner == null ? "コピー" : "結果を確認", Style = (Style)window.FindResource("AccentButton"), Margin = new Thickness(8, 8, 0, 8) };
        buttons.Children.Add(confirm);
        using var capture = item.UseForms && inputs.Count > 0
            ? new FormCapture(notice, buttons, inputs, confirm) : null;
        PaletteOutput? output = null;
        confirm.Click += (_, _) =>
        {
            if (!confirm.IsEnabled) return;
            notice.Clear();
            if (!form.Validate()) return;
            if (item.UseForms) values = values with { Fields = form.Answers };
            foreach (var (definition, box) in inputs)
            {
                var value = box.Text.Trim();
                if (value.Length == 0 || definition.Patterns.Any(p => !TemplateEngine.TryExtractByRegex(value, p, out _)))
                {
                    inputErrors[definition].ShowAndFocus($"「{definition.Name}」に条件を満たす値を入力してください。");
                    return;
                }
            }
            if (variables?.Expired == true)
            {
                // この画面は閉じるため、画面の外に出す
                ToastWindow.ShowFailure("一時メモリが失効しました", "もう一度入力してください。");
                window.DialogResult = false;
                return;
            }
            if (variables != null)
            {
                foreach (var (key, box) in missing) variables.Resolved[key] = box.Text;
                variables.Missing.Clear();
            }
            PaletteOutput result;
            try
            {
                result = catalog.Preview(entry,
                    inputs.ToDictionary(p => p.Key.Name, p => p.Value.Text.Trim(), StringComparer.OrdinalIgnoreCase),
                    choices.ToDictionary(p => p.Key, p => p.Value(), StringComparer.OrdinalIgnoreCase), variables, values.Fields);
            }
            catch (FormatException)
            {
                notice.ShowError("入力欄の定義と計算式を確認してください。");
                return;
            }
            if (!result.CanExecute) { notice.ShowError(result.Error); return; }
            output = result with
            {
                CapturedSequence = capture?.Sequence,
                FormAnswers = item.UseForms ? form.Raw : null,
                SaveAfterOutput = missing.Where(p => save[p.Key].IsChecked == true)
                    .ToDictionary(p => p.Key, p => p.Value.Text)
            };
            window.DialogResult = true;
        };
        window.PreviewKeyDown += (_, args) =>
        {
            if (args.Key != System.Windows.Input.Key.Enter || args.IsRepeat ||
                System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
            args.Handled = true;
            confirm.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        };
        return window.ShowDialog() == true ? output : null;
    }
}
