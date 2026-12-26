using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace MyTaskTray;

/// <summary>
/// 欄のすぐ下に出す入力の誤り。出しているあいだは <see cref="Target"/> の枠も赤くし、
/// 欄を直し始めたら両方とも消す。止めて OK を押させる代わりに、直す場所と理由を並べて見せる。
///
/// <para>
/// 理由を別の文で出している欄（スプリント、表示する条件）では、この要素を置かずに
/// <see cref="Mark"/> だけを使う。
/// </para>
/// </summary>
public sealed class FieldError : TextBlock
{
    /// <summary>誤りのある欄。枠の色はコントロールのテンプレート（Themes/Controls.xaml）が変える。</summary>
    public static readonly DependencyProperty IsInvalidProperty = DependencyProperty.RegisterAttached(
        "IsInvalid", typeof(bool), typeof(FieldError), new PropertyMetadata(false, OnIsInvalidChanged));

    // 欄から、その下に出している誤りをたどるための参照
    private static readonly DependencyProperty MessageProperty = DependencyProperty.RegisterAttached(
        "Message", typeof(FieldError), typeof(FieldError));

    private static readonly TextChangedEventHandler TextEdited = (sender, _) => Unmark((Control)sender);
    private static readonly SelectionChangedEventHandler SelectionEdited = (sender, _) => Unmark((Control)sender);

    public FieldError()
    {
        Visibility = Visibility.Collapsed;
        Margin = new Thickness(0, 4, 0, 0);
        SetResourceReference(StyleProperty, "Hint");
        SetResourceReference(ForegroundProperty, "Brush.Danger");
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Assertive);
    }

    /// <summary>誤りのある欄。ボタンの結果など、直す欄がないときは空のままにする。</summary>
    public Control? Target { get; set; }

    public static bool GetIsInvalid(DependencyObject element) => (bool)element.GetValue(IsInvalidProperty);

    public static void SetIsInvalid(DependencyObject element, bool value) => element.SetValue(IsInvalidProperty, value);

    /// <summary>欄を赤くする。理由は、欄に移ったときに読み上げられるよう添えておく。</summary>
    internal static void Mark(Control field, string message)
    {
        AutomationProperties.SetHelpText(field, message);
        SetIsInvalid(field, true);
    }

    internal static void Unmark(Control field) => SetIsInvalid(field, false);

    internal void Show(string message)
    {
        Text = message;
        Visibility = Visibility.Visible;
        if (Target is { } target)
        {
            target.SetValue(MessageProperty, this);
            Mark(target, message);
        }

        Announce(this);
    }

    /// <summary>理由を出し、直す欄へ移る。</summary>
    internal void ShowAndFocus(string message)
    {
        Show(message);
        Target?.Focus();
        Target?.BringIntoView();

        // 欄だけでなく、その下の理由まで見える位置にする
        BringIntoView();
    }

    internal void Clear()
    {
        if (Target is { } target)
        {
            Unmark(target);
        }

        Hide();
    }

    /// <summary>画面に現れた文を読み上げさせる。LiveSetting を付けただけでは通知されない。</summary>
    internal static void Announce(UIElement element)
    {
        if (AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
        {
            UIElementAutomationPeer.CreatePeerForElement(element)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
    }

    private void Hide()
    {
        Visibility = Visibility.Collapsed;
        Text = string.Empty;
    }

    private static void OnIsInvalidChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not Control field)
        {
            return;
        }

        if ((bool)e.NewValue)
        {
            // 日付欄のように中へ入力欄を持つものも、文字の変更はここまで上がってくる
            field.AddHandler(TextBoxBase.TextChangedEvent, TextEdited);
            field.AddHandler(Selector.SelectionChangedEvent, SelectionEdited);
            return;
        }

        field.RemoveHandler(TextBoxBase.TextChangedEvent, TextEdited);
        field.RemoveHandler(Selector.SelectionChangedEvent, SelectionEdited);
        field.ClearValue(AutomationProperties.HelpTextProperty);
        (field.GetValue(MessageProperty) as FieldError)?.Hide();
        field.ClearValue(MessageProperty);
    }
}
