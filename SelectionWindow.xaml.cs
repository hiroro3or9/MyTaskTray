using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class SelectionWindow : Window
{
    internal string Result { get; private set; } = "";
    internal bool CopyOnly { get; private set; }

    internal SelectionWindow(List<SelectionCandidate> items)
    {
        InitializeComponent();
        Options.ItemsSource = items;
        Options.SelectedIndex = items.Count > 0 ? 0 : -1;
        Refresh();
        Loaded += (_, _) => Options.Focus();
    }

    private void Refresh()
    {
        var item = Options.SelectedItem as SelectionCandidate;
        Copy.IsEnabled = Replace.IsEnabled = item?.Available == true;
        Heading.Text = item?.Available == true ? $"変換結果　{item.Text.Length:N0} 文字" : "変換できません";
        Preview.Text = item?.Available == true ? item.Text : item?.Error ?? "設定で変換候補を有効にしてください。";
    }

    private void UpdatePreview(object sender, SelectionChangedEventArgs e) => Refresh();

    private void Choose(object sender, RoutedEventArgs e)
    {
        if (Options.SelectedItem is not SelectionCandidate { Available: true } item) return;
        Result = item.Text;
        CopyOnly = sender == Copy;
        DialogResult = true;
    }

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.IsRepeat || Keyboard.Modifiers is not (ModifierKeys.None or ModifierKeys.Control)) return;
        if (Keyboard.FocusedElement is Button && Keyboard.Modifiers == ModifierKeys.None) return;
        e.Handled = true;
        Choose(Keyboard.Modifiers == ModifierKeys.Control ? Copy : Replace, e);
    }
}
