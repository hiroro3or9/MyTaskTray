using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace MyTaskTray
{
    /// <summary>
    /// コピー完了などを画面右下に短時間だけ知らせる小さな通知。
    /// フォーカスを奪わないため <c>ShowActivated="False"</c> で表示し、押されても前面にならない。
    /// </summary>
    public partial class ToastWindow : Window
    {
        private static ToastWindow? _current;
        private static System.Drawing.Rectangle? _progressPanelBounds;

        /// <summary>進捗パネルと同じ画面の通知は、その上へ避ける（実ピクセル座標）。</summary>
        internal static System.Drawing.Rectangle? ProgressPanelBounds
        {
            get => _progressPanelBounds;
            set
            {
                _progressPanelBounds = value;
                _current?.Reposition();
            }
        }

        private static readonly TimeSpan ShortDuration = TimeSpan.FromMilliseconds(1800);

        /// <summary>読んでから「再試行」を押すまでの余裕。</summary>
        private static readonly TimeSpan FailureDuration = TimeSpan.FromSeconds(8);

        private readonly DispatcherTimer? _timer;
        private readonly Action? _retry;
        private bool _closing;

        /// <param name="duration">自動で消すまでの時間。null なら閉じるまで残す。</param>
        private ToastWindow(string title, string body, TimeSpan? duration, bool failure, Action? retry)
        {
            InitializeComponent();

            TitleText.Text = title;
            BodyText.Text = body;
            BodyText.Visibility = string.IsNullOrEmpty(body) ? Visibility.Collapsed : Visibility.Visible;
            _retry = retry;
            if (failure)
            {
                Mark.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Brush.Danger");

                // 何をすればよいかまで読めるよう、1 行に収めず最後まで出す
                BodyText.TextWrapping = TextWrapping.Wrap;
                Actions.Visibility = Visibility.Visible;
                RetryButton.Visibility = retry is null ? Visibility.Collapsed : Visibility.Visible;

                // 読んでいる途中や、ボタンを押そうとしたときに消えないようにする。
                // ふつうの通知では行わない。トレイのメニューを選んだ直後はマウスが通知の真下にあり、残り続けてしまう
                MouseEnter += (_, _) => _timer?.Stop();
                MouseLeave += (_, _) =>
                {
                    if (!_closing) _timer?.Start();
                };
            }

            AutomationProperties.SetLiveSetting(TitleText, AutomationLiveSetting.Polite);
            AutomationProperties.SetName(TitleText, string.IsNullOrEmpty(body) ? title : title + "　" + body);

            if (duration is { } time)
            {
                _timer = new DispatcherTimer { Interval = time };
                _timer.Tick += (_, _) => FadeOutAndClose();
            }

            SizeChanged += (_, _) => Reposition();
            SourceInitialized += (_, _) =>
            {
                IntPtr handle = new WindowInteropHelper(this).Handle;
                SetWindowLongW(handle, ExtendedStyle, GetWindowLongW(handle, ExtendedStyle) | NoActivate | ToolWindow);
            };
        }

        /// <summary>通知を表示する。連続して呼ばれた場合は前の通知を置き換える。</summary>
        public static void ShowToast(string title, string body)
        {
            if (Application.Current is not null) Open(Create(title, body));
        }

        /// <summary>
        /// 失敗を知らせる。<paramref name="retry"/> を渡すと「再試行」を付ける。
        /// </summary>
        /// <param name="stay">見落とすと困るものは true にし、閉じるまで残す。</param>
        internal static void ShowFailure(string title, string body, Action? retry = null, bool stay = false)
        {
            if (Application.Current is not null) Open(CreateFailure(title, body, retry, stay));
        }

        internal static ToastWindow Create(string title, string body, TimeSpan? duration = null)
            => new(title, body, duration ?? ShortDuration, failure: false, retry: null);

        internal static ToastWindow CreateFailure(string title, string body, Action? retry, bool stay)
            => new(title, body, stay ? null : FailureDuration, failure: true, retry);

        internal static void Open(ToastWindow toast)
        {
            _current?.CloseNow();
            _current = toast;
            toast.Show();
            toast.Reposition();
            toast.BeginAnimation(OpacityProperty, CreateFade(0, 1, 140));
            toast._timer?.Start();
            FieldError.Announce(toast.TitleText);
        }

        private void Reposition()
        {
            Rect area = GetWorkArea();
            Left = area.Right - ActualWidth;
            Top = area.Bottom - ActualHeight;
            if (_progressPanelBounds is { } bounds)
            {
                Matrix fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice
                    ?? Matrix.Identity;
                Rect panel = new(
                    fromDevice.Transform(new Point(bounds.Left, bounds.Top)),
                    fromDevice.Transform(new Point(bounds.Right, bounds.Bottom)));
                if (new Rect(Left, Top, ActualWidth, ActualHeight).IntersectsWith(panel))
                {
                    Top = Math.Max(area.Top, panel.Top - ActualHeight);
                }
            }
        }

        /// <summary>
        /// マウスカーソルがあるディスプレイの作業領域（タスクバーを除いた範囲）を
        /// WPF の座標（デバイス非依存単位）で返す。
        /// <see cref="SystemParameters.WorkArea"/> はプライマリディスプレイ固定のため、
        /// マルチディスプレイだと操作中の画面とは別の画面に通知が出てしまう。
        /// </summary>
        private Rect GetWorkArea()
        {
            try
            {
                System.Drawing.Rectangle work = System.Windows.Forms.Screen
                    .FromPoint(System.Windows.Forms.Cursor.Position)
                    .WorkingArea;

                // Screen の座標は実ピクセル。WPF の座標に変換する
                Matrix fromDevice = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice
                    ?? Matrix.Identity;

                return new Rect(
                    fromDevice.Transform(new Point(work.Left, work.Top)),
                    fromDevice.Transform(new Point(work.Right, work.Bottom)));
            }
            catch (Exception)
            {
                // 取得できない場合はプライマリディスプレイに出す
                return SystemParameters.WorkArea;
            }
        }

        private void OnClicked(object sender, MouseButtonEventArgs e) => FadeOutAndClose();

        private void OnDismiss(object sender, RoutedEventArgs e) => FadeOutAndClose();

        private void OnRetry(object sender, RoutedEventArgs e)
        {
            if (_closing)
            {
                return;
            }

            // やり直した結果を次の通知で伝えるため、先に閉じる
            _closing = true;
            CloseNow();
            _retry?.Invoke();
        }

        private void FadeOutAndClose()
        {
            if (_closing)
            {
                return;
            }

            _closing = true;
            _timer?.Stop();

            DoubleAnimation fade = CreateFade(Opacity, 0, 220);
            fade.Completed += (_, _) => CloseNow();
            BeginAnimation(OpacityProperty, fade);
        }

        private void CloseNow()
        {
            _closing = true;
            _timer?.Stop();

            if (ReferenceEquals(_current, this))
            {
                _current = null;
            }

            BeginAnimation(OpacityProperty, null);
            Close();
        }

        private static DoubleAnimation CreateFade(double from, double to, int milliseconds) => new(from, to,
            new Duration(TimeSpan.FromMilliseconds(milliseconds)))
        {
            FillBehavior = FillBehavior.HoldEnd,
        };

        private const int ExtendedStyle = -20;
        private const int NoActivate = 0x08000000;
        private const int ToolWindow = 0x80;

        [DllImport("user32.dll")] private static extern int GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll")] private static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
    }
}
