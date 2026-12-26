using System.Windows.Controls;
using MyTaskTray.Services;

namespace MyTaskTray;

// フォーム内で明示的に開始した間だけ収集する。終了前に他アプリから届いた更新は採用しない。
internal sealed class FormCapture : IDisposable
{
    private readonly Action<uint>? _accepted;
    private readonly NoticeBar _notice;
    private readonly Dictionary<InputCaptureDefinition, TextBox> _inputs;
    private readonly Button _confirm;
    private readonly Button _start = new() { Content = "コピーで収集" };
    private ClipboardCaptureSession? _session;
    public uint? Sequence { get; private set; }

    public FormCapture(NoticeBar notice, Panel buttons, Dictionary<InputCaptureDefinition,TextBox> inputs, Button confirm, Action<uint>? accepted = null)
    {
        _accepted = accepted;
        _notice = notice;
        _inputs = inputs;
        _confirm = confirm;
        buttons.Children.Insert(0, _start);
        _start.Click += (_, _) => Start();
    }

    private static void Prompt(ClipboardCaptureProgress progress) =>
        ToastWindow.ShowToast("フォームのコピー収集", $"「{progress.CurrentName}」に入れる文字列をコピーしてください。");

    private void Start()
    {
        if (_session != null) return;
        _notice.Clear();
        try
        {
            _session = new ClipboardCaptureSession([.. _inputs.Keys], Prompt, Complete,
                () => { Dispose(); ToastWindow.ShowToast("収集を中止しました", "2 分間コピーがありませんでした。"); },
                rejection => ToastWindow.ShowToast("入力を確認してください",
                    $"「{rejection.Progress.CurrentName}」に使える文字列をコピーしてください。"))
                { ProtectSource = true };
            if (!_session.Start()) throw new InvalidOperationException();
            _start.IsEnabled = _confirm.IsEnabled = false;
            Prompt(_session.Progress);
        }
        catch (Exception)
        {
            Dispose();
            _notice.ShowError("コピー収集を開始できませんでした。");
        }
    }

    private void Complete(IReadOnlyDictionary<string,string> inputs)
    {
        if (_session == null) return;
        Sequence = _session.LastAcceptedSequence;
        _accepted?.Invoke(Sequence.Value);
        Dispose();
        foreach (var (input, box) in _inputs) box.Text = inputs[input.Name];
        ToastWindow.ShowToast("収集が終わりました", "フォームに戻って入力内容を確認してください。");
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
        _start.IsEnabled = _confirm.IsEnabled = true;
    }
}
