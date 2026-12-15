using System.Text;

namespace MyTaskTray.Services;

internal sealed record WorkflowJoin(string Separator, string Format = "{value}", bool Trim = false,
    bool RemoveEmpty = false, bool Unique = false, int Sort = 0, bool Quote = false)
{
    public (string Text, int Count) Render(WorkflowList input)
    {
        IEnumerable<string> values = input.Items.Select(i => Trim ? i.Value.Trim() : i.Value);
        if (RemoveEmpty) values = values.Where(v => v.Length > 0);
        if (Unique) values = values.Distinct(StringComparer.Ordinal);
        if (Sort == 1) values = values.Order(StringComparer.Ordinal);
        if (Sort == 2) values = values.OrderDescending(StringComparer.Ordinal);
        StringBuilder result = new();
        void Append(string s)
        {
            if (s.Length > WorkflowList.MaxLength - result.Length) throw new FormatException("結果が 100 万文字を超えます。");
            result.Append(s);
        }
        int index = 0;
        foreach (string value in values)
        {
            if (index++ > 0) Append(Separator);
            if (Quote)
            {
                Append("\"" + value.Replace("\"", "\"\"") + "\"");
                continue;
            }
            for (int i = 0; i < Format.Length;)
            {
                var rest = Format.AsSpan(i);
                if (rest.StartsWith("{value}")) { Append(value); i += 7; }
                else if (rest.StartsWith("{index}")) { Append(index.ToString()); i += 7; }
                else if (rest.StartsWith("{{") || rest.StartsWith("}}")) { Append(Format[i].ToString()); i += 2; }
                else if (Format[i] is '{' or '}') throw new FormatException($"書式の {i + 1} 文字目が不正です。");
                else Append(Format[i++].ToString());
            }
        }
        if (result.Length == 0) throw new FormatException("結合結果が空です。");
        return (result.ToString(), index);
    }
}
