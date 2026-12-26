using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace MyTaskTray;

/// <summary>
/// 画面の中に出す知らせの帯。自動では消えず、閉じるか、次の操作で置き換わるまで残る。
/// 見落とすと困る失敗と、その画面で読みながら進めてもらう案内に使う。
/// </summary>
public sealed class NoticeBar : Border
{
    private readonly TextBlock _mark = new() { FontWeight = FontWeights.Bold, FontSize = 11 };
    private readonly Border _badge = new() { Width = 16, Height = 16, CornerRadius = new CornerRadius(8) };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap };
    private IInputElement? _previousFocus;

    public NoticeBar()
    {
        Visibility = Visibility.Collapsed;
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(6);
        Padding = new Thickness(12, 7, 6, 7);
        SnapsToDevicePixels = true;
        SetResourceReference(BackgroundProperty, "Brush.Surface");

        _mark.HorizontalAlignment = HorizontalAlignment.Center;
        _mark.VerticalAlignment = VerticalAlignment.Center;
        _mark.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Surface");
        _badge.Child = _mark;
        _badge.VerticalAlignment = VerticalAlignment.Top;
        _badge.Margin = new Thickness(0, 5, 10, 0);

        _text.VerticalAlignment = VerticalAlignment.Center;
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Assertive);

        Button close = new() { Content = "✕", FontSize = 10, Width = 26, Height = 26, MinHeight = 0,
            Padding = new Thickness(0), Margin = new Thickness(8, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Top, ToolTip = "閉じる" };
        close.SetResourceReference(StyleProperty, "SubtleButton");
        AutomationProperties.SetName(close, "メッセージを閉じる");
        close.Click += (_, _) => Dismiss();

        DockPanel panel = new();
        DockPanel.SetDock(_badge, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        panel.Children.Add(_badge);
        panel.Children.Add(close);
        panel.Children.Add(_text);
        Child = panel;
    }

    internal string Message => _text.Text;

    /// <summary>できなかったことを知らせる。</summary>
    internal void ShowError(string message) => Show(message, "!", "Brush.Danger");

    /// <summary>失敗ではないが、進め方を知ってもらう必要があることを知らせる。</summary>
    internal void ShowInfo(string message) => Show(message, "i", "Brush.Accent");

    internal void Clear()
    {
        Visibility = Visibility.Collapsed;
        _text.Text = string.Empty;
    }

    private void Show(string message, string mark, string brush)
    {
        // 閉じるボタンを押すとフォーカスの行き先がなくなるため、作業していた場所を覚えておく
        _previousFocus = Keyboard.FocusedElement;
        _mark.Text = mark;
        _badge.SetResourceReference(BackgroundProperty, brush);
        SetResourceReference(BorderBrushProperty, brush);
        _text.Text = message;
        Visibility = Visibility.Visible;
        FieldError.Announce(_text);
        BringIntoView();
    }

    private void Dismiss()
    {
        Clear();
        _previousFocus?.Focus();
        _previousFocus = null;
    }
}
