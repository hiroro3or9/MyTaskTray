using System.Windows;
using System.Windows.Controls;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class SelectionRulesWindow : Window
{
    internal List<SelectionRule> Rules { get; }
    private bool _loading;

    internal SelectionRulesWindow(List<SelectionRule> source)
    {
        InitializeComponent();
        Rules = [.. source];
        Reload(0);
    }

    private static string Label(SelectionRule rule) => (rule.Visible ? "✓　" : "　　") + rule.Name;
    private void Reload(int index)
    {
        Rows.Items.Clear();
        foreach (var rule in Rules) Rows.Items.Add(new ListBoxItem { Content = Label(rule) });
        Rows.SelectedIndex = Math.Min(index, Rules.Count - 1);
        if (Rows.SelectedItem != null) Rows.ScrollIntoView(Rows.SelectedItem);
    }

    private void Select(object sender, SelectionChangedEventArgs e)
    {
        foreach (var message in new[] { NameError, SearchError, ReplacementError }) message.Clear();
        if (Rows.SelectedIndex < 0) return;
        var rule = Rules[Rows.SelectedIndex];
        _loading = true;
        EnabledRule.IsChecked = rule.Visible;
        Fields.IsEnabled = Remove.IsEnabled = rule.Custom;
        RuleName.Text = rule.Name;
        Search.Text = rule.Search;
        Replacement.Text = rule.Replacement;
        UseRegex.IsChecked = rule.Regex;
        _loading = false;
    }

    private void Change(object sender, RoutedEventArgs e)
    {
        int i = Rows.SelectedIndex;
        if (_loading || i < 0) return;
        // 検索語が正しいかどうかは、正規表現として読むかどうかでも変わる
        if (sender == UseRegex) SearchError.Clear();
        Rules[i] = new(Rules[i].Id, RuleName.Text, EnabledRule.IsChecked == true,
            Search.Text, Replacement.Text, UseRegex.IsChecked == true);
        ((ListBoxItem)Rows.Items[i]).Content = Label(Rules[i]);
    }

    private void Up(object sender, RoutedEventArgs e) => Move(-1);
    private void Down(object sender, RoutedEventArgs e) => Move(1);
    private void Move(int offset)
    {
        int i = Rows.SelectedIndex, j = i + offset;
        if (i < 0 || j < 0 || j >= Rules.Count) return;
        (Rules[i], Rules[j]) = (Rules[j], Rules[i]);
        Reload(j);
    }

    private void Add(object sender, RoutedEventArgs e)
    {
        Rules.Add(new("user-" + Guid.NewGuid().ToString("N"), "新しい置換"));
        Reload(Rules.Count - 1);
        RuleName.Focus();
        RuleName.SelectAll();
    }

    private void Delete(object sender, RoutedEventArgs e)
    {
        int i = Rows.SelectedIndex;
        if (i < 0 || !Rules[i].Custom) return;
        Rules.RemoveAt(i);
        Reload(i);
    }

    private void Apply(object sender, RoutedEventArgs e)
    {
        foreach (var rule in Rules)
        {
            if (SelectionTransforms.Validate(rule) is not string error) continue;
            Rows.SelectedIndex = Rules.IndexOf(rule);
            Rows.ScrollIntoView(Rows.SelectedItem);
            var message = string.IsNullOrWhiteSpace(rule.Name) ? NameError
                : rule.Search.Length <= 1024 && rule.Replacement.Length > 1024 ? ReplacementError : SearchError;
            message.ShowAndFocus(error);
            return;
        }
        DialogResult = true;
    }
}
