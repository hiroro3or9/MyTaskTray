using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace MyTaskTray.Services;

// UI Automation の問い合わせはワーカースレッドで行う。本文の一致だけでは同じ箇所とみなさない。
internal sealed record SelectionTarget(TextExpansionTarget Target, int ProcessId, int[] RuntimeId,
    TextPatternRange Range, string Text)
{
    internal static SelectionTarget? Read(TextExpansionTarget target, bool allowCaret = false)
    {
        try
        {
            if (target == default || target != TextExpansionTarget.Capture()) return null;
            var element = AutomationElement.FocusedElement;
            if (element == null || element.Current.IsPassword || !element.Current.IsEnabled
                || !element.Current.HasKeyboardFocus || !element.TryGetCurrentPattern(TextPattern.Pattern, out var pattern))
                return null;
            int pid = element.Current.ProcessId;
            GetWindowThreadProcessId(target.Window, out uint owner);
            if (pid <= 0 || owner != pid || !SameElevation(pid)) return null;
            bool writable = false;
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
            {
                if (((ValuePattern)value).Current.IsReadOnly) return null;
                writable = true;
            }
            var ranges = ((TextPattern)pattern).GetSelection();
            if (ranges.Length != 1) return null;
            var range = ranges[0];
            var readOnly = range.GetAttributeValue(TextPattern.IsReadOnlyAttribute);
            if (readOnly is not false && !(writable && readOnly == AutomationElement.NotSupported)) return null;
            int order = range.CompareEndpoints(TextPatternRangeEndpoint.Start, range, TextPatternRangeEndpoint.End);
            if (order > 0 || (order == 0 && !allowCaret)) return null;
            string text = range.GetText(SelectionTransforms.Limit + 1);
            int[] id = element.GetRuntimeId();
            if (id.Length == 0 || (text.Length == 0) != (order == 0) || text.Length > SelectionTransforms.Limit || text.Contains('\0')
                || TextExpansionTarget.Capture() != target) return null;
            return new(target, pid, id, range.Clone(), text);
        }
        catch (Exception) { return null; }
    }

    internal bool StillSelected()
    {
        try
        {
            var current = Read(Target, allowCaret: Text.Length == 0);
            return current != null && current.ProcessId == ProcessId &&
                SameSelection(RuntimeId, current.RuntimeId, Text, current.Text, Range.Compare(current.Range));
        }
        catch (Exception) { return false; }
    }

    internal static bool SameSelection(int[] before, int[] after, string text, string current, bool sameRange)
        => sameRange && before.Length > 0 && before.SequenceEqual(after) && text == current;

    internal bool OwnsCopy(uint before, uint number)
    {
        GetWindowThreadProcessId(GetClipboardOwner(), out uint owner);
        if (owner != ProcessId || !WorkflowClipboard.Matches(number, ClipboardService.GetSequenceNumber())) return false;
        return ValidCopy(before, number, ProcessId, owner, Text,
            ClipboardService.TryReadForCapture(out string copy) == ClipboardReadResult.Text ? copy : null)
            && WorkflowClipboard.Matches(number, ClipboardService.GetSequenceNumber());
    }

    internal static bool ValidCopy(uint before, uint number, int process, uint owner, string text, string? copy)
        => before != 0 && number != 0 && number != before && process > 0 && owner == process
            && !string.IsNullOrEmpty(copy) && text.ReplaceLineEndings("\n") == copy.ReplaceLineEndings("\n");

    private static bool SameElevation(int pid)
    {
        static int? Elevated(int id)
        {
            using var process = OpenProcess(0x1000, false, id); // PROCESS_QUERY_LIMITED_INFORMATION
            if (process.IsInvalid || !OpenProcessToken(process, 8, out var token)) return null;
            using (token)
                return GetTokenInformation(token, 20, out int flag, sizeof(int), out _) ? flag : null;
        }
        return Elevated(pid) is int target && Elevated(Environment.ProcessId) == target;
    }

    [DllImport("kernel32.dll")] private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int id);
    [DllImport("advapi32.dll")] private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    [DllImport("advapi32.dll")] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int type, out int value, int length, out int size);
    [DllImport("user32.dll")] private static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
