using System.Text;
using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal enum MemoryDuration { Session, TenMinutes, Hour, Today }
internal sealed record MemoryValue(string Text, DateTimeOffset? Expires);

internal sealed class TemporaryMemory(Func<DateTimeOffset> clock)
{
    public static TemporaryMemory Current { get; } = new(() => DateTimeOffset.Now);
    private readonly Dictionary<string, MemoryValue> _values = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private Timer? _timer;

    public static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name)
        && name.IndexOfAny(['\r','\n','{','}','|',':']) < 0;

    public void Put(string name, string text, MemoryDuration duration)
    {
        if (!ValidName(name)) throw new ArgumentException("変数名を確認してください。");
        var now = clock();
        DateTimeOffset? expires = duration switch
        {
            MemoryDuration.TenMinutes => now.AddMinutes(10),
            MemoryDuration.Hour => now.AddHours(1),
            MemoryDuration.Today => new DateTimeOffset(now.LocalDateTime.Date.AddDays(1)),
            _ => null
        };
        lock (_gate)
        {
            _values[name.Trim()] = new(text, expires);
            Sweep();
        }
    }

    public Dictionary<string, MemoryValue> Snapshot()
    {
        lock (_gate)
        {
            Sweep();
            return new(_values, _values.Comparer);
        }
    }

    public bool Update(string oldName, string name, string text)
    {
        if (!ValidName(name)) return false;
        lock (_gate)
        {
            Sweep();
            if (!_values.Remove(oldName, out var entry)) return false;
            _values[name.Trim()] = entry with { Text = text };
            Sweep();
            return true;
        }
    }

    public void Remove(string? name = null)
    {
        lock (_gate)
        {
            if (name == null) _values.Clear();
            else _values.Remove(name);
            Sweep();
        }
    }

    private void Sweep()
    {
        var now = clock();
        foreach (var name in _values.Where(p => p.Value.Expires <= now).Select(p => p.Key).ToArray())
            _values.Remove(name);
        if (_values.Values.Min(v => v.Expires) is not { } first)
        {
            _timer?.Dispose();
            _timer = null;
            return;
        }
        _timer ??= new Timer(_ => { lock (_gate) Sweep(); });
        _timer.Change(first - now, Timeout.InfiniteTimeSpan);
    }
}

internal sealed record VariableValues(Dictionary<string, string> Resolved, List<string> Missing,
    DateTimeOffset? Expires)
{
    internal bool Expired => Expires <= DateTimeOffset.Now;
    internal static VariableValues? Read(ClipItem item, IReadOnlyDictionary<string, string> fixedValues,
        TemporaryMemory? memory = null)
    {
        if (!item.UseVariables) return null;
        var keys = TemplateEngine.VariableKeys(item.Text);
        if (keys.Count == 0) return null;
        var temporary = (memory ?? TemporaryMemory.Current).Snapshot();
        Dictionary<string,string> found = new(StringComparer.OrdinalIgnoreCase);
        List<string> missing = [];
        DateTimeOffset? expires = null;
        foreach (string key in keys)
        {
            if (key.StartsWith("memory:", StringComparison.Ordinal))
            {
                if (!temporary.TryGetValue(key[7..], out var value)) { missing.Add(key); continue; }
                found[key] = value.Text;
                if (value.Expires.HasValue && (expires == null || expires > value.Expires)) expires = value.Expires;
            }
            else if (fixedValues.TryGetValue(key[4..], out var fixedValue)) found[key] = fixedValue;
            else missing.Add(key);
        }
        return new(found, missing, expires);
    }
}

public static partial class TemplateEngine
{
    private static string? VariableKey(string token)
    {
        int pos = token.IndexOf(':');
        if (pos < 0) return null;
        string kind = token[..pos].Trim().ToLowerInvariant();
        var name = token[(pos+1)..].Trim();
        return kind is "var" or "memory" && TemporaryMemory.ValidName(name) ? kind + ":" + name : null;
    }

    internal static List<string> VariableKeys(string text)
    {
        List<string> keys = [];
        WalkVariables(text, key => { keys.Add(key); return null; }, 0);
        return [.. keys.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    internal static string RenameVariable(string text, string key, string replacement)
        => WalkVariables(text, name => name.Equals(key, StringComparison.OrdinalIgnoreCase) ? replacement : null, 0);

    private static string WalkVariables(string text, Func<string,string?> visit, int depth)
    {
        if (depth > MaxDepth) return text;
        StringBuilder result = new();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '{' && i+1 < text.Length && text[i+1] == '{')
            {
                result.Append("{{");
                i++;
                continue;
            }
            int end = text[i] == '{' ? FindClosingBrace(text, i) : -1;
            if (end < 0)
            {
                result.Append(text[i]);
                continue;
            }
            var inner = text[(i+1)..end];
            string value = VariableKey(inner) is { } key ? visit(key) ?? inner
                : inner.Contains('{') ? WalkVariables(inner, visit, depth+1) : inner;
            result.Append('{').Append(value).Append('}');
            i = end;
        }
        return result.ToString();
    }
}
