using System.ComponentModel;

namespace MyTaskTray.ViewModels
{
    /// <summary>
    /// アプリ設定の「ショートカットキー」1 行。値は <see cref="SettingsViewModel"/> の各プロパティが持ち、
    /// 誤りはほかの行との重複も含めて <see cref="SettingsViewModel"/> がまとめて判定する。
    /// </summary>
    public sealed class HotKeyRow : INotifyPropertyChanged
    {
        private readonly Func<string> _get;
        private readonly Action<string> _set;

        internal HotKeyRow(string label, string description, Func<string> get, Action<string> set)
        {
            Label = label;
            Description = description;
            _get = get;
            _set = set;
        }

        public string Label { get; }

        public string Description { get; }

        public string Value
        {
            get => _get();
            set => _set(value ?? string.Empty);
        }

        public bool HasValue => Value.Length > 0;

        /// <summary>欄の下に出す誤り。空なら誤りなし。</summary>
        public string Error { get; private set; } = string.Empty;

        public bool HasError => Error.Length > 0;

        internal void Refresh(string error)
        {
            Error = error;

            // 値と誤りは必ず一緒に変わりうるため、行全体を更新する
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
