using System.Globalization;
using System.Text;
using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed record FormField(string Type, string Name, string[] Arguments, int Position)
{
    public string Definition => Type + ":" + Name + "|" + string.Join('|', Arguments.Select(a => a.Replace("|", "\\|")));

    public string Normalize(string input, bool optional)
    {
        if (Type == "check") return input == "1" ? Arguments[0] : "";
        if (string.IsNullOrWhiteSpace(input))
        {
            if (optional) return "";
            throw new FormatException($"「{Name}」は必須です。");
        }
        var culture = CultureInfo.InvariantCulture;
        switch (Type)
        {
            case "ask" when input.IndexOfAny(['\r','\n']) >= 0:
                throw new FormatException($"「{Name}」は 1 行で入力してください。");
            case "select" when !Arguments.Contains(input):
                throw new FormatException($"「{Name}」を選択してください。");
            case "number":
                string raw = JapaneseText.Narrow(input.Trim());
                if (decimal.TryParse(raw, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, culture, out var n))
                    return n.ToString("0.############################", culture);
                throw new FormatException($"「{Name}」は桁区切りなしの数値で入力してください。");
            case "calendar":
                if (DateOnly.TryParseExact(input, "yyyy/MM/dd", culture, DateTimeStyles.None, out var date))
                    return date.ToString("yyyy/MM/dd", culture);
                throw new FormatException($"「{Name}」の日付を確認してください。");
            case "timepicker":
                if (TimeOnly.TryParseExact(JapaneseText.Narrow(input.Trim()), ["H:mm", "HH:mm"], culture,
                    DateTimeStyles.None, out var time)) return time.ToString("HH:mm", culture);
                throw new FormatException($"「{Name}」を時:分で入力してください。");
            default: return input;
        }
    }
}

internal static class FormHistory
{
    private static readonly Dictionary<string, Dictionary<string,string>> Values = [];

    public static string Initial(ClipItem item, FormField field)
    {
        if (item.RememberFields.Contains(field.Name) && Values.TryGetValue(item.Id, out var values)
            && values.TryGetValue(field.Definition, out var value)) return value;
        return field.Type == "ask" ? field.Arguments.FirstOrDefault() ?? "" : "";
    }

    public static void Commit(ClipItem item, IReadOnlyDictionary<string,string> answers)
    {
        Dictionary<string,string> saved = Values.TryGetValue(item.Id, out var previous) ? new(previous) : [];
        foreach (var field in TemplateEngine.FormFields(item.Text))
            if (item.RememberFields.Contains(field.Name) && answers.TryGetValue(field.Name, out string? answer))
                saved[field.Definition] = answer;
        if (saved.Count > 0) Values[item.Id] = saved;
        else Values.Remove(item.Id);
    }

    public static void Prune(IEnumerable<ClipItem> items)
    {
        var valid = items.Where(i => i.UseForms).ToDictionary(i => i.Id);
        foreach (var id in Values.Keys.ToList())
        {
            if (!valid.TryGetValue(id, out var item)) { Values.Remove(id); continue; }
            try
            {
                var fields = TemplateEngine.FormFields(item.Text).Where(f => item.RememberFields.Contains(f.Name));
                foreach (var key in Values[id].Keys.Except(fields.Select(f => f.Definition)).ToList()) Values[id].Remove(key);
            }
            catch (FormatException) { Values.Remove(id); }
        }
    }
}

public static partial class TemplateEngine
{
    private static FormField? ParseForm(string inner, int position)
    {
        int split = inner.IndexOf(':');
        if (split < 0) return null;
        string kind = inner[..split].Trim().ToLowerInvariant();
        if (kind is not ("ask" or "multiline" or "number" or "calendar" or "timepicker" or "select" or "check"))
            return null;
        List<string> parts = [];
        StringBuilder value = new();
        for (int i = split + 1; i < inner.Length; i++)
        {
            if (inner[i] == '\\' && i+1 < inner.Length && inner[i+1] == '|') { value.Append('|'); i++; }
            else if (inner[i] == '|') { parts.Add(value.ToString()); value.Clear(); }
            else value.Append(inner[i]);
        }
        parts.Add(value.ToString());
        string name = parts[0].Trim();
        var args = parts.Skip(1).ToArray();
        bool valid = kind switch
        {
            "ask" => args.Length <= 1 && !args.Any(s => s.IndexOfAny(['\r','\n']) >= 0),
            "select" => args.Length >= 2 && !args.Any(string.IsNullOrWhiteSpace),
            "check" => args.Length == 1 && args[0].Length > 0,
            _ => args.Length == 0
        };
        if (!valid || !TemporaryMemory.ValidName(name) || inner.IndexOfAny(['{','}']) >= 0)
            throw new FormatException($"{position} 文字目の入力欄の名前と引数を確認してください。");
        return new(kind, name, args, position);
    }

    // 入力欄を調べるときだけ選択済みの枝に絞る。出力時には元の構文へ値として渡す。
    internal static string ActiveFormText(string body, IReadOnlyDictionary<string,string[]> selected, int depth = 0)
    {
        if (depth > MaxDepth) throw new FormatException("入力欄の入れ子が深すぎます。");
        StringBuilder result = new();
        for (int i = 0; i < body.Length; i++)
        {
            if (body[i] != '{') { result.Append(body[i]); continue; }
            if (i+1 < body.Length && body[i+1] == '{') { result.Append("{{"); i++; continue; }
            int close = FindClosingBrace(body, i);
            if (close < 0) { result.Append(body[i]); continue; }
            var inner = body[(i+1)..close];
            if (TryParseChoiceToken(inner, out var name, out var options, out _))
            {
                if (options != null && selected.TryGetValue(name, out var chosen))
                    result.AppendJoin(' ', chosen);
            }
            else result.Append('{').Append(inner.Contains('{') ? ActiveFormText(inner, selected, depth + 1) : inner).Append('}');
            i = close;
        }
        return result.ToString();
    }

    internal static List<FormField> FormFields(string text)
    {
        Dictionary<string, FormField> found = new(StringComparer.OrdinalIgnoreCase);
        void Visit(string body, int offset, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("入力欄の入れ子が深すぎます。");
            for (int i = 0; i < body.Length; i++)
            {
                if (body[i] != '{') continue;
                if (i+1 < body.Length && body[i+1] == '{') { i++; continue; }
                int close = FindClosingBrace(body, i);
                if (close < 0) continue;
                string inner = body[(i+1)..close];
                if (ParseForm(inner, i + offset + 1) is { } field)
                {
                    if (!found.TryAdd(field.Name, field))
                    {
                        var first = found[field.Name];
                        if (first.Type != field.Type || !first.Arguments.SequenceEqual(field.Arguments))
                            throw new FormatException($"「{field.Name}」の定義が {first.Position} 文字目と {field.Position} 文字目で異なります。");
                    }
                }
                else if (inner.Contains('{')) Visit(inner, offset + i + 1, depth + 1);
                i = close;
            }
        }
        Visit(text, 0, 0);
        return [.. found.Values];
    }
}
