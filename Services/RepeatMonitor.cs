using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Threading;
using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed class RepeatMonitor : IDisposable
{
    private readonly SequentialCopyPasteSession _observer;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly RepeatCounter _counter = new();
    private readonly string _excluded;
    private readonly Func<bool> _available;
    private readonly Action<string> _notify;
    private bool _disposed;
    private uint _latest;

    public RepeatMonitor(string excluded, bool keysOnly, Func<bool> available, Action<string> notify)
    {
        _excluded = excluded;
        _available = available;
        _notify = notify;
        _observer = SequentialCopyPasteSession.Observe(
            keysOnly ? SequentialCaptureTrigger.CopyKey : SequentialCaptureTrigger.UserInput, available, Observe);
        _timer.Tick += (_, _) => _counter.Expire(DateTimeOffset.Now);
    }

    public bool Start()
    {
        if (!_observer.Start()) return false;
        _timer.Start();
        return true;
    }

    internal static bool Allowed(string process, string excluded) =>
        !string.IsNullOrWhiteSpace(process) && (AppContextMatcher.SplitProcessNames(excluded).Count == 0 ||
            !AppContextMatcher.MatchesProcess(excluded, process));

    private bool Current(uint sequence) => !_disposed && _available() &&
        WorkflowClipboard.Matches(sequence, ClipboardService.GetSequenceNumber()) && !ClipboardService.IsSelfWrite(sequence);

    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    private static bool Unprotected(TextExpansionTarget target)
    {
        try
        {
            var focus = AutomationElement.FocusedElement;
            GetWindowThreadProcessId(target.Window, out uint pid);
            GetWindowThreadProcessId(GetClipboardOwner(), out uint owner);
            return pid != 0 && pid == owner && focus != null && focus.Current.ProcessId == pid &&
                focus.Current.HasKeyboardFocus && focus.GetCurrentPropertyValue(AutomationElement.IsPasswordProperty, true) is false;
        }
        catch (Exception) { return false; }
    }

    private async Task<string?> Read(uint sequence)
    {
        if (!Current(sequence)) return null;
        var target = TextExpansionTarget.Capture();
        if (target == default || !Allowed(ForegroundWindowInfo.Capture(target.Window).ProcessName, _excluded)) return null;
        if (!await Task.Run(() => Unprotected(target)).WaitAsync(TimeSpan.FromSeconds(1))
            || !Current(sequence) || target != TextExpansionTarget.Capture()) return null;
        return ClipboardService.TryReadForCapture(out var text) == ClipboardReadResult.Text &&
            Current(sequence) && text.Length <= WorkflowList.MaxLength ? text : null;
    }

    private async void Observe(uint sequence)
    {
        try
        {
            if (sequence == _latest || !Current(sequence)) return;
            _latest = sequence;
            var text = await Read(sequence);
            if (text != null && Current(sequence) && _counter.Observe(sequence, text, DateTimeOffset.Now) is { } hash)
                _notify(hash);
        }
        catch (Exception) { /* 対象を確認できない更新は集計しない。 */ }
    }

    public async Task<string?> Verify(string hash)
    {
        try
        {
            var text = await Read(ClipboardService.GetSequenceNumber());
            _counter.Expire(DateTimeOffset.Now);
            return text != null && _counter.Matches(hash, text) ? text : null;
        }
        catch (Exception) { return null; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _observer.Dispose();
        _counter.Dispose();
    }
}
