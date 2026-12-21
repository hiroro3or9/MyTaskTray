using System.Text;

namespace MyTaskTray.Services;

// 退避内容はこの実行でのみ保持する。書き込み後に所有者を確認した更新番号を引き継ぐ。
internal sealed class WorkflowClipboard(uint sequence, Dictionary<string, byte[]>? original,
    Func<uint>? readSequence = null, WorkflowClipboard.Writer? write = null)
{
    internal delegate bool Writer(Dictionary<string, byte[]> payload, IntPtr owner, uint? expected, out uint written);
    private readonly Func<uint> _read = readSequence ?? ClipboardService.GetSequenceNumber;
    private readonly Writer _write = write ?? ClipboardService.WriteFormats;
    private uint _expected = sequence;
    private bool _changed;

    // 選択取得用の Ctrl+C が対象アプリ由来と確認できた場合に限って引き継ぐ。
    public void AdoptSelection(uint number)
    {
        _expected = number;
        _changed = true;
    }

    public void KeepResult() => _changed = false;

    internal static bool Matches(uint expected, uint current) => expected != 0 && expected == current;
    public bool Current => Matches(_expected, _read());

    public bool Write(string text, IntPtr owner)
    {
        if (!Current) return false;
        if (text.Length == 0) return true;
        return WriteFormats(Payload(text, Models.ClipFormat.Plain), owner);
    }

    internal static Dictionary<string, byte[]> Payload(string text, Models.ClipFormat format)
    {
        var payload = new Dictionary<string, byte[]> { ["UnicodeText"] = Encoding.Unicode.GetBytes(text + '\0') };
        string? html = format switch
        {
            Models.ClipFormat.Html => text,
            Models.ClipFormat.Markdown => MarkdownRenderer.ToHtml(text),
            _ => null
        };
        if (html != null) payload["HTML Format"] = Encoding.UTF8.GetBytes(CfHtml.Build(html) + '\0');
        return payload;
    }

    public bool WriteFormats(Dictionary<string, byte[]> payload, IntPtr owner)
    {
        if (!Current || payload.Count == 0) return false;
        bool ok = _write(payload, owner, _expected, out uint written);
        if (written != 0)
        {
            _changed = true;
            _expected = written;
        }
        return ok && written != 0;
    }

    public void Restore(IntPtr owner)
    {
        if (!_changed || original == null || !Current) return;
        _changed = false;
        if (!_write(original, owner, _expected, out _))
            ToastWindow.ShowToast("復元できませんでした", "クリップボードの状態を確認してください。");
    }
}

internal sealed record PastePlan(WorkflowList List, WorkflowClipboard Clipboard, bool AutoTab, string? SetId = null, Action<int>? Sent = null,
    Models.ClipFormat Format = Models.ClipFormat.Plain, DateTimeOffset? Expires = null, bool IsSequence = false);
