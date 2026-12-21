using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed record PaletteOutput(string Text, string Error = "", bool NeedsInput = false, DateTimeOffset? Expires = null)
{
    internal Dictionary<string, byte[]>? Payload { get; init; }
    internal Func<int, string>? ExpandSequence { get; init; }
    internal uint? CapturedSequence { get; init; }
    internal IReadOnlyDictionary<string,string>? FormAnswers { get; init; }
    internal Dictionary<string, string>? SaveAfterOutput { get; init; }
    public bool Expired => Expires <= DateTimeOffset.Now;
    public bool CanExecute => Error.Length == 0;
    public static PaletteOutput Invalid(string reason) => new("", reason);
}

internal sealed class PaletteCatalog(AppSettings settings, ForegroundApp app, string source, DateTime now)
{
    public IEnumerable<PaletteEntry> Entries(TrayMenuComposition menu, bool setsOnly = false)
    {
        if (setsOnly || settings.IsActionVisible(TrayActionIds.WorkSets, true))
            foreach (var set in settings.WorkSets)
                yield return new("set:" + set.Id, set.Name, "作業セット", Set: set);
        if (setsOnly) yield break;
        foreach (var item in settings.Items)
        {
            if (item.IsSeparator || (item.HasAppCondition && !app.IsKnown) || !AppContextMatcher.Matches(item, app)) continue;
            IReadOnlyList<IReadOnlyDictionary<string, string>>? rows = null;
            if (item.HasSmartCondition)
            {
                if (source.Length == 0) continue;
                var match = ClipboardMatcher.MatchEach(item, source);
                if (!match.IsMatch) continue;
                rows = [.. match.Rows.Select(r => r.Captures)];
            }
            yield return new("item:" + item.Id, item.DisplayLabel, item.Category, item.Text,
                item.ExpansionTrigger, Item: item, Rows: rows);
        }
        if (source.Length is > 0 and <= SelectionTransforms.Limit)
            foreach (var rule in SelectionTransforms.Normalize(settings.SelectionRules).Where(r => r.Custom && r.Visible))
                yield return new("rule:" + rule.Id, rule.Name, "ユーザー変換", rule.Search, Rule: rule);

        foreach (var (action, availability) in menu.WorkTools.Concat(menu.ContextualActions))
            if (action.Id != TrayActionIds.WorkSets && availability.IsEnabled && availability.IsVisible)
                yield return new("tool:" + action.Id, action.Label, "作業ツール", action.ToolTip, Tool: action);
    }

    internal VariableValues? Variables(ClipItem item) => VariableValues.Read(item, settings.FixedVariables);

    internal ExpandValues Values(ClipItem item) => new()
    {
        Sprint = settings.Sprint, Clipboard = () => source,
        AppName = app.IsKnown && app.Name.Length > 0 ? app.Name : null,
        AppTitle = app.IsKnown && app.Title.Length > 0 ? app.Title : null,
        ValueTransform = ClipboardService.GetValueTransform(item.Format)
    };

    public PaletteOutput Preview(PaletteEntry entry, IReadOnlyDictionary<string, string>? inputs = null,
        IReadOnlyDictionary<string, string>? choices = null, VariableValues? variables = null,
        IReadOnlyDictionary<string,string>? fields = null)
    {
        try
        {
            if (entry.Rule is { } rule)
            {
                var result = SelectionTransforms.Apply(rule, source);
                return new(result.Text, result.Error);
            }
            if (entry.Set is { } set)
            {
                new WorkSetEngine(set, settings).Validate();
                return new(string.Join("\n", set.Steps.Select((s, i) => $"{i+1}　{WorkSetEngine.Label(s.Kind)}")));
            }
            if (entry.Tool is { } tool)
            {
                if (entry.Launch) return new(tool.ToolTip);
                if (tool.Id == TrayActionIds.RemoveBlankLines) return Checked(ClipboardTextActions.RemoveBlankLines(source));
                if (tool.Id is TrayActionIds.JsonFormat or TrayActionIds.JsonMinify &&
                    ClipboardTextActions.TryFormatJson(source, tool.Id == TrayActionIds.JsonFormat, out var json))
                    return Checked(json);
                return PaletteOutput.Invalid("変換できません。");
            }
            var item = entry.Item!;
            if (item.ShowOriginal && item.Snapshot is { } snapshot)
                return ClipboardService.IsValidSnapshot(snapshot)
                    ? new(item.SnapshotInfo) { Payload = snapshot } : PaletteOutput.Invalid(item.SnapshotInfo);
            if (TemplateEngine.ContainsClipboard(item.Text) && string.IsNullOrWhiteSpace(source))
                return PaletteOutput.Invalid("差し込みに使える文字列をコピーしてください。");
            if (TemplateEngine.ContainsClipboardDate(item.Text) && !TemplateEngine.CanParseClipboardDate(source))
                return PaletteOutput.Invalid("コピー内容を日付として読み取れません。");
            variables ??= Variables(item);
            bool pending = (item.UseForms && fields == null && TemplateEngine.FormFields(item.Text).Count > 0)
                || variables is { Missing.Count: > 0 } || (inputs == null && item.UsesInputs) || (choices == null && item.UsesChoices);
            var values = Values(item) with { Inputs = inputs, Choices = choices, Variables = variables?.Resolved, Fields = fields };
            if (item.IsRichTemplate)
                return item.RenderRich(now, values) is { } rich
                    ? new PaletteOutput(rich.Text, NeedsInput: pending, Expires: variables?.Expires) { Payload = rich.Payload }
                    : PaletteOutput.Invalid(RichTemplate.Error);
            var buffer = new System.Text.StringBuilder();
            int count = 0;
            foreach (string row in ExpandedLines(item, entry.Rows, now, values))
            {
                if (count++ > 0) buffer.Append('\n');
                if (row.Length > WorkflowList.MaxLength - buffer.Length)
                    return PaletteOutput.Invalid("展開結果が 100 万文字を超えます。対象を絞ってください。");
                buffer.Append(row);
            }
            var expanded = buffer.ToString();
            var output = pending ? new PaletteOutput(expanded, NeedsInput: true) : Checked(expanded);
            return output with
            {
                Expires = variables?.Expires,
                ExpandSequence = item.AskSequenceRange && item.UsesSequence
                    ? number => ExpandRows(item, entry.Rows, now, values, number) : null
            };
        }
        catch (FormatException) when (entry.Item?.UseForms == true)
        {
            return PaletteOutput.Invalid("入力欄の定義、数値、計算式を確認してください。");
        }
        catch (Exception) { return PaletteOutput.Invalid("プレビューを生成できませんでした。"); }
    }

    internal static string ExpandRows(ClipItem item, IReadOnlyList<IReadOnlyDictionary<string, string>>? rows,
        DateTime now, ExpandValues values, int? number = null)
    {
        return string.Join('\n', ExpandedLines(item, rows, now, values, number));
    }

    private static IEnumerable<string> ExpandedLines(ClipItem item, IReadOnlyList<IReadOnlyDictionary<string, string>>? rows,
        DateTime now, ExpandValues values, int? number = null)
    {
        if (rows is not { Count: > 0 })
            yield return TemplateEngine.Expand(item.Text, now, number ?? item.SequenceValue, values);
        else
            foreach (var row in rows)
                yield return TemplateEngine.Expand(item.Text, now, number ?? item.SequenceValue, values with { Matches = row });
    }

    private static PaletteOutput Checked(string s) => string.IsNullOrEmpty(s) || s.Contains('\0')
        ? PaletteOutput.Invalid("結果が空、または無効な文字を含んでいます。") : new(s);
}
