using System.Windows;
using System.Windows.Controls;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class ExampleRulesWindow : Window, IDisposable
{
    private readonly List<(TextBox Before, TextBox After)> _rows = [];
    private CancellationTokenSource? _generation;
    internal ClipItem? Result { get; private set; }

    internal ExampleRulesWindow()
    {
        InitializeComponent();
        AddPair(this, new RoutedEventArgs());
        Closed += (_, _) => Dispose();
    }

    private List<RuleExample> Examples() => _rows.Select(r => new RuleExample(r.Before.Text, r.After.Text)).ToList();

    private void AddPair(object sender, RoutedEventArgs args)
    {
        var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        Button remove = new() { Content = "削除", Margin = new Thickness(6,0,0,0) };
        DockPanel.SetDock(remove, Dock.Right);
        row.Children.Add(remove);
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2 };
        row.Children.Add(grid);
        TextBox Make()
        {
            TextBox box = new() { AcceptsReturn = true, Height = 52, TextWrapping = TextWrapping.Wrap,
                MaxLength = 4096, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            grid.Children.Add(box);
            box.TextChanged += (_, _) => Refresh();
            return box;
        }
        var pair = (Make(), Make());
        _rows.Add(pair);
        Pairs.Children.Add(row);
        Add.IsEnabled = _rows.Count < 20;
        remove.Click += (_, _) =>
        {
            if (_rows.Count <= 1) return;
            _rows.Remove(pair);
            Pairs.Children.Remove(row);
            Add.IsEnabled = true;
            Refresh();
        };
        pair.Item1.Focus();
        Refresh();
    }

    private async void Refresh()
    {
        _generation?.Cancel();
        _generation?.Dispose();
        _generation = new();
        var token = _generation.Token;
        Candidates.ItemsSource = null;
        Submit.IsEnabled = false;
        Status.Text = "候補を検索中...";
        var examples = Examples();
        try
        {
            await Task.Delay(220, token);
            var found = await Task.Run(() => ExampleRules.Find(examples, token), token);
            if (token.IsCancellationRequested) return;
            Candidates.ItemsSource = found;
            Status.Text = found.Count == 0 ? "全例に合う候補がありません。抽出・置換・日付・英字変換を試すか、手動で作成してください。"
                : $"探索範囲内で {found.Count} 件。候補を選び、数字や区切り位置を変えた別の入力でも確認してください。";
        }
        catch (OperationCanceledException) { }
        catch (FormatException error) { if (!token.IsCancellationRequested) Status.Text = error.Message; }
        catch (Exception) { if (!token.IsCancellationRequested) Status.Text = "候補を調べられませんでした。"; }
    }

    private void Choose(object sender, SelectionChangedEventArgs e)
    {
        Submit.IsEnabled = Candidates.SelectedItem != null;
        Details.Text = Fixed.Text = Results.Text = Output.Text = "";
        if (Candidates.SelectedItem is not RuleCandidate candidate) return;
        var item = candidate.Create();
        RuleName.Text = candidate.Label;
        Details.Text = $"{candidate.Condition}　{candidate.Pattern}\n{candidate.Body}";
        Fixed.Text = candidate.Literals.Length == 0 ? "" : "保存する固定文字　" + candidate.Literals;
        Results.Text = string.Join("\n", Examples().Select((e,i) => $"{i+1}　{RuleCandidate.Apply(item, e.Before)}"));
        PreviewSample();
    }

    private void SampleChanged(object sender, TextChangedEventArgs args) => PreviewSample();

    private void PreviewSample()
    {
        if (Candidates.SelectedItem is RuleCandidate candidate)
            Output.Text = RuleCandidate.Apply(candidate.Create(), Sample.Text) ?? "対象外";
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        // 候補を選ぶまで、このボタンは押せない
        if (Candidates.SelectedItem is not RuleCandidate candidate) return;
        if (string.IsNullOrWhiteSpace(RuleName.Text))
        {
            NameError.ShowAndFocus("名前を入力してください。");
            return;
        }
        var item = candidate.Create();
        item.Name = RuleName.Text.Trim();
        item.Category = Category.Text.Trim();
        if (Examples().Any(pair => RuleCandidate.Apply(item, pair.Before) != pair.After)) return;
        if (candidate.Literals.Length > 0 && ConfirmWindow.Ask(this,
            "次の固定文字を設定に含めますか？\n" + candidate.Literals, Title, MessageBoxButton.YesNo,
            MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Result = item;
        DialogResult = true;
    }

    private void Manual(object sender, RoutedEventArgs e)
    {
        Result = new() { Id = ClipItem.NewId(), Name = "新しい変換", ClipboardCondition = ClipboardMatchKind.HasText, Text = "{clip}" };
        DialogResult = true;
    }

    public void Dispose()
    {
        _generation?.Cancel();
        _generation?.Dispose();
        _generation = null;
    }
}
