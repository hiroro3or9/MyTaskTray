namespace MyTaskTray.Services;

// 書き込み前とキー送信前の両方で再照合する。失敗時の復元はセッション終了処理に任せる。
internal static class PaletteDelivery
{
    internal static async Task<bool> TryOutput(WorkflowClipboard clipboard, IntPtr owner,
        Dictionary<string, byte[]> payload, bool copy, bool restore, Func<bool> active,
        Func<Task<bool>> verify, Func<bool> sendPaste)
    {
        if (!active() || (!copy && !await verify()) || !active() || !clipboard.WriteFormats(payload, owner))
            return false;
        if (!copy && (!await verify() || !active() || !clipboard.Current || !sendPaste()))
            return false;
        if (copy || !restore) clipboard.KeepResult();
        return true;
    }
}
