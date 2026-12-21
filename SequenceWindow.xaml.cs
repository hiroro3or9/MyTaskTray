using System.Windows;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

internal partial class SequenceWindow : Window, IDisposable
{
    private readonly int _start;
    private readonly int _step;
    internal SequenceRange Range { get; private set; }
    internal bool Sequential { get; private set; }

    internal SequenceWindow(ClipItem item)
    {
        _start = item.SequenceValue;
        _step = item.SequenceStep == 0 ? 1 : item.SequenceStep;
        InitializeComponent();
        Heading.Text = item.DisplayLabel;
        StartInfo.Text = $"開始番号　{_start}　　 増分　{_step:+0;-0;0}";
        EndNumber.Text = _start.ToString();
        Loaded += (_, _) => { EndNumber.Focus(); EndNumber.SelectAll(); };
    }

    private void UpdateRange(object sender, RoutedEventArgs e)
    {
        Copy.IsEnabled = Paste.IsEnabled = false;
        if (!int.TryParse(EndNumber.Text, out int end))
        {
            Summary.Text = "終了番号を整数で入力してください。";
            return;
        }
        try
        {
            Range = SequenceRange.Create(_start, _step, end);
            Summary.Text = $"{Range.Count} 件　（最後の番号　{Range.Last}）";
            Copy.IsEnabled = Paste.IsEnabled = true;
        }
        catch (FormatException ex) { Summary.Text = ex.Message; }
    }

    private void Accept(object sender, RoutedEventArgs e)
    {
        Sequential = sender == Paste;
        DialogResult = true;
    }

    public void Dispose() { if (IsVisible) Close(); }
}
