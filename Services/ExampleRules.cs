using System.Text.RegularExpressions;
using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed record RuleExample(string Before, string After);
internal sealed record RuleCandidate(string Label, ClipboardMatchKind Condition, string Pattern,
    string Body, string Literals = "", int Steps = 1)
{
    internal ClipItem Create() => new()
    {
        Id = ClipItem.NewId(), Name = Label, ClipboardCondition = Condition,
        ClipboardPattern = Pattern, Text = Body
    };

    internal static string? Apply(ClipItem item, string input)
    {
        var match = ClipboardMatcher.Match(item, input);
        if (!match.IsMatch) return null;
        var output = TemplateEngine.Expand(item.Text, DateTime.Today, 1,
            new() { Clipboard = () => input, Matches = match.Captures });
        return string.IsNullOrEmpty(output) ? null : output;
    }
}

// 候補は通常のスマートアクションに変換してから全例に通す。例そのものは保存しない。
internal static class ExampleRules
{
    private const ClipboardMatchKind Pattern = ClipboardMatchKind.Regex;
    private const ClipboardMatchKind Text = ClipboardMatchKind.HasText;

    public static List<RuleCandidate> Find(IReadOnlyList<RuleExample> examples, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (examples.Count is < 1 or > 20) throw new FormatException("例は 1～20 組にしてください。");
        Dictionary<string, int> seen = [];
        for (int i = 0; i < examples.Count; i++)
        {
            var (before, after) = examples[i];
            if (string.IsNullOrWhiteSpace(before) || after.Length == 0 || before.Length > 4096 || after.Length > 4096)
                throw new FormatException($"{i+1} 組目の前後を 1～4,096 文字で入力してください。");
            if (seen.TryGetValue(before, out int prior) && examples[prior].After != after)
                throw new FormatException($"{prior+1} 組目と {i+1} 組目で同じ入力の結果が異なります。");
            seen[before] = i;
        }
        var first = examples[0];
        List<RuleCandidate> hits = [];
        HashSet<(ClipboardMatchKind,string,string)> tried = [];
        void Test(RuleCandidate candidate)
        {
            token.ThrowIfCancellationRequested();
            if (tried.Count >= 2000 || !tried.Add((candidate.Condition, candidate.Pattern, candidate.Body))) return;
            var item = candidate.Create();
            if (examples.All(e => RuleCandidate.Apply(item, e.Before) == e.After)) hits.Add(candidate);
        }
        foreach (var candidate in Bases(first))
        {
            token.ThrowIfCancellationRequested();
            if (tried.Count >= 2000) break;
            var result = RuleCandidate.Apply(candidate.Create(), first.Before);
            if (string.IsNullOrEmpty(result)) continue;
            if (result == first.After) Test(candidate);
            else if (first.After.IndexOf(result, StringComparison.Ordinal) is int pos && pos >= 0)
            {
                string prefix = first.After[..pos], suffix = first.After[(pos+result.Length)..];
                if (prefix.Length + suffix.Length > 128) continue;
                Test(candidate with
                {
                    Label = candidate.Label + " → 前後に文字を追加",
                    Body = TemplateEngine.EscapeLiteral(prefix) + candidate.Body + TemplateEngine.EscapeLiteral(suffix),
                    Literals = candidate.Literals + prefix + suffix,
                    Steps = candidate.Body == "{clip:raw}" ? 1 : 2
                });
            }
        }
        return hits.OrderBy(c => c.Steps).ThenBy(c => c.Literals.Length).Take(40).ToList();
    }

    private static IEnumerable<RuleCandidate> Bases(RuleExample example)
    {
        yield return new("原文", Text, "", "{clip:raw}");
        yield return new("前後の空白を除去", Text, "", "{clip}");
        yield return new("大文字化", Text, "", "{clip:upper}");
        yield return new("小文字化", Text, "", "{clip:lower}");
        yield return new("URL 末尾の番号", Pattern, @"^https?://[^\s?#]+/([0-9]+)$", "{match:1}");
        yield return new("URL パスの末尾", Pattern, @"^https?://[^\s?#]+/([^/?#\s]+)$", "{match:1}");
        yield return new("最初の数字列", Pattern, @"([0-9]+)", "{match:1}");
        yield return new("末尾の数字列", Pattern, @"([0-9]+)$", "{match:1}");
        yield return new("ファイル名", ClipboardMatchKind.FilePath, "", "{match:name}");
        yield return new("拡張子", Pattern, @"[\\/]?[^.\\/]+\.([^.\\/]+)$", "{match:1}");
        yield return new("拡張子を除くファイル名", Pattern, @"(?:^|[\\/])([^\\/]+)\.[^.\\/]+$", "{match:1}");
        for (int i = 1; i <= 8; i++)
            yield return new($"{i} 番目の数字列", Pattern, @"^\D*" + string.Concat(Enumerable.Repeat(@"\d+\D+", i-1)) + @"(\d+)", "{match:1}");
        foreach (var format in new[] { "yyyy/MM/dd", "yyyy-MM-dd", "yyyyMMdd", "yyyy年M月d日", "MM/dd", "M/d", "yyyy.MM.dd" })
            yield return new("日付 " + format, ClipboardMatchKind.Date, "", "{date@clip:" + format + "}");
        var (before, after) = example;
        foreach (char separator in before.Where(c => " /\\:：-_.,;|=　\t".Contains(c)).Distinct())
        {
            string escaped = Regex.Escape(separator.ToString());
            yield return new($"「{separator}」の前", Pattern, "^(.+?)" + escaped, "{match:1}");
            yield return new($"「{separator}」の後", Pattern, escaped + "(.+)$", "{match:1}");
            yield return new($"最後の「{separator}」の後", Pattern, "^.*" + escaped + "(.+)$", "{match:1}");
            foreach (char replacement in after.Where(c => " /:：-_.,;=　".Contains(c)).Distinct())
            {
                if (separator == replacement || separator is '|' or '\\') continue;
                yield return new("区切りを変更", Pattern, escaped, "{replace:{clip:raw}|" + separator + "|" + replacement + "}", replacement.ToString());
            }
        }
        if (before.IndexOf(after, StringComparison.Ordinal) is int index && index >= 0 && before != after)
        {
            string head = before[..index], tail = before[(index+after.Length)..];
            if (head.Length + tail.Length <= 128)
                yield return new("前後の固定文字を除去", Pattern, "^" + Regex.Escape(head) + "([\\s\\S]+)" +
                    Regex.Escape(tail) + "$", "{match:1}", head + tail);
        }
        int left = 0, right = 0, size = Math.Min(before.Length, after.Length);
        while (left < size && before[left] == after[left]) left++;
        while (right < size-left && before[^(right+1)] == after[^(right+1)]) right++;
        var old = before[left..(before.Length-right)];
        var next = after[left..(after.Length-right)];
        if (left + right > 0 && old.Length is > 0 and <= 64 && next.Length <= 64 && !before.Equals(old))
        {
            string Escape(string s) => TemplateEngine.EscapeLiteral(s.Replace("\\", "\\\\").Replace("|", "\\|"));
            yield return new("部分文字列を置換", Pattern, Regex.Escape(old),
                "{replace:{clip:raw}|" + Escape(old) + "|" + Escape(next) + "}", old + " → " + next);
        }
    }
}
