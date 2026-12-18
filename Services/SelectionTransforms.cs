using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed record SelectionCandidate(string Name, string Text, string Error = "")
{
    public bool Available => Error.Length == 0 && Text.Length > 0;
    public string Summary => Available ? TemplateEngine.ToSingleLine(Text, 46) : Error;
}

internal static class SelectionTransforms
{
    internal const int Limit = 100_000;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(200);
    private static readonly Dictionary<string, (string Label, Func<string, string> Convert)> Builtins = new()
    {
        ["wide"] = ("全角", JapaneseText.Wide),
        ["narrow"] = ("半角", JapaneseText.Narrow),
        ["hira"] = ("ひらがな", s => JapaneseText.Kana(s, true)),
        ["kata"] = ("カタカナ", s => JapaneseText.Kana(s, false)),
        ["upper"] = ("大文字", s => s.ToUpperInvariant()),
        ["lower"] = ("小文字", s => s.ToLowerInvariant()),
        ["title"] = ("単語先頭を大文字", s => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.ToLowerInvariant())),
        ["camel"] = ("camelCase", s => Identifier(s, "camel")),
        ["pascal"] = ("PascalCase", s => Identifier(s, "pascal")),
        ["snake"] = ("snake_case", s => Identifier(s, "snake")),
        ["kebab"] = ("kebab-case", s => Identifier(s, "kebab")),
        ["trim"] = ("前後の空白を除去", s => s.Trim()),
        ["spaces"] = ("すべての空白を削除", s => string.Concat(s.Where(c => !char.IsWhiteSpace(c)))),
        ["compress"] = ("行内の連続空白を圧縮", s => Regex.Replace(s, @"[^\S\r\n]{2,}", " ", RegexOptions.None, Timeout)),
        ["asc"] = ("行を昇順に並べ替え", s => Lines(s, lines => lines.Order(StringComparer.Ordinal))),
        ["desc"] = ("行を降順に並べ替え", s => Lines(s, lines => lines.OrderDescending(StringComparer.Ordinal))),
        ["unique"] = ("重複行を削除", s => Lines(s, lines => lines.Distinct(StringComparer.Ordinal))),
        ["blank"] = ("空行を削除", s => Lines(s, lines => lines.Where(l => !string.IsNullOrWhiteSpace(l)))),
        ["flat"] = ("改行を削除", s => s.Replace("\r", "").Replace("\n", "")),
        ["bullet"] = ("箇条書き", s => Lines(s, lines => lines.Select(l => "・" + l))),
        ["number"] = ("連番", s => Lines(s, lines => lines.Select((l, i) => $"{i + 1}. {l}"))),
        ["quote"] = ("引用", s => Lines(s, lines => lines.Select(l => "> " + l))),
        ["paren"] = ("丸括弧", s => "(" + s + ")"),
        ["bracket"] = ("角括弧", s => "[" + s + "]"),
        ["kagi"] = ("かぎ括弧", s => "「" + s + "」"),
        ["double"] = ("引用符", s => "\"" + s + "\""),
        ["bold"] = ("Markdown 太字", s => "**" + s + "**"),
        ["code"] = ("Markdown コード", s => "`" + s + "`")
    };

    public static List<SelectionRule> Normalize(IEnumerable<SelectionRule>? rules)
    {
        List<SelectionRule> result = [];
        HashSet<string> seen = [];
        foreach (var rule in rules ?? [])
        {
            if (rule == null || string.IsNullOrEmpty(rule.Id) || !seen.Add(rule.Id)) continue;
            if (Builtins.TryGetValue(rule.Id, out var builtin)) result.Add(new(rule.Id, builtin.Label, rule.Visible));
            else if (rule.Custom && !string.IsNullOrWhiteSpace(rule.Name) && rule.Search != null && rule.Replacement != null)
                result.Add(rule);
        }
        foreach (var (id, builtin) in Builtins)
            if (seen.Add(id)) result.Add(new(id, builtin.Label));
        return result;
    }


    private static string Identifier(string s, string mode)
    {
        string[] words = Regex.Split(s, @"[\s_-]+|(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])",
            RegexOptions.None, Timeout).Where(w => w.Length != 0).Select(w => w.ToLowerInvariant()).ToArray();
        if (mode is "snake" or "kebab") return string.Join(mode == "snake" ? "_" : "-", words);
        return string.Concat(words.Select((w, i) => mode == "camel" && i == 0 ? w : char.ToUpperInvariant(w[0]) + w[1..]));
    }

    private static string Lines(string s, Func<IEnumerable<string>, IEnumerable<string>> transform)
    {
        List<string> lines = [], endings = [];
        int start = 0;
        foreach (Match m in Regex.Matches(s, @"\r\n?|\n", RegexOptions.None, Timeout))
        {
            lines.Add(s[start..m.Index]);
            endings.Add(m.Value);
            start = m.Index + m.Length;
        }
        bool final = start == s.Length;
        if (!final) lines.Add(s[start..]);
        StringBuilder result = new();
        int index = 0;
        foreach (string line in transform(lines))
        {
            if (index > 0) result.Append(endings[index - 1]);
            result.Append(line);
            index++;
        }
        if (final && index > 0) result.Append(endings[^1]);
        return result.ToString();
    }

    internal static string? Validate(SelectionRule rule)
    {
        if (!rule.Custom) return null;
        if (string.IsNullOrWhiteSpace(rule.Name)) return "名前を入力してください。";
        if (string.IsNullOrEmpty(rule.Search)) return "検索語を入力してください。";
        if (rule.Search.Length > 1024 || rule.Replacement.Length > 1024) return "検索語と置換後は各 1,024 文字以内です。";
        try { if (rule.Regex) _ = new Regex(rule.Search, RegexOptions.None, Timeout); }
        catch (ArgumentException) { return "正規表現が不正です。"; }
        return null;
    }

    private static string Replace(SelectionRule rule, string s)
    {
        if (Validate(rule) is string error) throw new FormatException(error);
        var regex = new Regex(rule.Regex ? rule.Search : Regex.Escape(rule.Search), RegexOptions.None, Timeout);
        StringBuilder output = new();
        int start = 0;
        foreach (Match match in regex.Matches(s))
        {
            output.Append(s, start, match.Index - start);
            string value = rule.Regex ? match.Result(rule.Replacement) : rule.Replacement;
            if (value.Length > WorkflowList.MaxLength - output.Length) throw new FormatException("結果が長すぎます。");
            output.Append(value);
            start = match.Index + match.Length;
        }
        return output.Append(s, start, s.Length - start).ToString();
    }

    internal static SelectionCandidate Evaluate(string name, Func<string> convert)
    {
        try
        {
            string text = convert();
            if (text.Length == 0) return new(name, "", "空の結果では置換できません。");
            if (text.Length > WorkflowList.MaxLength || text.Contains('\0')) return new(name, "", "結果が長すぎるか無効な文字があります。");
            return new(name, text);
        }
        catch (RegexMatchTimeoutException) { return new(name, "", "正規表現が時間切れになりました。"); }
        catch (FormatException) { return new(name, "", "変換の形式または結果の長さを確認してください。"); }
        catch (Exception) { return new(name, "", "変換できませんでした。"); }
    }

    public static SelectionCandidate Apply(SelectionRule rule, string source)
        => Validate(rule) is string error ? new(rule.Name, "", error)
            : Evaluate(rule.Name, () => rule.Custom ? Replace(rule, source) : Builtins[rule.Id].Convert(source));

    public static IEnumerable<SelectionCandidate> Candidates(AppSettings settings, ForegroundApp app, string source,
        DateTime now, CancellationToken token)
    {
        int remaining = 8_000_000;
        foreach (var rule in Normalize(settings.SelectionRules).Where(r => r.Visible))
        {
            token.ThrowIfCancellationRequested();
            var result = Apply(rule, source);
            if ((remaining -= result.Text.Length) < 0) break;
            yield return result;
        }
        foreach (var item in settings.Items)
        {
            token.ThrowIfCancellationRequested();
            if (!item.HasSmartCondition || item.IsSeparator || !AppContextMatcher.Matches(item, app)) continue;
            var match = ClipboardMatcher.MatchEach(item, source);
            if (!match.IsMatch) continue;
            string label = "項目　" + item.Name;
            if (item.UseForms || item.UseVariables && TemplateEngine.VariableKeys(item.Text).Count > 0)
            {
                yield return new(label, "", "入力欄・変数を含む項目は検索パレットから実行してください。");
                continue;
            }
            if (item.IsSnapshot || item.Format != ClipFormat.Plain || item.UsesInputs || item.UsesChoices
                || item.UsesSequence || match.Count != 1 || match.Truncated)
            {
                yield return new(label, "", "入力・連番・書式付き・複数出力の項目は対象外です。");
                continue;
            }
            var result = Evaluate(label, () => TemplateEngine.Expand(item.Text, now, item.SequenceValue,
                new ExpandValues { Clipboard = () => source, Matches = match.Rows[0].Captures, Sprint = settings.Sprint,
                    AppName = app.Name, AppTitle = app.Title }));
            if ((remaining -= result.Text.Length) < 0) break;
            yield return result;
        }
        if (remaining < 0) yield return new("候補上限", "", "候補の合計文字数が上限を超えました。");
    }
}
