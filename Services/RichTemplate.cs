using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed record RichOutput(string Text, Dictionary<string, byte[]> Payload);

// 元の CF_HTML は再シリアライズしない。文字列が対応付けられた箇所だけを
// 置換し、アプリ固有のタグ・属性・SourceURL・前後の文脈をそのまま残す。
internal sealed class RichTemplate
{
    internal const string Error = "元の書式と本文の対応、または展開後のサイズを確認してください。";
    private sealed record Slot(int HtmlStart, int HtmlLength, int PlainStart, int PlainLength,
        string Original, int Line, Element[] Parents);

    private sealed record Element(string Name, bool Locked, int Start, string Opening)
    {
        internal int CloseStart { get; set; }
        internal int End { get; set; }
        internal bool Inline => Name is "a" or "b" or "strong" or "i" or "em" or "u" or "s" or "strike"
            or "span" or "font" or "mark" or "small" or "big" or "sub" or "sup" or "code" or "del" or "ins";
    }

    internal int? LineKey(int index) => _slots.ElementAtOrDefault(index)?.Line;
    private readonly List<Slot> _slots = [];
    private readonly List<string> _locked = [];
    private readonly string _plain, _header, _before, _fragment, _after;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex Offset = new(
        @"(?m)^(StartHTML|EndHTML|StartFragment|EndFragment|StartSelection|EndSelection):[ \t]*([0-9]{1,10})",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    internal string[] InitialParts => _slots.Select(s => TemplateEngine.EscapeLiteral(s.Original)).ToArray();
    internal string[] Labels => _slots.Select((s, i) => $"{i + 1}　" +
        (s.HtmlLength == 0 ? "末尾に追加" : TemplateEngine.ToSingleLine(s.Original, 48))).ToArray();
    internal string ProtectedText => string.Join("　", _locked);

    internal static RichTemplate? Parse(Dictionary<string, byte[]>? data)
    {
        if (data == null || !ClipboardService.IsValidSnapshot(data)
            || !data.TryGetValue("HTML Format", out var html)
            || !data.TryGetValue("UnicodeText", out var text) || text.Length % 2 != 0
            || data.Keys.Any(k => k is not ("HTML Format" or "UnicodeText" or "Chromium Web Custom MIME Data Format")))
            return null;
        try { return new RichTemplate(html, Encoding.Unicode.GetString(text).Split('\0', 2)[0]); }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException or RegexMatchTimeoutException)
        {
            return null;
        }
    }

    private RichTemplate(byte[] html, string plain)
    {
        _plain = plain;
        var first = Offset.Match(Encoding.ASCII.GetString(html, 0, Math.Min(4096, html.Length)));
        if (first.Groups[1].Value != "StartHTML"
            || !int.TryParse(first.Groups[2].Value, out int start) || start > 4096 || start > html.Length)
            throw new FormatException();
        _header = Utf8.GetString(html, 0, start);
        var offsets = Offset.Matches(_header)
            .ToDictionary(m => m.Groups[1].Value, m => int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture));
        if (!offsets.ContainsKey("StartHTML") || !offsets.TryGetValue("EndHTML", out int end)
            || !offsets.TryGetValue("StartFragment", out int from) || !offsets.TryGetValue("EndFragment", out int to)
            || start > from || from >= to || to > end || end > html.Length
            || offsets.GetValueOrDefault("StartSelection", from) != from
            || offsets.GetValueOrDefault("EndSelection", to) != to)
            throw new FormatException();
        _before = Utf8.GetString(html, start, from - start);
        _fragment = Utf8.GetString(html, from, to - from);
        _after = Utf8.GetString(html, to, end - to);
        if (_fragment.Contains('\0')) throw new FormatException();
        MapText();
    }

    // 対応するのは通常のテキストと入れ子タグ。引用符内の > はタグ終端ではない。
    private static readonly Regex Tokens = new(
        """\G(?:<!--[\s\S]*?-->|<(/?)([a-zA-Z][\w:-]*)(?:[^"'<>]|"[^"]*"|'[^']*')*>|[^<]+)""",
        RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));
    private static readonly Regex Protected = new(
        """mention|contenteditable\s*=\s*['"]?false|data-user-id|data-mri""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private void MapText()
    {
        var stack = new Stack<Element>();
        Element[] appendParents = [];
        int line = 0;
        int cursor = 0, pos = 0, count = 0;
        int appendAt = _fragment.Length;
        bool aligned = true;
        string comparable = _plain.Replace('\u00a0', ' ');
        foreach (Match token in Tokens.Matches(_fragment))
        {
            if (++count > 10000 || token.Index != pos) throw new FormatException();
            pos += token.Length;
            string raw = token.Value;
            if (raw.StartsWith("<!--", StringComparison.Ordinal)) continue;
            bool locked = stack.TryPeek(out var parent) && parent.Locked;
            if (raw[0] == '<')
            {
                string tag = token.Groups[2].Value.ToLowerInvariant();
                if (tag is "script" or "style" or "textarea" or "title" or "iframe" or "svg" or "template")
                    throw new FormatException();
                if (tag is "br" or "p" or "div" or "li" or "tr" or "hr" or "blockquote" or "pre"
                    or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                    line = _slots.Count;
                if (token.Groups[1].Length != 0)
                {
                    if (!stack.TryPop(out var previous) || previous.Name != tag) throw new FormatException();
                    previous.CloseStart = token.Index;
                    previous.End = pos;
                    // 最後の段落が閉じる前に足す。メンションやリンクの内側には追加しない。
                    if (!previous.Locked && tag is ("p" or "div" or "li") && appendAt == _fragment.Length
                        && !stack.Any(t => t.Name == "a"))
                    {
                        appendAt = token.Index;
                        appendParents = [previous, .. stack];
                    }
                }
                else if (tag is not ("br" or "img" or "hr" or "wbr" or "meta" or "link" or "input" or "col")
                    && !raw.EndsWith("/>", StringComparison.Ordinal))
                {
                    if (stack.Count >= 256) throw new FormatException();
                    stack.Push(new Element(tag, locked || tag == "at" || Protected.IsMatch(raw), token.Index, raw));
                }
                continue;
            }

            string decoded = WebUtility.HtmlDecode(raw).Replace('\u00a0', ' ');
            if (string.IsNullOrWhiteSpace(decoded)) continue;
            appendAt = _fragment.Length;
            appendParents = [];
            if (!aligned) continue;
            string core = decoded.Trim();
            // Teams の表示名では @ が片方の形式にだけ含まれることがある。
            locked |= core.StartsWith('@');
            string key = locked ? core.TrimStart('@').TrimStart() : core;
            if (key.Length == 0) continue;
            int index = comparable.IndexOf(key, cursor, StringComparison.Ordinal);
            if (index < 0 || !IsGap(comparable.AsSpan(cursor, index - cursor)))
            {
                aligned = false;
                continue;
            }
            var gap = comparable.AsSpan(cursor, index - cursor);
            if (gap.ContainsAny('\r', '\n')) line = _slots.Count;
            bool prefixed = gap.Contains('@');
            cursor = index + key.Length;
            if (locked || prefixed)
            {
                _locked.Add(core);
                continue;
            }
            // 外側の空白は元の断片に残し、タグ間の区切りを保つ。
            int left = 0, right = raw.Length;
            while (left < right && char.IsWhiteSpace(raw[left])) left++;
            while (right > left && char.IsWhiteSpace(raw[right - 1])) right--;
            string original = WebUtility.HtmlDecode(raw[left..right]);
            if (original.Trim() != original)
            {
                // &nbsp; などをタグ境界で消さない。
                while (left < right && raw.AsSpan(left).StartsWith("&nbsp;")) left += 6;
                while (right - left >= 6 && raw.AsSpan(0, right).EndsWith("&nbsp;")) right -= 6;
                original = WebUtility.HtmlDecode(raw[left..right]);
            }
            if (original.Replace('\u00a0', ' ') != core)
            {
                aligned = false;
                continue;
            }
            _slots.Add(new(token.Index + left, right - left, index, core.Length, original, line, stack.ToArray()));
            if (_slots.Count > 256) throw new FormatException();
        }
        if (stack.Count != 0 || pos != _fragment.Length) throw new FormatException();
        if (!aligned || !IsGap(comparable.AsSpan(cursor)))
        {
            // 表示名や空白の対応が曖昧な場合も既存内容を変更しない末尾追加は可能。
            _slots.Clear();
            _locked.Clear();
            _locked.Add(TemplateEngine.ToSingleLine(_plain, 300));
        }
        _slots.Add(new(appendAt, 0, _plain.Length, 0, "", _slots.Count, appendParents));
    }

    private static bool IsGap(ReadOnlySpan<char> gap)
    {
        foreach (char c in gap)
            if (!char.IsWhiteSpace(c) && c is not ('@' or '\u200b' or '\ufeff')) return false;
        return true;
    }

    // 文字だけを span で囲んでも親のリンクや下線は解除できない。専用のタグは取り除き、
    // 複数行をまたぐタグは対象部分の前で閉じて後ろで再開する。保護部分には触れない。
    private int AppendPlain(StringBuilder html, int previous, Slot slot, string escaped)
    {
        int start = slot.HtmlStart, end = start + slot.HtmlLength;
        var close = new StringBuilder();
        var reopen = new Stack<string>();
        bool inherited = false;
        foreach (var parent in slot.Parents)
        {
            if (!parent.Inline)
            {
                // 段落やリストなどの構造は残し、ブロックからの継承を文字部分で打ち消す。
                inherited = slot.Parents.Any(p => !p.Inline && (p.Opening.Contains(' ')
                    || p.Name is not ("div" or "p" or "li" or "ul" or "ol")));
                break;
            }
            if (parent.Start + parent.Opening.Length == start)
                start = parent.Start;
            else
                close.Append("</").Append(parent.Name).Append('>');
            if (parent.CloseStart == end)
                end = parent.End;
            else
                reopen.Push(parent.Opening);
        }

        html.Append(_fragment, previous, start - previous).Append(close);
        if (inherited)
            html.Append("<span style=\"font:initial;color:initial;text-decoration:none;background:transparent\">");
        html.Append(escaped);
        if (inherited) html.Append("</span>");
        foreach (string opening in reopen) html.Append(opening);
        return end;
    }

    internal RichOutput? Render(ClipItem item, DateTime now, ExpandValues values)
    {
        if (item.RichParts is not { } parts || parts.Length != _slots.Count || item.Snapshot == null) return null;
        var text = new StringBuilder();
        var html = new StringBuilder();
        int p = 0, h = 0;
        bool changed = false;
        for (int i = 0; i < parts.Length; i++)
        {
            Slot slot = _slots[i];
            if (parts[i] == null) return null;
            // GUID や乱数も 1 回だけ評価し、同じ値から両形式を作る。
            string value = TemplateEngine.Expand(parts[i], now, item.SequenceValue, values);
            if (value.Contains('\0') || value.Length > WorkflowList.MaxLength - text.Length) return null;
            bool plainLine = item.PlainRichLines?.Contains(slot.Line) == true && (slot.HtmlLength > 0 || value.Length > 0);
            if (!plainLine && value == slot.Original) continue;
            changed = true;
            text.Append(_plain, p, slot.PlainStart - p);
            if (value == slot.Original) text.Append(_plain, slot.PlainStart, slot.PlainLength);
            else text.Append(value);
            p = slot.PlainStart + slot.PlainLength;
            string escaped = CfHtml.Escape(value).ReplaceLineEndings("<br>");
            if (plainLine)
                h = AppendPlain(html, h, slot, escaped);
            else
            {
                html.Append(_fragment, h, slot.HtmlStart - h).Append(escaped);
                h = slot.HtmlStart + slot.HtmlLength;
            }
            if (html.Length > ClipboardService.MaxSnapshotBytes) return null;
        }
        if (!changed) return new(_plain, item.Snapshot);
        string plain = text.Append(_plain, p, _plain.Length - p).ToString();
        if (plain.Length > WorkflowList.MaxLength) return null;
        string fragment = html.Append(_fragment, h, _fragment.Length - h).ToString();
        int delta;
        try { delta = Utf8.GetByteCount(fragment) - Utf8.GetByteCount(_fragment); }
        catch (EncoderFallbackException) { return null; }
        string header = Offset.Replace(_header, m =>
        {
            if (m.Groups[1].Value is not ("EndHTML" or "EndFragment" or "EndSelection")) return m.Value;
            string digits = m.Groups[2].Value;
            int newOffset = checked(int.Parse(digits, CultureInfo.InvariantCulture) + delta);
            return m.Value[..^digits.Length] + newOffset.ToString("D" + digits.Length, CultureInfo.InvariantCulture);
        });
        if (header.Length != _header.Length) return null;
        var result = new Dictionary<string, byte[]>(item.Snapshot)
        {
            ["UnicodeText"] = Encoding.Unicode.GetBytes(plain + '\0'),
            ["HTML Format"] = Utf8.GetBytes(header + _before + fragment + _after + '\0')
        };
        return ClipboardService.IsValidSnapshot(result) ? new(plain, result) : null;
    }
}
