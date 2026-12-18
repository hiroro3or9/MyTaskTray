using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed record WorkResult(WorkflowList Values, WorkStep Final, List<string?> SequenceIds,
    DateTimeOffset? Expires)
{
    internal bool Expired => Expires <= DateTimeOffset.Now;
}

// 送信前は複製した項目だけを採番する。実際の採番は送出済みの位置から行う。
internal sealed class WorkSetEngine(WorkSet set, AppSettings settings)
{
    internal static string Label(WorkStepKind kind) => kind switch
    {
        WorkStepKind.Clipboard => "起動時のコピーを取得",
        WorkStepKind.Collect => "収集一覧を取得",
        WorkStepKind.Split => "分割",
        WorkStepKind.Transform => "変換",
        WorkStepKind.Join => "結合",
        WorkStepKind.Item => "登録項目を出力に追加",
        WorkStepKind.Template => "本文を出力に追加",
        WorkStepKind.Append => "作業一覧を出力に追加",
        WorkStepKind.Paste => "順番に貼り付け",
        WorkStepKind.Copy => "コピー",
        WorkStepKind.Memory => "一時メモリに保存",
        _ => throw new FormatException("未対応の手順です。")
    };

    private ClipItem Item(WorkStep step) => step.Kind == WorkStepKind.Template
        ? new() { Id = step.Id, Text = step.Argument, UseForms = true, UseVariables = true }
        : settings.Items.FirstOrDefault(i => !i.IsSeparator && i.Id == step.Reference)
            ?? throw new FormatException("参照先の登録項目がありません。");

    private SelectionRule Rule(WorkStep step) => SelectionTransforms.Normalize(settings.SelectionRules)
        .FirstOrDefault(r => r.Id == step.Reference) ?? throw new FormatException("変換を選択してください。");

    internal ClipItem Validate()
    {
        if (string.IsNullOrWhiteSpace(set.Name) || set.Version != 1) throw new FormatException("作業セットの名前と版を確認してください。");
        if (set.Steps.Count == 0 || !set.Steps.Last().Final || set.Steps.Count(s => s.Final) != 1)
            throw new FormatException("最後に出力操作を 1 つだけ指定してください。");
        if (set.Steps.Select(s => s.Id).Distinct().Count() != set.Steps.Count) throw new FormatException("手順 ID が重複しています。");
        List<string> templates = [];
        Dictionary<string,ChoiceDefinition> choices = new(StringComparer.OrdinalIgnoreCase);
        bool work = false, output = false;
        for (int i = 0; i < set.Steps.Count; i++)
        {
            var step = set.Steps[i];
            try
            {
                _ = Label(step.Kind);
                if (step.Kind is WorkStepKind.Clipboard or WorkStepKind.Collect) work = true;
                if (!work && (step.FromWork || step.Kind is WorkStepKind.Split or WorkStepKind.Transform or WorkStepKind.Join or WorkStepKind.Append))
                    throw new FormatException("先に起動時のコピーか収集一覧を取得してください。");
                if (step.Kind == WorkStepKind.Transform) _ = Rule(step);
                if (step.Kind is WorkStepKind.Template or WorkStepKind.Item)
                {
                    var item = Item(step);
                    if (item.IsSnapshot || item.HasFormat || item.UsesEachLine)
                        throw new FormatException("書式付き・そのまま登録・行ごと適用は使用できません。");
                    if (step.Kind == WorkStepKind.Template && item.UsesSequence)
                        throw new FormatException("連番は登録項目で使用してください。");
                    foreach (var choice in TemplateEngine.GetChoiceDefinitions(item.Text))
                    {
                        if (!choices.TryAdd(choice.Name, choice) &&
                            (choices[choice.Name].AllowMultiple != choice.AllowMultiple ||
                             !choices[choice.Name].Options.SequenceEqual(choice.Options)))
                            throw new FormatException($"選択肢「{choice.Name}」の定義が異なります。");
                        if (choice.Options.Any(o => TemplateEngine.VariableKeys(o).Count > 0 ||
                            (item.UseForms && TemplateEngine.FormFields(o).Count > 0)))
                            throw new FormatException("選択肢の内側にあるフォーム・変数は本文に移してください。");
                    }
                    if (item.UseForms) templates.Add(item.Text);
                    output = true;
                }
                if (step.Kind == WorkStepKind.Append) output = true;
                if (step.Final && !step.FromWork && !output) throw new FormatException("出力一覧が空です。");
                if (step.Kind == WorkStepKind.Memory && !TemporaryMemory.ValidName(step.Argument))
                    throw new FormatException("保存先の一時メモリ名を入力してください。");
            }
            catch (FormatException error) { throw new FormatException($"手順 {i+1}　{error.Message}"); }
        }
        var shared = new ClipItem { Text = string.Join("\n", templates), UseForms = true, Id = set.Id };
        _ = TemplateEngine.FormFields(shared.Text);
        return shared;
    }

    internal IEnumerable<ClipItem> Templates => set.Steps.Where(s => s.Kind is WorkStepKind.Template or WorkStepKind.Item).Select(Item);

    internal WorkResult Render(string original, IReadOnlyList<string> collected, ForegroundApp app, DateTime now,
        IReadOnlyDictionary<string,string> answers, IReadOnlyDictionary<string,string> inputs,
        IReadOnlyDictionary<string,string> choices, bool sample = false)
    {
        Validate();
        WorkflowList work = new([]);
        List<WorkflowValue> output = [];
        List<string?> ids = [];
        Dictionary<string,ClipItem> counters = [];
        DateTimeOffset? expires = null;
        void Add(string value, string? id = null)
        {
            if (output.Count >= WorkflowList.MaxCount || output.Sum(v => v.Value.Length) > WorkflowList.MaxLength - value.Length)
                throw new FormatException("出力の件数または文字数が上限を超えます。");
            output.Add(new(value));
            ids.Add(id);
        }
        string One() => work.Items.Count == 1 ? work.Items[0].Value : throw new FormatException("作業一覧を 1 件にしてください。");
        for (int i = 0; i < set.Steps.Count; i++)
        {
            var step = set.Steps[i];
            string arg = step.Argument;
            try
            {
                switch (step.Kind)
                {
                    case WorkStepKind.Clipboard:
                        if (original.Length == 0) throw new FormatException("起動時に使用できる文字列がありません。");
                        work = new([new(original)]);
                        break;
                    case WorkStepKind.Collect:
                        if (collected.Count == 0) throw new FormatException("文字列を収集してください。");
                        work = new(collected.Select(v => new WorkflowValue(v)));
                        break;
                    case WorkStepKind.Split:
                        var mode = arg switch { "" => SplitMode.Auto, "改行" => SplitMode.Lines, "タブ" => SplitMode.Tab,
                            "CSV" => SplitMode.Csv, _ => SplitMode.Literal };
                        work = WorkflowList.Split(One(), mode, arg, trim: step.Trim).List;
                        break;
                    case WorkStepKind.Transform:
                        var rule = Rule(step);
                        work = new(work.Items.Select(v =>
                        {
                            var result = SelectionTransforms.Apply(rule, v.Value);
                            if (!result.Available) throw new FormatException(result.Error);
                            return new WorkflowValue(result.Text);
                        }));
                        break;
                    case WorkStepKind.Join:
                        var join = new WorkflowJoin(arg == "改行" ? "\r\n" : arg == "タブ" ? "\t" : arg,
                            Trim: step.Trim, Unique: step.Unique);
                        work = new([new(join.Render(work).Text)]);
                        break;
                    case WorkStepKind.Append:
                        foreach (var value in work.Items) Add(value.Value);
                        break;
                    case WorkStepKind.Item:
                    case WorkStepKind.Template:
                        var source = step.FromWork ? One() : original;
                        var item = Item(step);
                        if (item.HasAppCondition && !sample && (!app.IsKnown || !AppContextMatcher.Matches(item, app)))
                            throw new FormatException("対象アプリの条件に合いません。");
                        var match = ClipboardMatcher.Match(item, source);
                        if (!match.IsMatch) throw new FormatException("コピー条件に合いません。");
                        if (item.UsesSequence)
                        {
                            if (!counters.ContainsKey(item.Id)) counters[item.Id] = item.Clone();
                            item = counters[item.Id];
                        }
                        var catalog = new PaletteCatalog(settings, app, source, now);
                        if (sample && item.UseVariables && TemplateEngine.VariableKeys(item.Text).Count > 0)
                            throw new FormatException("テストでは実際の変数を参照できません。");
                        var vars = catalog.Variables(item);
                        if (vars is { Missing.Count: > 0 }) throw new FormatException("未登録の変数　" + string.Join("、", vars.Missing));
                        if (vars?.Expires is { } end && (expires == null || end < expires)) expires = end;
                        var expanded = catalog.Preview(new("", "", Item: item, Rows: [match.Captures]), inputs, choices, vars,
                            item.UseForms ? answers : null);
                        if (!expanded.CanExecute || expanded.NeedsInput) throw new FormatException(expanded.Error);
                        Add(expanded.Text, item.UsesSequence ? item.Id : null);
                        if (item.UsesSequence) item.AdvanceSequence();
                        break;
                    default:
                        var values = step.FromWork ? work : new WorkflowList(output);
                        if (values.Items.Count == 0 || values.Items.All(v => v.Value.Length == 0))
                            throw new FormatException("出力する文字列がありません。");
                        if (step.Kind != WorkStepKind.Paste && values.Items.Count != 1)
                            throw new FormatException("コピー・一時メモリ保存は 1 件にしてください。");
                        return new(values, step, step.FromWork ? [] : ids, expires);
                }
            }
            catch (FormatException error) { throw new FormatException($"手順 {i+1}　{error.Message}"); }
        }
        throw new FormatException("出力操作がありません。");
    }
}
