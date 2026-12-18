using System.Runtime.InteropServices;
using System.Text;

namespace MyTaskTray.Services;

// HTML のバイト位置や Chromium の独自データを変えないよう、HGLOBAL 形式だけを
// Win32 から直接読み書きする。OLE オブジェクトやプロセス固有のハンドルは保存しない。
public static partial class ClipboardService
{
    internal const int MaxSnapshotBytes = 8 * 1024 * 1024;

    private static readonly Dictionary<string, uint> SnapshotFormats = new()
    {
        ["UnicodeText"] = 13, ["FileDrop"] = 15, ["DeviceIndependentBitmap"] = 8,
        ["DIBV5"] = 17, ["HTML Format"] = 0, ["Rich Text Format"] = 0,
        ["Chromium Web Custom MIME Data Format"] = 0, ["PNG"] = 0,
        ["Biff12"] = 0, ["XML Spreadsheet"] = 0, ["Csv"] = 0,
    };

    private static uint FormatId(string name)
        => SnapshotFormats.TryGetValue(name, out uint id) && id != 0 ? id : RegisterClipboardFormatW(name);

    internal static bool IsValidSnapshot(Dictionary<string, byte[]> payload)
    {
        int remaining = MaxSnapshotBytes;
        foreach (var (name, bytes) in payload)
        {
            if (!SnapshotFormats.ContainsKey(name) || bytes is not { Length: > 0 }
                || bytes.Length > remaining) return false;
            remaining -= bytes.Length;
        }
        return payload.Count > 0;
    }

    internal static string SnapshotPreview(Dictionary<string, byte[]> payload)
    {
        if (payload.TryGetValue("UnicodeText", out byte[]? bytes) && bytes != null)
        {
            string text = Encoding.Unicode.GetString(bytes, 0, Math.Min(bytes.Length, 600)).Split('\0')[0];
            if (!string.IsNullOrWhiteSpace(text)) return TemplateEngine.ToSingleLine(text, 300);
        }
        return payload.ContainsKey("FileDrop") ? "ファイル（パスのみ）"
            : payload.Keys.Any(k => k is "PNG" or "DeviceIndependentBitmap" or "DIBV5") ? "画像"
            : "クリップボードの内容";
    }

    private static bool TryOpenClipboard(IntPtr owner)
    {
        for (int attempt = 0; attempt < MaxAttempts; attempt++)
        {
            if (OpenClipboard(owner)) return true;
            Thread.Sleep(RetryDelayMs);
        }
        return false;
    }

    internal static string? CaptureForRegistration(out Dictionary<string, byte[]> payload)
        => CaptureFormats(out payload, out _);

    internal static string? CaptureFormats(out Dictionary<string, byte[]> payload, out bool incomplete, bool allowEmpty = false)
    {
        incomplete = false;
        payload = new();
        if (!TryOpenClipboard(IntPtr.Zero)) return "クリップボードを開けませんでした。";
        try
        {
            bool Available(string name) => IsClipboardFormatAvailable(FormatId(name));
            if (ExclusionMarkerFormats.Any(Available) || ExclusionFlagFormats.Any(name =>
                Available(name) && (ReadBytes(FormatId(name), 64) is not { Length: >= 4 } bytes
                    || DenotesDenial(bytes))))
                return "コピー元が履歴への保存または共有を制限しています。";

            // 貼り付け側が先頭の対応形式を優先する場合に備え、元の列挙順を保つ。
            var names = SnapshotFormats.Keys.Select(name => (Id: FormatId(name), Name: name))
                .Where(pair => pair.Id != 0).ToDictionary(pair => pair.Id, pair => pair.Name);
            int remaining = MaxSnapshotBytes;
            bool any = false;
            uint id = 0;
            while ((id = EnumClipboardFormats(id)) != 0)
            {
                any = true;
                if (!names.TryGetValue(id, out string? name))
                {
                    // Unicode から再生成できる標準テキストとロケール以外は欠落を知らせる。
                    if (id is not (1 or 7 or 16)) incomplete = true;
                    continue;
                }
                // DIB と DIBV5 は Windows が相互変換するので元の形式だけを保存する。
                if (name is "DIBV5" or "DeviceIndependentBitmap"
                    && (payload.ContainsKey("DIBV5") || payload.ContainsKey("DeviceIndependentBitmap"))) continue;
                byte[]? data = ReadBytes(id, remaining);
                if (data == null) return $"{name} を読み取れないか、合計が 8 MiB を超えています。";
                payload.Add(name, data);
                remaining -= data.Length;
            }
            if (Marshal.GetLastPInvokeError() != 0) return "クリップボードの形式を取得できませんでした。";
            if (allowEmpty && !any) return null;
            return payload.Count == 0 ? "登録できる形式がありません。文字列や画像などをコピーしてください。" : null;
        }
        finally { CloseClipboard(); }
    }

    private static byte[]? ReadBytes(uint format, int limit)
    {
        IntPtr handle = GetClipboardData(format);
        if (handle == IntPtr.Zero) return null;
        nuint size = GlobalSize(handle);
        if (size == 0 || size > (nuint)limit) return null;
        IntPtr address = GlobalLock(handle);
        if (address == IntPtr.Zero) return null;
        try
        {
            byte[] bytes = new byte[(int)size];
            Marshal.Copy(address, bytes, 0, bytes.Length);
            return bytes;
        }
        finally { GlobalUnlock(handle); }
    }

    internal static bool RestoreRegistered(Dictionary<string, byte[]> payload, IntPtr owner)
        => WriteFormats(payload, owner, null, out _);

    internal static bool WriteFormats(Dictionary<string, byte[]> payload, IntPtr owner,
        uint? expected, out uint written)
    {
        written = 0;
        bool clearing = expected.HasValue && payload.Count == 0;
        if (owner == IntPtr.Zero || (!clearing && !IsValidSnapshot(payload))) return false;
        // 全形式のメモリを確保してからクリップボードを空にする。
        var pending = new Dictionary<uint, IntPtr>();
        try
        {
            foreach (var (name, bytes) in payload)
            {
                uint format = FormatId(name);
                if (format == 0) return false;
                IntPtr handle = GlobalAlloc(0x42, (nuint)bytes.Length); // GMEM_MOVEABLE | GMEM_ZEROINIT
                if (handle == IntPtr.Zero) return false;
                pending.Add(format, handle);
                IntPtr address = GlobalLock(handle);
                if (address == IntPtr.Zero) return false;
                try { Marshal.Copy(bytes, 0, address, bytes.Length); }
                finally { GlobalUnlock(handle); }
            }
            if (expected.HasValue ? !OpenClipboard(owner) : !TryOpenClipboard(owner)) return false;
            bool changed = false;
            try
            {
                if (expected.HasValue && !WorkflowClipboard.Matches(expected.Value, GetSequenceNumber())) return false;
                if (!EmptyClipboard()) return false;
                changed = true;
                foreach (var (format, handle) in pending.ToArray())
                {
                    if (SetClipboardData(format, handle) == IntPtr.Zero)
                    {
                        // 書式が欠けたまま成功したように貼り付けられるのを防ぐ。
                        EmptyClipboard();
                        return false;
                    }
                    pending.Remove(format); // 所有権は Windows へ移った
                }
            }
            finally
            {
                if (changed)
                {
                    // 一部の形式を書けず空に戻した場合も、復元用に確定した番号を返す。
                    written = CloseAndGetWrittenSequence(owner, CloseClipboard, GetSequenceNumber, GetClipboardOwner);
                    if (written != 0) RecordSelfWriteSequence(written);
                }
                else CloseClipboard();
            }
            return written != 0;
        }
        finally
        {
            foreach (IntPtr handle in pending.Values) GlobalFree(handle);
        }
    }

    internal static uint CloseAndGetWrittenSequence(IntPtr owner, Func<bool> close,
        Func<uint> readSequence, Func<IntPtr> readOwner)
    {
        // Windows が CloseClipboard 時に互換形式を追加し、更新番号が進むことがある。
        if (!close()) return 0;
        uint sequence = readSequence();
        // ロック解除後に別のコピーが入った場合、その番号を復元や次の送出に使わない。
        return sequence != 0 && readOwner() == owner && readSequence() == sequence ? sequence : 0;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr handle);
}
