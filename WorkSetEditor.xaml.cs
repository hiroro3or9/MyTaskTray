using System.Windows;
using System.Windows.Controls;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class WorkSetEditor : Window
{
    private readonly AppSettings _settings;
    internal List<WorkSet> Results => _settings.WorkSets;
    private WorkSet? Current => Sets.SelectedItem as WorkSet;
    private WorkStep? Selected => Steps.SelectedIndex >= 0 ? Current?.Steps.ElementAtOrDefault(Steps.SelectedIndex) : null;
    private bool _loading;

    internal WorkSetEditor(AppSettings settings)
    {
        InitializeComponent();
        _settings = settings;
        Kind.ItemsSource = Enum.GetValues<WorkStepKind>().Select(WorkSetEngine.Label);
        Reload(0);
    }

    private void Reload(int index)
    {
        Sets.ItemsSource = null;
        Sets.ItemsSource = Results;
        Sets.SelectedIndex = Math.Min(index, Results.Count - 1);
        Body.IsEnabled = Current != null;
    }

    private void NewSet(object sender, RoutedEventArgs e)
    {
        Results.Add(new() { Steps = [new() { Kind = WorkStepKind.Template }, new() { Kind = WorkStepKind.Paste }] });
        Reload(Results.Count - 1);
    }

    private void Duplicate(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        Results.Add(Current.Copy(true));
        Reload(Results.Count - 1);
    }

    private void DeleteSet(object sender, RoutedEventArgs e)
    {
        if (Current == null || MessageBox.Show(this, $"「{Current.Name}」を削除しますか？", Title,
            MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        Results.Remove(Current);
        Reload(0);
    }

    private void ChooseSet(object sender, SelectionChangedEventArgs e)
    {
        SetName.Text = Current?.Name ?? "";
        ShowSteps(0);
    }

    private void Rename(object sender, TextChangedEventArgs e)
    {
        if (Current == null || Current.Name == SetName.Text) return;
        Current.Name = SetName.Text;
        Sets.Items.Refresh();
    }

    private void ShowSteps(int index)
    {
        Steps.ItemsSource = Current?.Steps.Select((s,i) => $"{i+1}　{WorkSetEngine.Label(s.Kind)}").ToList();
        Steps.SelectedIndex = Math.Min(index, Steps.Items.Count-1);
        Fields.IsEnabled = Selected != null;
    }

    private void AddStep(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        int pos = Selected?.Final == true ? Steps.SelectedIndex : Steps.SelectedIndex+1;
        Current.Steps.Insert(pos, new());
        ShowSteps(pos);
    }

    private void DeleteStep(object sender, RoutedEventArgs e)
    {
        if (Current == null || Selected == null) return;
        int pos = Steps.SelectedIndex;
        Current.Steps.RemoveAt(pos);
        ShowSteps(pos);
    }

    private void Move(object sender, RoutedEventArgs e)
    {
        if (Current == null || Selected is not { } step) return;
        int index = Steps.SelectedIndex + int.Parse((string)((Button)sender).Tag);
        if (index < 0 || index >= Current.Steps.Count) return;
        Current.Steps.Remove(step);
        Current.Steps.Insert(index, step);
        ShowSteps(index);
    }

    private void ChooseStep(object sender, SelectionChangedEventArgs e)
    {
        if (Selected is not { } step) return;
        _loading = true;
        Fields.DataContext = step;
        Kind.SelectedIndex = (int)step.Kind;
        Argument.Text = step.Argument;
        Work.Visibility = step.Final || step.Kind is WorkStepKind.Template or WorkStepKind.Item ? Visibility.Visible : Visibility.Collapsed;
        Trim.Visibility = step.Kind is WorkStepKind.Split or WorkStepKind.Join ? Visibility.Visible : Visibility.Collapsed;
        Unique.Visibility = step.Kind == WorkStepKind.Join ? Visibility.Visible : Visibility.Collapsed;
        Reference.Visibility = step.Kind is WorkStepKind.Item or WorkStepKind.Transform ? Visibility.Visible : Visibility.Collapsed;
        Reference.ItemsSource = step.Kind == WorkStepKind.Item
            ? _settings.Items.Where(i => !i.IsSeparator).Select(i => new { i.Id, Label = i.DisplayName })
            : SelectionTransforms.Normalize(_settings.SelectionRules).Select(r => new { r.Id, Label = r.Name });
        Reference.SelectedValue = step.Reference;
        Argument.Visibility = step.Kind is WorkStepKind.Split or WorkStepKind.Join or WorkStepKind.Template or WorkStepKind.Memory
            ? Visibility.Visible : Visibility.Collapsed;
        Help.Text = step.Kind switch
        {
            WorkStepKind.Template => "本文を入力。{ask:件名} など同名の欄は共用します。連番は登録項目を参照してください。",
            WorkStepKind.Split => "空なら自動判定。「改行」「タブ」「CSV」または任意の区切り文字を入力します。",
            WorkStepKind.Join => "区切りを入力。「改行」「タブ」も指定できます。",
            WorkStepKind.Memory => "一時メモリの名前を入力。保存は終了までです。",
            _ when step.Final => "通常は出力一覧を使用します。コピーには 1 件だけ指定してください。",
            WorkStepKind.Item => "登録項目を選択。通常は起動時のコピーを差し込みます。",
            _ => "作業一覧と出力一覧は別に管理します。"
        };
        _loading = false;
    }

    private void ChangeKind(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || Selected is not { } step || Kind.SelectedIndex < 0) return;
        step.Kind = (WorkStepKind)Kind.SelectedIndex;
        step.Reference = step.Argument = "";
        step.FromWork = step.Trim = step.Unique = false;
        ShowSteps(Steps.SelectedIndex);
    }

    private void ChangeReference(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading && Selected is { } step) step.Reference = Reference.SelectedValue as string ?? "";
    }

    private void ChangeArgument(object sender, TextChangedEventArgs e)
    {
        if (!_loading && Selected is { } step) step.Argument = Argument.Text;
    }

    private void Test(object sender, RoutedEventArgs e)
    {
        if (Current == null) return;
        try
        {
            WorkSetEngine engine = new(Current, _settings);
            var sample = Sample.Text;
            var values = TemplateEngine.FormFields(engine.Validate().Text).ToDictionary(f => f.Name, f => f.Type == "number" ? "1" : sample, StringComparer.OrdinalIgnoreCase);
            var result = engine.Render(sample, sample.ReplaceLineEndings("\n").Split('\n'), ForegroundApp.Unknown, DateTime.Now, values,
                new Dictionary<string,string>(), new Dictionary<string,string>(), sample: true);
            Message.Text = string.Join("\n", result.Values.Items.Select((v,i) => $"{i+1}　{v.Value}"));
        }
        catch (FormatException error) { Message.Text = error.Message; }
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        foreach (var set in Results)
        {
            try { new WorkSetEngine(set, _settings).Validate(); }
            catch (FormatException error) { Message.Text = set.Name + "　" + error.Message; return; }
        }
        DialogResult = true;
    }
}
