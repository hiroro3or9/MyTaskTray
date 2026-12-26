using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using MyTaskTray.Services;

namespace MyTaskTray;

/// <summary>
/// 答えてもらわないと進めない確認。<see cref="MessageBox"/> と同じ答え方のまま、
/// 見た目をアプリのテーマに合わせる。知らせるだけの内容には使わない（通知か画面内の表示にする）。
/// </summary>
public partial class ConfirmWindow : Window
{
    private readonly MessageBoxButton _buttons;

    internal ConfirmWindow(string message, string title, MessageBoxButton buttons, MessageBoxResult initial)
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        Title = title;
        Message.Text = message;
        _buttons = buttons;

        // 閉じるボタンや Esc は、何もしない側の答えにする
        Answer = buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : MessageBoxResult.Cancel;
        MessageBoxResult dismissed = Answer;

        (MessageBoxResult Result, string Label)[] choices = buttons switch
        {
            MessageBoxButton.YesNo => [(MessageBoxResult.Yes, "はい(Y)"), (MessageBoxResult.No, "いいえ(N)")],
            MessageBoxButton.YesNoCancel => [(MessageBoxResult.Yes, "はい(Y)"), (MessageBoxResult.No, "いいえ(N)"),
                (MessageBoxResult.Cancel, "キャンセル")],
            _ => [(MessageBoxResult.OK, "OK"), (MessageBoxResult.Cancel, "キャンセル")],
        };
        foreach (var (result, label) in choices)
        {
            Button button = new() { Content = label, MinWidth = 92, Margin = new Thickness(8, 0, 0, 0),
                IsDefault = result == initial, IsCancel = result == dismissed };
            if (result == initial) button.SetResourceReference(StyleProperty, "AccentButton");
            button.Click += (_, _) => Choose(result);
            Actions.Children.Add(button);
            if (result == initial) FocusManager.SetFocusedElement(this, button);
        }
    }

    internal MessageBoxResult Answer { get; private set; }

    /// <summary>
    /// 確認を出して答えを待つ。
    /// トレイやホットキーから始まった操作には親になる画面がないため、<paramref name="owner"/> は省ける。
    /// </summary>
    /// <param name="initial">Enter で選ばれる答え。</param>
    internal static MessageBoxResult Ask(Window? owner, string message, string title,
        MessageBoxButton buttons, MessageBoxResult initial)
    {
        ConfirmWindow window = new(message, title, buttons, initial);
        if (owner is { IsVisible: true, WindowState: not WindowState.Minimized })
        {
            window.Owner = owner;
        }
        else
        {
            // 使っていたアプリの裏に隠れると気付けない。答えたあとは、そのアプリに戻す
            IntPtr previous = GetForegroundWindow();
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ShowInTaskbar = window.Topmost = true;
            window.Loaded += (_, _) =>
            {
                window.Activate();
                SetForegroundWindow(new WindowInteropHelper(window).Handle);
            };
            window.Closing += (_, _) =>
            {
                if (window.IsActive && previous != IntPtr.Zero) SetForegroundWindow(previous);
            };
        }

        window.ShowDialog();
        return window.Answer;
    }

    private void Choose(MessageBoxResult result)
    {
        Answer = result;
        Close();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_buttons == MessageBoxButton.OKCancel || Keyboard.Modifiers != ModifierKeys.None) return;
        if (e.Key is not (Key.Y or Key.N)) return;
        e.Handled = true;
        Choose(e.Key == Key.Y ? MessageBoxResult.Yes : MessageBoxResult.No);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
}
