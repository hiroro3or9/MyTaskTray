using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

internal sealed class FormControls(ClipItem item)
{
    private readonly List<(FormField Field, FieldError Error, Func<string> Read)> _rows = [];

    internal static Dictionary<string, string[]>? SelectBranches(Window owner, IReadOnlyList<ChoiceDefinition> definitions)
    {
        var rows = new StackPanel();
        var panel = new DockPanel { Margin = new Thickness(18) };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        DockPanel.SetDock(actions, Dock.Bottom);
        panel.Children.Add(actions);
        panel.Children.Add(new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        var dialog = new Window { Owner = owner, Title = "選択肢を指定", Width = 460, Height = 380, Content = panel,
            Background = owner.Background, Foreground = owner.Foreground, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        Dictionary<string, Func<string[]>> read = new(StringComparer.OrdinalIgnoreCase);
        foreach (var def in definitions)
        {
            rows.Children.Add(new TextBlock { Text = def.Name, Margin = new Thickness(0, 8, 0, 4) });
            if (def.AllowMultiple)
            {
                var boxes = def.Options.Select(o => new CheckBox { Content = new TextBlock { Text = o } }).ToList();
                foreach (var box in boxes) rows.Children.Add(box);
                read[def.Name] = () => def.Options.Where((_, i) => boxes[i].IsChecked == true).ToArray();
            }
            else
            {
                var combo = new ComboBox { ItemsSource = def.Options, SelectedIndex = 0 };
                rows.Children.Add(combo);
                read[def.Name] = () => [(string)combo.SelectedItem];
            }
        }
        actions.Children.Add(new Button { Content = "キャンセル", IsCancel = true });
        var next = new Button { Content = "次へ", Margin = new Thickness(8, 8, 0, 8), Style = (Style)owner.FindResource("AccentButton") };
        next.Click += (_, _) => dialog.DialogResult = true;
        actions.Children.Add(next);
        return dialog.ShowDialog() == true ? read.ToDictionary(p => p.Key, p => p.Value(), StringComparer.OrdinalIgnoreCase) : null;
    }

    public void Build(StackPanel panel)
    {
        if (!item.UseForms) return;
        foreach (var field in TemplateEngine.FormFields(item.Text))
        {
            string initial = FormHistory.Initial(item, field);
            string suffix = field.Type == "check" || item.OptionalFields.Contains(field.Name) ? "（任意）" : " *";
            string hint = field.Type switch { "timepicker" => "　時:分", "number" => "　数値", _ => "" };
            panel.Children.Add(new TextBlock { Text = field.Name + suffix + hint, Margin = new Thickness(0, 8, 0, 4) });
            void Add(Control control, Func<string> read)
            {
                var error = new FieldError { Target = control };
                panel.Children.Add(control);
                panel.Children.Add(error);
                _rows.Add((field, error, read));
            }
            switch (field.Type)
            {
                case "calendar":
                    var date = new DatePicker();
                    if (DateTime.TryParseExact(initial, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
                        date.SelectedDate = day;
                    Add(date, () => date.SelectedDate?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ?? "");
                    break;
                case "check":
                    var check = new CheckBox { Content = new TextBlock { Text = field.Arguments[0] }, IsChecked = initial == "1" };
                    Add(check, () => check.IsChecked == true ? "1" : "0");
                    break;
                case "select":
                    var list = new ComboBox { ItemsSource = field.Arguments, SelectedItem = initial };
                    Add(list, () => list.SelectedItem as string ?? "");
                    break;
                default:
                    bool multi = field.Type == "multiline";
                    var box = new TextBox { Text = initial, AcceptsReturn = multi, MinHeight = multi ? 72 : 28,
                        TextWrapping = multi ? TextWrapping.Wrap : TextWrapping.NoWrap };
                    Add(box, () => box.Text);
                    break;
            }
        }
    }

    public Dictionary<string, string> Raw { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Answers { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>入力を確かめる。直す欄はすべて示し、最初の 1 つへ移る。</summary>
    public bool Validate()
    {
        (FieldError Error, string Message)? first = null;
        foreach (var (field, message, read) in _rows)
        {
            message.Clear();
            try
            {
                Raw[field.Name] = read();
                Answers[field.Name] = field.Normalize(Raw[field.Name], item.OptionalFields.Contains(field.Name));
            }
            catch (FormatException error)
            {
                message.Show(error.Message);
                first ??= (message, error.Message);
            }
        }
        first?.Error.ShowAndFocus(first.Value.Message);
        return first == null;
    }
}
