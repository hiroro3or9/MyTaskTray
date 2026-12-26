using System.Windows;
using System.Windows.Controls;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class WorkSetRunWindow : Window, IDisposable
{
    private readonly WorkSetEngine _engine;
    private readonly FormControls _form;
    private readonly string _source;
    private readonly ForegroundApp _app;
    private readonly DateTime _now;
    private readonly List<string> _collected = [];
    private readonly Dictionary<InputCaptureDefinition, TextBox> _inputs = [];
    private readonly Dictionary<string, Func<string>> _choices = new(StringComparer.OrdinalIgnoreCase);
    private readonly FormCapture? _capture;
    private readonly Func<WorkSetRunWindow, WorkResult, uint, bool> _output;
    private SequentialCopyPasteSession? _collection;
    private uint _number;
    private WorkResult? _result;

    internal WorkSetRunWindow(WorkSet set, AppSettings settings, string source, uint number, ForegroundApp app,
        DateTime now, Func<WorkSetRunWindow, WorkResult, uint, bool> output)
    {
        InitializeComponent();
        Title = set.Name;
        _source = source;
        _number = number;
        _app = app;
        _now = now;
        _output = output;
        _engine = new(set, settings);
        _form = new(_engine.Validate());
        _form.Build(Fields);
        Collection.Visibility = set.Steps.Any(s => s.Kind == WorkStepKind.Collect) ? Visibility.Visible : Visibility.Collapsed;
        foreach (var item in _engine.Templates)
        {
            var values = new PaletteCatalog(settings, app, source, now).Values(item);
            foreach (var def in TemplateEngine.GetChoiceDefinitions(item.Text))
            {
                if (_choices.ContainsKey(def.Name)) continue;
                Fields.Children.Add(new TextBlock { Text = def.Name, Margin = new Thickness(0,8,0,4) });
                var options = def.Options.Select(s => TemplateEngine.ResolveChoiceOption(s, now, item.SequenceValue, values)).ToList();
                if (def.AllowMultiple)
                {
                    var boxes = options.Select(s => new CheckBox { Content = new TextBlock { Text = s } }).ToArray();
                    foreach (var box in boxes) Fields.Children.Add(box);
                    _choices[def.Name] = () => TemplateEngine.JoinChoices(options,
                        Enumerable.Range(0, boxes.Length).Where(i => boxes[i].IsChecked == true).ToArray());
                }
                else
                {
                    var combo = new ComboBox { ItemsSource = options, SelectedIndex = 0 };
                    Fields.Children.Add(combo);
                    _choices[def.Name] = () => combo.SelectedItem as string ?? "";
                }
            }
            foreach (var input in TemplateEngine.GetInputDefinitions(item.Text))
            {
                if (_inputs.Keys.Any(d => d.Name.Equals(input.Name, StringComparison.OrdinalIgnoreCase))) continue;
                Fields.Children.Add(new TextBlock { Text = input.Name, Margin = new Thickness(0,8,0,4) });
                var box = new TextBox { AcceptsReturn = true };
                Fields.Children.Add(box);
                _inputs[input] = box;
            }
        }
        if (_inputs.Count > 0)
        {
            var buttons = new WrapPanel();
            Fields.Children.Add(buttons);
            _capture = new FormCapture(Notice, buttons, _inputs, Build, n => _number = n);
            Build.IsEnabledChanged += (_, _) =>
            {
                if (_collection == null) Listen.IsEnabled = Single.IsEnabled = Build.IsEnabled;
            };
        }
        Fields.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) => Reset()));
        Fields.AddHandler(ComboBox.SelectionChangedEvent, new SelectionChangedEventHandler((_, _) => Reset()));
        Fields.AddHandler(CheckBox.ClickEvent, new RoutedEventHandler((_, _) => Reset()));
        Preview.Text = string.Join("\n", set.Steps.Select((s,i) => $"{i+1}　{WorkSetEngine.Label(s.Kind)}"));
        Run.Content = WorkSetEngine.Label(set.Steps[^1].Kind);
    }

    private void Reset()
    {
        _result = null;
        Run.IsEnabled = false;
        Preview.Clear();
    }

    private void ToggleCollection(object sender, RoutedEventArgs e)
    {
        Reset();
        Notice.Clear();
        if (_collection != null) { EndCollection(); return; }
        try
        {
            _collection = SequentialCopyPasteSession.Observe(SequentialCaptureTrigger.CopyKey,
                () => _collection != null && !IsActive, n =>
                {
                    if (_collection != null && n != _number && WorkflowClipboard.Matches(n, ClipboardService.GetSequenceNumber()))
                        CollectNumber(n, false);
                });
            if (!_collection.Start()) throw new InvalidOperationException();
            Build.IsEnabled = Single.IsEnabled = Fields.IsEnabled = false;
            Listen.Content = "収集終了";
        }
        catch (Exception)
        {
            EndCollection();
            Notice.ShowError("収集を開始できませんでした。");
        }
    }

    private void EndCollection()
    {
        _collection?.Dispose();
        _collection = null;
        Build.IsEnabled = Single.IsEnabled = Fields.IsEnabled = true;
        Listen.Content = "収集開始";
    }

    private void Collect(object sender, RoutedEventArgs e) => CollectNumber(ClipboardService.GetSequenceNumber(), true);

    private void CollectNumber(uint number, bool manual)
    {
        if (ClipboardService.TryReadForCapture(out var text) != ClipboardReadResult.Text ||
            !WorkflowClipboard.Matches(number, ClipboardService.GetSequenceNumber()))
        {
            if (manual) Notice.ShowError("収集できる文字列がありません。");
            else ToastWindow.ShowToast("収集を見送りました", "文字列がないか、コピー元が保存を制限しています。");
            return;
        }
        if (_collected.Count >= WorkflowList.MaxCount || _collected.Sum(v => v.Length) > WorkflowList.MaxLength - text.Length)
        {
            EndCollection();
            Notice.ShowError("収集上限を超えるため、最後のコピーは追加していません。");
            // 別のアプリでコピーしている途中なので、この画面の表示だけでは気付けない
            if (!manual) ToastWindow.ShowFailure("収集を終了しました", "収集上限を超えるため、最後のコピーは追加していません。");
            return;
        }
        Notice.Clear();
        _number = number;
        _collected.Add(text);
        Captured.Items.Add(TemplateEngine.ToSingleLine(text, 55));
        Reset();
    }

    private void Undo(object sender, RoutedEventArgs e)
    {
        if (_collected.Count == 0) return;
        _collected.RemoveAt(_collected.Count-1);
        Captured.Items.RemoveAt(Captured.Items.Count-1);
        Reset();
    }

    private void Check(object sender, RoutedEventArgs e)
    {
        Reset();
        Notice.Clear();
        if (!_form.Validate()) return;
        try
        {
            var inputs = _inputs.ToDictionary(p => p.Key.Name, p => p.Value.Text.Trim(), StringComparer.OrdinalIgnoreCase);
            foreach (var item in _engine.Templates)
                foreach (var input in TemplateEngine.GetInputDefinitions(item.Text))
                    if (inputs[input.Name].Length == 0 || input.Patterns.Any(p => !TemplateEngine.TryExtractByRegex(inputs[input.Name], p, out _)))
                        throw new FormatException($"「{input.Name}」の入力を確認してください。");
            _result = _engine.Render(_source, _collected, _app, _now, _form.Answers, inputs,
                _choices.ToDictionary(p => p.Key, p => p.Value(), StringComparer.OrdinalIgnoreCase));
            Preview.Text = string.Join("\n\n", _result.Values.Items.Select((v,i) => $"{i+1}　{v.Value}"));
            Run.IsEnabled = true;
        }
        catch (FormatException error) { Preview.Text = error.Message; }
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        if (_result == null || !Build.IsEnabled) return;
        Run.IsEnabled = false;
        if (_output(this, _result, _number)) DialogResult = true;
        else Reset();
    }

    public void Dispose()
    {
        EndCollection();
        _capture?.Dispose();
    }
}
