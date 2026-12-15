using System.Text;

namespace MyTaskTray.Services;

// 退避内容はこの実行でのみ保持する。書き込み中の番号をロック内で受け取る。
internal sealed class WorkflowClipboard(uint sequence, Dictionary<string, byte[]>? original,
    Func<uint>? readSequence = null, WorkflowClipboard.Writer? write = null)
{
    internal delegate bool Writer(Dictionary<string, byte[]> payload, IntPtr owner, uint? expected, out uint written);
    private readonly Func<uint> _read = readSequence ?? ClipboardService.GetSequenceNumber;
    private readonly Writer _write = write ?? ClipboardService.WriteFormats;
    private uint _expected = sequence;
    private bool _changed;

    internal static bool Matches(uint expected, uint current) => expected != 0 && expected == current;
    public bool Current => Matches(_expected, _read());

    public bool Write(string text, IntPtr owner)
    {
        if (!Current) return false;
        if (text.Length == 0) return true;
        var payload = new Dictionary<string, byte[]> { ["UnicodeText"] = Encoding.Unicode.GetBytes(text + '\0') };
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

internal sealed record PastePlan(WorkflowList List, WorkflowClipboard Clipboard, bool AutoTab);
