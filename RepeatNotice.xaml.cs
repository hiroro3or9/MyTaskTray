using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace MyTaskTray;

public partial class RepeatNotice : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(20) };

    internal RepeatNotice()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongW(hwnd, -20, GetWindowLongW(hwnd, -20) | 0x08000080);
        };
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = Math.Max(area.Left, area.Right - ActualWidth - 16);
            Top = Math.Max(area.Top, area.Bottom - ActualHeight - 16);
            _timer.Start();
        };
        _timer.Tick += (_, _) => Close();
        Closed += (_, _) => _timer.Stop();
    }

    private void Dismiss(object sender, RoutedEventArgs e) => Close();

    [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
}
