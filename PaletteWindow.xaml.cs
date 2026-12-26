using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

public partial class PaletteWindow : Window
{
    private readonly PaletteSearch _search;
    private readonly AppSettings _settings;
    private readonly IReadOnlyDictionary<string, PaletteUsage> _history;
    private readonly Func<PaletteEntry, PaletteOutput> _preview;
    private readonly Func<string, bool> _toggleFavorite;
    private bool _composing;
    private PaletteHit? Hit => Options.SelectedItem as PaletteHit;
    internal PaletteEntry? Selected => Hit?.Entry;
    internal PaletteOutput Result { get; private set; } = PaletteOutput.Invalid("");
    internal bool CopyOnly { get; private set; }
    internal Func<Window, PaletteEntry, PaletteOutput?>? Ask { get; init; }
    internal bool Editing { get; private set; }

    internal PaletteWindow(PaletteSearch search, AppSettings settings, IReadOnlyDictionary<string, PaletteUsage> history,
        Func<PaletteEntry, PaletteOutput> preview, Func<string, bool> toggleFavorite)
    {
        _search = search;
        _settings = settings;
        _history = history;
        _preview = preview;
        _toggleFavorite = toggleFavorite;
        InitializeComponent();
        Toggle.Content = "プレビューを隠す  Tab";
        Refresh();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(WatchIme);
            var point = System.Windows.Forms.Cursor.Position;
            var area = System.Windows.Forms.Screen.FromPoint(point).WorkingArea;
            // 画面座標とウィンドウ枠を同じ物理ピクセル単位で扱う。
            SetWindowPos(handle, 0, area.Left, area.Top, 0, 0, 0x15);
            if (!GetWindowRect(handle, out var rect)) return;
            int w = Math.Min(area.Width, rect.Right - rect.Left);
            int h = Math.Min(area.Height, rect.Bottom - rect.Top);
            int x = settings.PaletteCenter ? area.Left + (area.Width - w) / 2 : point.X;
            int y = settings.PaletteCenter ? area.Top + (area.Height - h) / 2 : point.Y;
            SetWindowPos(handle, 0, Math.Clamp(x, area.Left, area.Right - w),
                Math.Clamp(y, area.Top, area.Bottom - h), w, h, 0x14);
        };
        TextCompositionManager.AddPreviewTextInputStartHandler(Query, (_, _) => _composing = true);
        TextCompositionManager.AddPreviewTextInputHandler(Query, (_, _) => _composing = false);
        Query.LostKeyboardFocus += (_, _) => _composing = false;
        Loaded += (_, _) => Query.Focus();
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, int flags);

    private IntPtr WatchIme(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x10D) _composing = true;
        if (msg is 0x10E or 8) _composing = false;
        return 0;
    }

    private void Filter(object sender, TextChangedEventArgs e) => Refresh();

    private void Refresh(string? keep = null)
    {
        var hits = _search.Find(Query.Text, _settings.PaletteFavorites, _history);
        Options.ItemsSource = hits;
        Count.Text = $"{hits.Count} 件";
        if (hits.Count == 0) { UpdatePreview(); return; }
        Options.SelectedIndex = keep == null ? 0 : Math.Max(0, hits.FindIndex(h => h.Entry.Id == keep));
        Options.ScrollIntoView(Options.SelectedItem);
    }

    private void ShowPreview(object sender, SelectionChangedEventArgs e) => UpdatePreview();

    private void UpdatePreview()
    {
        var entry = Selected;
        Notice.Clear();
        Result = entry == null ? PaletteOutput.Invalid("一致する項目がありません。") : _preview(entry);
        Heading.Text = Result.NeedsInput ? "確定後に入力・選択" : entry?.Launch == true ? "操作内容" : "プレビュー";
        Preview.Text = Result.CanExecute ? Result.Text : Result.Error;
        Preview.ScrollToHome();
        Star.IsEnabled = entry != null && !_settings.IsFallback;
        Star.Content = Hit?.Favorite == true ? "★ 解除  Ctrl+D" : "☆ 登録  Ctrl+D";
        Edit.IsEnabled = entry?.Item != null || entry?.Rule != null || entry?.Set != null;
        Run.IsEnabled = Result.CanExecute;
        Copy.IsEnabled = Run.IsEnabled && entry?.Launch != true;
        Run.Content = entry?.Launch == true ? "起動  Enter" : _settings.PaletteCopyOnEnter
            ? "貼り付け  Ctrl+Enter" : "貼り付け  Enter";
        Copy.Content = entry?.Launch != true && _settings.PaletteCopyOnEnter ? "コピー  Enter" : "コピー  Ctrl+Enter";
    }

    private void Favorite(object sender, RoutedEventArgs e)
    {
        if (Star.IsEnabled && Selected is { } entry && _toggleFavorite(entry.Id))
        {
            var result = Result;
            var heading = Heading.Text;
            Refresh(entry.Id);
            Result = result;
            Heading.Text = heading;
            Preview.Text = result.CanExecute ? result.Text : result.Error;
        }
        Query.Focus();
    }

    private void TogglePreview(object sender, RoutedEventArgs e)
    {
        bool hide = Pane.Visibility == Visibility.Visible;
        Pane.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
        PreviewColumn.Width = hide ? new GridLength(0) : new GridLength(1.2, GridUnitType.Star);
        Toggle.Content = hide ? "プレビューを表示  Tab" : "プレビューを隠す  Tab";
        Query.Focus();
    }

    private void EditEntry(object sender, RoutedEventArgs e)
    {
        if (!Edit.IsEnabled) return;
        Editing = true;
        DialogResult = true;
    }

    internal void PrepareForm()
    {
        Title = Selected?.Name ?? "穴埋め式テンプレート";
        Query.IsReadOnly = true;
        if (Result.NeedsInput) ContentRendered += AskOnce;
        void AskOnce(object? sender, EventArgs e)
        {
            ContentRendered -= AskOnce;
            Accept(Run, new RoutedEventArgs());
            if (Result.NeedsInput) Close();
        }
    }

    private void Cancel(object sender, RoutedEventArgs e) => Close();
    private void Accept(object sender, RoutedEventArgs e)
    {
        if (Selected == null || sender is not Button { IsEnabled: true }) return;
        if (Result.Expired)
        {
            UpdatePreview();
            Notice.ShowError("一時メモリの期限が切れました。再入力してください。");
            return;
        }
        if (Result.NeedsInput)
        {
            Notice.Clear();
            PaletteOutput? completed;
            try { completed = Ask?.Invoke(this, Selected); }
            catch (Exception)
            {
                Notice.ShowError("入力画面を開けません。テンプレートの定義を確認してください。");
                return;
            }
            if (completed != null)
            {
                Result = completed;
                Preview.Text = completed.Text;
                Heading.Text = "入力済み・もう一度確定してください";
                Pane.Visibility = Visibility.Visible;
                PreviewColumn.Width = new GridLength(1.2, GridUnitType.Star);
                Toggle.Content = "プレビューを隠す  Tab";
                Query.Focus();
            }
            return;
        }
        CopyOnly = sender == Copy;
        DialogResult = true;
    }

    private void DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && ItemsControl.ContainerFromElement(Options, source) is ListBoxItem)
            Accept(Selected?.Launch != true && _settings.PaletteCopyOnEnter ? Copy : Run, e);
    }

    internal static bool IgnoreKey(Key key, bool composing, bool repeat)
        => composing || key is Key.ImeProcessed or Key.DeadCharProcessed || (repeat && key is not (Key.Up or Key.Down));

    private void HandleKey(object sender, KeyEventArgs e)
    {
        if (IgnoreKey(e.Key, _composing, e.IsRepeat))
        {
            if (!_composing && e.IsRepeat && e.Key == Key.Enter) e.Handled = true;
            return;
        }
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (!ctrl && Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        switch (e.Key)
        {
            case Key.Escape when !ctrl: Close(); break;
            case Key.Tab when !ctrl: TogglePreview(this, e); break;
            case Key.D when ctrl: Favorite(this, e); break;
            case Key.E when ctrl: EditEntry(this, e); break;
            case Key.Up or Key.Down when !ctrl:
                if (Options.Items.Count == 0) break;
                Options.SelectedIndex = Math.Clamp(Options.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Options.Items.Count - 1);
                Options.ScrollIntoView(Options.SelectedItem);
                Query.Focus();
                break;
            case Key.Enter:
                Accept(Selected?.Launch == true ? (ctrl ? Copy : Run) : ctrl != _settings.PaletteCopyOnEnter ? Copy : Run, e);
                break;
            default: e.Handled = false; break;
        }
    }
}
