using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class WorkflowWindow : Window, IDisposable
{
    private readonly string? _source;
    private readonly bool _joinOnly;
    private readonly Func<WorkflowList, string?, bool, bool> _submit;
    private List<WorkflowValue> _items = [];
    private List<WorkflowValue>? _beforeJoin;
    private bool _joining, _edited, _selecting;
    private string _method = "";
    private string? _output;
    private Point? _dragStart;

    internal WorkflowWindow(string? source, WorkflowList? captured, bool join,
        Func<WorkflowList, string?, bool, bool> submit)
    {
        InitializeComponent();
        _source = source;
        _joinOnly = join;
        _submit = submit;
        Mode.ItemsSource = new[] { "自動", "タブ", "CSV", "改行", "半角空白", "任意文字列", "正規表現" };
        Kind.ItemsSource = new[] { "改行", "カンマ", "タブ", "半角空白", "なし", "任意", "箇条書き", "連番", "ダブルクォート", "カスタム" };
        Sort.ItemsSource = new[] { "元の順", "昇順（序数）", "降順（序数）" };
        Mode.SelectedIndex = join ? 3 : 0;
        Sort.SelectedIndex = Kind.SelectedIndex = 0;
        Pattern.Text = "{index}. {value}";
        Separator.Text = "\r\n";
        Kind.SelectionChanged += (_, _) => Refresh();
        Sort.SelectionChanged += (_, _) => Refresh();
        Separator.TextChanged += (_, _) => Refresh();
        Pattern.TextChanged += (_, _) => Refresh();
        foreach (var box in new[] { Trim, RemoveEmpty, Unique }) box.Click += (_, _) => Refresh();
        foreach (var box in new[] { Columns, TrimSplit, Pad }) box.Click += (_, _) => InvalidateSplit();
        Mode.SelectionChanged += (_, _) => InvalidateSplit();
        Delimiter.TextChanged += (_, _) => InvalidateSplit();
        Rows.PreviewMouseLeftButtonDown += (_, e) => _dragStart = e.GetPosition(Rows);
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || !_joining || _joinOnly) return;
            e.Handled = true;
            GoBack(this, e);
        };
        ShowMode(join);
        if (captured != null) LoadItems([.. captured.Items]);
        else Split();
    }

    private bool _pending;
    private void InvalidateSplit()
    {
        _pending = true;
        Refresh();
    }

    private void ShowMode(bool join)
    {
        _joining = join;
        Title = Heading.Text = join ? "まとめる" : "分割して貼り付け";
        SplitTools.Visibility = TabNext.Visibility = ToJoin.Visibility = join ? Visibility.Collapsed : Visibility.Visible;
        JoinTools.Visibility = Result.Visibility = join ? Visibility.Visible : Visibility.Collapsed;
        PreviewHeight.Height = join ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Commit.Content = join ? "まとめてコピー" : "貼り付け開始";
        Back.Content = join ? "戻る" : "キャンセル";
        Back.IsCancel = !join || _joinOnly;
    }

    private void Regenerate(object sender, RoutedEventArgs e)
    {
        if (!_edited || ConfirmWindow.Ask(this, "編集内容を破棄して元の文字列から再分割しますか？", Title,
            MessageBoxButton.YesNo, MessageBoxResult.No) == MessageBoxResult.Yes) Split();
    }

    private void Split()
    {
        try
        {
            var (list, mode) = WorkflowList.Split(_source!, (SplitMode)Mode.SelectedIndex, Delimiter.Text,
                Columns.IsChecked == true, TrimSplit.IsChecked == true, Pad.IsChecked == true);
            _method = Mode.Items[(int)mode] + "　";
            _pending = _edited = false;
            LoadItems([.. list.Items]);
        }
        catch (FormatException ex)
        {
            _pending = true;
            Refresh();
            Status.Text = ex.Message;
        }
    }

    private void LoadItems(List<WorkflowValue> items, int index = 0)
    {
        _items = items;
        Rows.Items.Clear();
        for (int i = 0; i < items.Count; i++) Rows.Items.Add(new ListBoxItem { Content = Label(i) });
        Rows.SelectedIndex = Math.Min(items.Count - 1, index);
        if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
        Editor.IsEnabled = items.Count > 0;
        Refresh();
    }

    private string Label(int i)
    {
        var row = _items[i];
        string value = row.Value.Length == 0 ? "（空欄）" : TemplateEngine.ToSingleLine(row.Value, 60);
        return $"{i + 1,3}　 {row.Row}・{row.Column}　 {value}";
    }

    private void SelectRow(object sender, SelectionChangedEventArgs e)
    {
        _selecting = true;
        Editor.Text = Rows.SelectedIndex < 0 ? "" : _items[Rows.SelectedIndex].Value;
        _selecting = false;
    }

    private void EditRow(object sender, TextChangedEventArgs e)
    {
        if (_selecting || Rows.SelectedIndex < 0) return;
        int i = Rows.SelectedIndex;
        _items[i] = _items[i] with { Value = Editor.Text };
        ((ListBoxItem)Rows.Items[i]).Content = Label(i);
        _edited = true;
        Refresh();
    }

    private void AddRow(object sender, RoutedEventArgs e)
    {
        if (_items.Count >= WorkflowList.MaxCount) return;
        _items.Add(new(""));
        _edited = true;
        LoadItems(_items, _items.Count - 1);
        Editor.Focus();
    }

    private void DeleteRow(object sender, RoutedEventArgs e)
    {
        int i = Rows.SelectedIndex;
        if (i < 0) return;
        _items.RemoveAt(i);
        _edited = true;
        LoadItems(_items, i);
    }

    private void MoveUp(object sender, RoutedEventArgs e) => Move(Rows.SelectedIndex - 1);
    private void MoveDown(object sender, RoutedEventArgs e) => Move(Rows.SelectedIndex + 1);
    private void Move(int target)
    {
        int i = Rows.SelectedIndex;
        if (i < 0 || target < 0 || target >= _items.Count || i == target) return;
        var item = _items[i];
        _items.RemoveAt(i);
        _items.Insert(target, item);
        _edited = true;
        LoadItems(_items, target);
    }

    private void DragRow(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragStart is not Point p ||
            Math.Abs(e.GetPosition(Rows).Y - p.Y) < SystemParameters.MinimumVerticalDragDistance ||
            Rows.SelectedIndex < 0) return;
        _dragStart = null;
        DragDrop.DoDragDrop(Rows, new DataObject(typeof(WorkflowValue), _items[Rows.SelectedIndex]), DragDropEffects.Move);
    }

    private void DropRow(object sender, DragEventArgs e)
    {
        if (Rows.SelectedIndex >= 0 && ReferenceEquals(e.Data.GetData(typeof(WorkflowValue)), _items[Rows.SelectedIndex])
            && ItemsControl.ContainerFromElement(Rows, e.OriginalSource as DependencyObject) is ListBoxItem item)
            Move(Rows.Items.IndexOf(item));
    }

    private void Refresh()
    {
        Commit.IsEnabled = ToJoin.IsEnabled = false;
        Preview.Text = "";
        _output = null;
        Custom.Visibility = Kind.SelectedIndex is 5 or 9 ? Visibility.Visible : Visibility.Collapsed;
        Pattern.Visibility = Kind.SelectedIndex == 9 ? Visibility.Visible : Visibility.Collapsed;
        try
        {
            if (_pending) throw new FormatException("設定を反映するには「再分割」を押してください。");
            var list = new WorkflowList(_items);
            Status.Text = $"{_method}{_items.Count} 件　空欄 {_items.Count(i => i.Value.Length == 0)} 件";
            if (_joining)
            {
                string separator = Kind.SelectedIndex switch
                {
                    1 or 8 => ",", 2 => "\t", 3 => " ", 4 => "", 5 or 9 => Separator.Text, _ => "\r\n"
                };
                string format = Kind.SelectedIndex switch
                {
                    6 => "・{value}", 7 => "{index}. {value}", 9 => Pattern.Text, _ => "{value}"
                };
                var (text, count) = new WorkflowJoin(separator, format, Trim.IsChecked == true,
                    RemoveEmpty.IsChecked == true, Unique.IsChecked == true, Sort.SelectedIndex, Kind.SelectedIndex == 8).Render(list);
                _output = text;
                Preview.Text = text.Length > 4000 ? text[..4000] + "…" : text;
                Status.Text += $"　→　{count} 件　{text.Length:N0} 文字";
            }
            else if (_items.Count == 1) Status.Text += "　必要に応じて区切りを指定してください。";
            Commit.IsEnabled = ToJoin.IsEnabled = _items.Count > 0;
        }
        catch (FormatException ex) { Status.Text = ex.Message; }
    }

    private void InsertLine(object sender, RoutedEventArgs e) => Separator.SelectedText = "\r\n";
    private void InsertTab(object sender, RoutedEventArgs e) => Separator.SelectedText = "\t";
    private void SwitchMode(object sender, RoutedEventArgs e)
    {
        _beforeJoin = [.. _items];
        ShowMode(true);
        Refresh();
    }

    private void GoBack(object sender, RoutedEventArgs e)
    {
        if (!_joining || _joinOnly) { Close(); return; }
        ShowMode(false);
        LoadItems(_beforeJoin!);
    }

    private void Submit(object sender, RoutedEventArgs e)
    {
        Refresh();
        Notice.Clear();
        if (Commit.IsEnabled && _submit(new(_items), _output, TabNext.IsChecked == true)) DialogResult = true;
    }

    public void Dispose() => Close();
}
