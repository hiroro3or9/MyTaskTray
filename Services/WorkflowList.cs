using System.Text;
using System.Text.RegularExpressions;

namespace MyTaskTray.Services;

internal sealed record WorkflowValue(string Value, int? Row = null, int? Column = null)
{
    public Guid Id { get; } = Guid.NewGuid();
}

internal enum SplitMode { Auto, Tab, Csv, Lines, Space, Literal, Regex }

internal sealed record WorkflowList
{
    public const int MaxCount = 1000;
    public const int MaxLength = 1_000_000;
    public IReadOnlyList<WorkflowValue> Items { get; }

    public WorkflowList(IEnumerable<WorkflowValue> values)
    {
        List<WorkflowValue> list = [];
        HashSet<Guid> ids = [];
        int remaining = MaxLength;
        foreach (var item in values)
        {
            Check(list.Count + 1, item.Value.Length, remaining);
            if (!ids.Add(item.Id) || item.Value.Contains('\0')) throw new FormatException("重複した項目IDまたは無効な文字があります。");
            remaining -= item.Value.Length;
            list.Add(item);
        }
        Items = list.AsReadOnly();
    }

    private static void Check(int count, int length, int remaining = MaxLength)
    {
        if (count > MaxCount || length > remaining)
            throw new FormatException("1,000 件、合計 100 万文字以内にしてください。");
    }

    public static (WorkflowList List, SplitMode Mode) Split(string text, SplitMode mode,
        string delimiter = "", bool columns = false, bool trim = false, bool pad = false)
    {
        Check(0, text.Length);
        if (text.Length == 0) throw new FormatException("文字列が空です。");
        if (mode == SplitMode.Auto)
        {
            mode = SplitMode.Lines;
            if (HasOutsideTab(text)) mode = SplitMode.Tab;
            else if (text.Contains(','))
            {
                var csv = Table(text, ',');
                if (csv[0].Count > 1 && csv.All(r => r.Count == csv[0].Count)) mode = SplitMode.Csv;
            }
        }
        string Clean(string s) => trim ? s.Trim() : s;
        if (mode is SplitMode.Tab or SplitMode.Csv)
        {
            var rows = Table(text, mode == SplitMode.Tab ? '\t' : ',');
            int width = rows.Max(r => r.Count);
            Check(width * rows.Count, text.Length);
            if (!pad && rows.Any(r => r.Count != width))
                throw new FormatException("列数が異なります。「不足列を空欄で補う」を選択してください。");
            return (new WorkflowList(Enumerable.Range(0, width * rows.Count).Select(i =>
            {
                int row = columns ? i % rows.Count : i / width;
                int col = columns ? i / rows.Count : i % width;
                return new WorkflowValue(Clean(rows[row].ElementAtOrDefault(col) ?? ""), row + 1, col + 1);
            })), mode);
        }

        string pattern = mode switch
        {
            SplitMode.Lines => @"\r\n?|\n",
            SplitMode.Space => " ",
            _ when delimiter.Length == 0 => throw new FormatException("区切りを入力してください。"),
            SplitMode.Regex => delimiter,
            _ => Regex.Escape(delimiter)
        };
        List<WorkflowValue> items = [];
        int start = 0;
        void Add(int end)
        {
            Check(items.Count + 1, end - start);
            items.Add(new(Clean(text[start..end]), items.Count + 1, 1));
        }
        try
        {
            var regex = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(100));
            foreach (Match match in regex.Matches(text))
            {
                if (match.Length == 0) throw new FormatException("長さ 0 の一致は使用できません。");
                Add(match.Index);
                start = match.Index + match.Length;
            }
        }
        catch (RegexParseException) { throw new FormatException("正規表現が不正です。"); }
        catch (RegexMatchTimeoutException) { throw new FormatException("正規表現が時間切れになりました。"); }
        if (mode != SplitMode.Lines || start < text.Length) Add(text.Length);
        return (new(items), mode);
    }

    private static bool HasOutsideTab(string text)
    {
        bool quoted = false;
        foreach (char c in text)
        {
            if (c == '"') quoted = !quoted;
            if (c == '\t' && !quoted) return true;
        }
        return false;
    }

    private static List<List<string>> Table(string text, char separator)
    {
        List<List<string>> rows = [];
        List<string> row = [];
        StringBuilder cell = new();
        bool quoted = false, closed = false;
        int count = 0;
        for (int i = 0; i <= text.Length; i++)
        {
            bool end = i == text.Length;
            char c = end ? '\0' : text[i];
            if (quoted)
            {
                if (end) throw new FormatException($"{i + 1} 文字目で引用符が閉じていません。");
                if (c != '"') cell.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else { quoted = false; closed = true; }
            }
            else if (end || c == separator || c is '\r' or '\n')
            {
                Check(++count, cell.Length);
                row.Add(cell.ToString());
                cell.Clear();
                closed = false;
                if (c == separator) continue;
                rows.Add(row);
                row = [];
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                if (i + 1 == text.Length) break;
            }
            else if (closed || (c == '"' && cell.Length > 0))
                throw new FormatException($"{i + 1} 文字目の引用符が不正です。");
            else if (c == '"') quoted = true;
            else cell.Append(c);
        }
        return rows;
    }
}
