using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class VariablesWindow : Window, IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, string>? _fixed;
    private readonly List<ClipItem> _items;
    private readonly Dictionary<ClipItem, WorkStep> _setReferences = [];
    private string Prefix => _fixed == null ? "memory:" : "var:";
    private string? Selected => (Rows.SelectedItem as ListBoxItem)?.Tag as string;
    internal bool Changed { get; private set; }

    internal VariablesWindow(IEnumerable<ClipItem> items, Dictionary<string, string>? fixedValues = null, IEnumerable<WorkSet>? sets = null)
    {
        InitializeComponent();
        ((ComboBoxItem)Duration.Items[4]).IsEnabled = false;
        _items = items.Where(i => i.UseVariables && !i.IsSeparator).ToList();
        _fixed = fixedValues;
        foreach (var set in sets ?? [])
            foreach (var step in set.Steps)
            {
                if (step.Kind != WorkStepKind.Template && (step.Kind != WorkStepKind.Memory || fixedValues != null)) continue;
                var reference = new ClipItem { Name = $"作業セット「{set.Name}」 手順 {set.Steps.IndexOf(step)+1}",
                    Text = step.Kind == WorkStepKind.Template ? step.Argument : "{memory:" + step.Argument + "}" };
                _items.Add(reference);
                _setReferences.Add(reference, step);
            }
        Title = _fixed == null ? "一時メモリ" : "固定変数";
        Hint.Text = _fixed == null
            ? "「登録・更新」で即時反映します。終了時にすべて消去します。参照例　{memory:案件番号}"
            : "設定画面で保存すると設定とバックアップに平文で残ります。機密情報は登録しないでください。参照例　{var:部署}";
        if (_fixed != null) TemporaryOptions.Visibility = Visibility.Collapsed;
        else
        {
            _timer.Tick += (_, _) => Refresh();
            Loaded += (_, _) => _timer.Start();
            Closed += (_, _) => Dispose();
        }
        Refresh();
    }

    private Dictionary<string, MemoryValue> Values() => _fixed == null ? TemporaryMemory.Current.Snapshot()
        : _fixed.ToDictionary(p => p.Key, p => new MemoryValue(p.Value, null), StringComparer.OrdinalIgnoreCase);

    private void Refresh()
    {
        var data = Values();
        foreach (ListBoxItem row in Rows.Items.Cast<ListBoxItem>().ToList())
            if (!data.ContainsKey((string)row.Tag)) Rows.Items.Remove(row);
        foreach (var (name, value) in data)
        {
            var row = Rows.Items.Cast<ListBoxItem>().FirstOrDefault(r => (string)r.Tag == name);
            if (row == null) Rows.Items.Add(row = new ListBoxItem { Tag = name });
            var remaining = value.Expires is { } end
                ? $"残り {Math.Max(1, (int)Math.Ceiling((end - DateTimeOffset.Now).TotalMinutes))} 分"
                : _fixed == null ? "終了まで" : "";
            var label = name + "　" + remaining + "\n" + TemplateEngine.ToSingleLine(value.Text, 32);
            if (row.Content is not TextBlock text || text.Text != label)
                row.Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis };
        }
        Delete.IsEnabled = Selected != null;
    }

    private void NewEntry(object sender, RoutedEventArgs e)
    {
        Rows.SelectedIndex = -1;
        KeyError.Clear();
        KeyBox.Clear();
        ValueBox.Clear();
        Duration.SelectedIndex = 0;
        KeyBox.Focus();
    }

    private void SelectEntry(object sender, SelectionChangedEventArgs e)
    {
        Delete.IsEnabled = Selected != null;
        KeyError.Clear();
        Notice.Clear();
        KeyBox.Text = Selected ?? "";
        ValueBox.Text = Selected is { } name ? Values().GetValueOrDefault(name)?.Text ?? "" : "";
        ((ComboBoxItem)Duration.Items[4]).IsEnabled = Selected != null;
        Duration.SelectedIndex = Selected != null ? 4 : 0;
    }

    private void ReadClipboard(object sender, RoutedEventArgs e)
    {
        Notice.Clear();
        if (ClipboardService.TryReadForCapture(out var text) == ClipboardReadResult.Text) ValueBox.Text = text;
        else Notice.ShowError("コピー内容を取得できませんでした。文字列がないか、コピー元が保存を制限しています。");
    }

    private List<ClipItem> References(string name) => _items.Where(i =>
        TemplateEngine.VariableKeys(i.Text).Contains(Prefix + name, StringComparer.OrdinalIgnoreCase)).ToList();

    private static string Impact(IEnumerable<ClipItem> items)
        => string.Join("\n", items.Select(i => "・" + i.DisplayName));

    private bool Confirm(string message) => ConfirmWindow.Ask(this, message, Title, MessageBoxButton.YesNo,
        MessageBoxResult.No) == MessageBoxResult.Yes;

    private void DeleteName(string name)
    {
        if (_fixed != null) _fixed.Remove(name);
        else TemporaryMemory.Current.Remove(name);
        Changed = true;
    }

    private void Clear(object sender, RoutedEventArgs e)
    {
        var names = Values().Keys;
        if (names.Count == 0 || !Confirm($"{Title} の全 {names.Count} 件を削除しますか？\n" +
            Impact(names.SelectMany(References).Distinct()))) return;
        foreach (var name in names) DeleteName(name);
        Refresh();
    }

    private void Remove(object sender, RoutedEventArgs e)
    {
        if (Selected is not { } name || !Confirm($"「{name}」を削除しますか？\n" + Impact(References(name)))) return;
        DeleteName(name);
        Refresh();
    }

    private void SaveEntry(object sender, RoutedEventArgs e)
    {
        var name = KeyBox.Text.Trim();
        var value = ValueBox.Text;
        var old = Selected;
        bool keepExpiry = _fixed == null && old != null && Duration.SelectedIndex == 4;
        var duration = (MemoryDuration)Duration.SelectedIndex;
        List<ClipItem> rename = [];
        Notice.Clear();
        if (!TemporaryMemory.ValidName(name))
        {
            KeyError.ShowAndFocus("名前を入力してください。改行、波括弧、縦棒、コロンは使えません。");
            return;
        }
        if (Values().ContainsKey(name) && !Confirm($"「{name}」を上書きしますか？")) return;
        if (old != null && old != name)
        {
            var refs = References(old);
            if (refs.Count > 0)
            {
                var answer = ConfirmWindow.Ask(this, $"「{old}」を「{name}」に改名し、次の参照も変更しますか？\n" +
                    Impact(refs), Title, MessageBoxButton.YesNoCancel, MessageBoxResult.Cancel);
                if (answer == MessageBoxResult.Cancel) return;
                if (answer == MessageBoxResult.Yes) rename = refs;
            }
        }
        if (keepExpiry)
        {
            if (!TemporaryMemory.Current.Update(old!, name, value))
            {
                Refresh();
                Notice.ShowError("編集中に期限が切れました。新しく登録してください。");
                return;
            }
        }
        else
        {
            if (old != null && old != name) DeleteName(old);
            if (_fixed != null) _fixed[name] = value;
            else TemporaryMemory.Current.Put(name, value, duration);
        }
        foreach (var item in rename)
        {
            item.Text = TemplateEngine.RenameVariable(item.Text, Prefix + old, Prefix + name);
            if (_setReferences.TryGetValue(item, out var step))
                step.Argument = step.Kind == WorkStepKind.Memory ? name : item.Text;
        }
        Changed = true;
        Refresh();
        NewEntry(sender, e);
    }

    public void Dispose() => _timer.Stop();
}
