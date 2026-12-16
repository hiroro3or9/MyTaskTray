namespace MyTaskTray.Services;

// アプリ終了時もメニュー用 HWND が破棄される前に退避内容を戻す。
internal sealed class SelectionSession(IntPtr owner) : IDisposable
{
    private readonly CancellationTokenSource _cancel = new();
    private bool _disposed;
    public CancellationToken Token => _cancel.Token;
    public WorkflowClipboard? Clipboard { get; set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cancel.Cancel();
        _cancel.Dispose();
        Clipboard?.Restore(owner);
        Clipboard = null;
    }
}
