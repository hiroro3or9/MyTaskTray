using System.ComponentModel;
using System.Text.Json.Serialization;
using MyTaskTray.Services;

namespace MyTaskTray.Models
{
    /// <summary>
    /// メニューに表示する 1 項目。区切り線もこのクラスで表現する。
    /// </summary>
    public class ClipItem : INotifyPropertyChanged
    {
        /// <summary>連番を新規作成またはリセットしたときの値。</summary>
        public const int InitialSequenceValue = 1;

        private string _name = string.Empty;
        private bool _useForms;
        public bool UseForms
        {
            get => _useForms;
            set => Set(ref _useForms, value, nameof(UseForms));
        }
        public HashSet<string> OptionalFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> RememberFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        private bool _useVariables;
        public bool UseVariables
        {
            get => _useVariables;
            set => Set(ref _useVariables, value, nameof(UseVariables));
        }
        private string _expansionTrigger = string.Empty;
        private string _text = string.Empty;
        private string _category = string.Empty;
        private string _categoryId = string.Empty;
        private bool _isSeparator;
        private int _sequenceValue = InitialSequenceValue;
        private int _sequenceStep = 1;
        private bool _askSequenceRange;
        private ClipboardMatchKind _clipboardCondition;
        private string _clipboardPattern = string.Empty;
        private string _appProcess = string.Empty;
        private string _appTitlePattern = string.Empty;
        private ClipFormat _format;
        private bool _applyToEachLine;

        /// <summary>
        /// 項目を識別する ID。連番カウンターの引き継ぎに使う。
        /// 既定値を空にしているのは「設定ファイルに書かれていなかった」ことを見分けるため。
        /// ここで <c>Guid.NewGuid()</c> を初期値にすると、手で書いた ID なしの項目が
        /// 読み込むたびに別の ID になり、引き継ぎの突き合わせが必ず失敗する。
        /// 空の場合は <see cref="Services.SettingsStore.Load"/> と設定画面の保存時に採番する。
        /// </summary>
        public string Id { get; set; } = string.Empty;

        /// <summary>新しい項目の ID を作る。</summary>
        public static string NewId() => Guid.NewGuid().ToString("N");

        /// <summary>メニューに表示する名前。</summary>
        public string Name
        {
            get => _name;
            set => Set(ref _name, value ?? string.Empty, nameof(Name), nameof(DisplayName), nameof(DisplayLabel));
        }

        /// <summary>自動展開の合図。空欄は無効。IME オフで入力する半角文字列。</summary>
        public string ExpansionTrigger
        {
            get => _expansionTrigger;
            set => Set(
                ref _expansionTrigger,
                value ?? string.Empty,
                nameof(ExpansionTrigger),
                nameof(HasExpansionTrigger));
        }

        /// <summary>自動展開の合図が設定されているかどうか（バッジの表示に使う）。</summary>
        [JsonIgnore]
        public bool HasExpansionTrigger => IsTemplate && !string.IsNullOrWhiteSpace(ExpansionTrigger);

        /// <summary>
        /// クリップボードにコピーする文字列。
        /// <c>{date}</c> などの差し込みを含められる（<see cref="TemplateEngine"/> で展開）。
        /// </summary>
        public string Text
        {
            get => _text;
            set => Set(
                ref _text,
                value ?? string.Empty,
                nameof(Text),
                nameof(EditorText),
                nameof(DisplayName),
                nameof(DisplayLabel),
                nameof(TextPreview),
                nameof(UsesSequence),
                nameof(UsesInputs));
        }

        /// <summary>
        /// クリップボードへ載せるときの形式。
        /// 既定の <see cref="ClipFormat.Plain"/> は従来どおりプレーンテキストだけを載せる。
        /// 設定ファイルに書かれていなければこの値になるので、古い設定の挙動は変わらない。
        /// </summary>
        public ClipFormat Format
        {
            get => _format;
            set => Set(ref _format, value, nameof(Format), nameof(HasFormat), nameof(FormatLabel));
        }

        /// <summary>プレーンテキスト以外の形式が指定されているかどうか（バッジの表示に使う）。</summary>
        [JsonIgnore]
        public bool HasFormat => Format != ClipFormat.Plain;

        /// <summary>形式を画面や通知に出すときの短い名前。</summary>
        [JsonIgnore]
        public string FormatLabel => Format switch
        {
            ClipFormat.Html => "HTML",
            ClipFormat.Markdown => "Markdown",
            _ => string.Empty,
        };

        /// <summary>
        /// クリップボードの内容に応じて項目を表示する条件。
        /// <see cref="ClipboardMatchKind.Always"/> なら従来どおり常に表示する。
        /// </summary>
        public ClipboardMatchKind ClipboardCondition
        {
            get => _clipboardCondition;
            set => Set(
                ref _clipboardCondition,
                value,
                nameof(ClipboardCondition),
                nameof(HasSmartCondition),
                nameof(IsRegexCondition),
                nameof(CanApplyToEachLine),
                nameof(UsesEachLine));
        }

        /// <summary>
        /// <see cref="ClipboardCondition"/> が <see cref="ClipboardMatchKind.Regex"/> のときに使う正規表現。
        /// 名前付きまたは番号付きキャプチャは <c>{match:名前}</c> で出力に差し込める。
        /// </summary>
        public string ClipboardPattern
        {
            get => _clipboardPattern;
            set => Set(ref _clipboardPattern, value ?? string.Empty, nameof(ClipboardPattern));
        }

        /// <summary>
        /// クリップボードの各行を 1 件として扱い、行の数だけコピー文字列を作るかどうか。
        ///
        /// <para>
        /// 既定は false で、従来どおりクリップボード全体を 1 件として照合する。
        /// 設定ファイルに書かれていなければこの値になるので、古い設定の挙動は変わらない。
        /// </para>
        /// <para>
        /// <see cref="ClipboardMatchKind.Always"/>（常に表示）では意味を持たない。
        /// 条件が無いので行に切る根拠が無く、そもそもメニューの組み立てで
        /// クリップボードを読んでいないため、有効にすると 0 件になって黙って何も起きなくなる。
        /// 判定には必ず <see cref="UsesEachLine"/> を使うこと。
        /// 詳細は DESIGN_BULK_APPLY.md §2。
        /// </para>
        /// </summary>
        public bool ApplyToEachLine
        {
            get => _applyToEachLine;
            set => Set(ref _applyToEachLine, value, nameof(ApplyToEachLine), nameof(UsesEachLine));
        }

        /// <summary>
        /// 「複数行にも適用する」を選べる項目かどうか（設定画面での表示の出し分けに使う）。
        /// 区切り線と、表示条件を持たない項目では選べない。
        /// </summary>
        [JsonIgnore]
        public bool CanApplyToEachLine => !IsSeparator && HasSmartCondition;

        /// <summary>
        /// 実際に複数行へ適用される項目かどうか。
        ///
        /// <para>
        /// チェックを入れたあとで表示条件を「常に表示」へ戻すと、
        /// 設定ファイルには <see cref="ApplyToEachLine"/> が true のまま残る。
        /// その状態で行ごとに回すと 0 件になるため、条件のほうも必ず見る。
        /// </para>
        /// </summary>
        [JsonIgnore]
        public bool UsesEachLine => ApplyToEachLine && CanApplyToEachLine;

        /// <summary>
        /// この項目を表示する前面アプリの実行ファイル名。カンマ区切りで複数書ける。
        /// 空ならアプリを問わない。<c>.exe</c> は省略でき、大文字小文字は区別しない。
        /// </summary>
        public string AppProcess
        {
            get => _appProcess;
            set => Set(
                ref _appProcess,
                value ?? string.Empty,
                nameof(AppProcess),
                nameof(HasAppCondition));
        }

        /// <summary>
        /// この項目を表示する前面ウィンドウのタイトルに対する正規表現。空ならタイトルを見ない。
        /// </summary>
        public string AppTitlePattern
        {
            get => _appTitlePattern;
            set => Set(
                ref _appTitlePattern,
                value ?? string.Empty,
                nameof(AppTitlePattern),
                nameof(HasAppCondition));
        }

        /// <summary>
        /// 所属カテゴリの表示名。空文字ならトップレベルに表示する。
        /// 新形式では <see cref="CategoryId"/> が所属の正本で、この値は互換用の読みやすい控え。
        /// </summary>
        public string Category
        {
            get => _category;
            set => Set(
                ref _category,
                value ?? string.Empty,
                nameof(Category),
                nameof(DisplayName),
                nameof(HasCategory));
        }

        /// <summary>
        /// 所属カテゴリの安定した ID。<see cref="Category"/> は旧設定との互換性と
        /// JSON の読みやすさのために残す表示名で、実際の所属判定にはこちらを使う。
        /// </summary>
        public string CategoryId
        {
            get => _categoryId;
            set => Set(ref _categoryId, value ?? string.Empty, nameof(CategoryId), nameof(HasCategory));
        }

        /// <summary>true の場合、メニュー上では区切り線として描画する。</summary>
        public bool IsSeparator
        {
            get => _isSeparator;
            set => Set(
                ref _isSeparator,
                value,
                nameof(IsSeparator),
                nameof(IsNotSeparator),
                nameof(DisplayName),
                nameof(CanApplyToEachLine),
                nameof(UsesEachLine));
        }

        public bool AskSequenceRange
        {
            get => _askSequenceRange;
            set => Set(ref _askSequenceRange, value, nameof(AskSequenceRange));
        }

        /// <summary><c>{seq}</c> が次に出力する番号。コピーするたびに <see cref="SequenceStep"/> 分進む。</summary>
        public int SequenceValue
        {
            get => _sequenceValue;
            set => Set(ref _sequenceValue, value, nameof(SequenceValue));
        }

        /// <summary>連番の増分。</summary>
        public int SequenceStep
        {
            get => _sequenceStep;
            set => Set(ref _sequenceStep, value, nameof(SequenceStep));
        }

        /// <summary>コピー文字列が連番の差し込みを含むかどうか。</summary>
        [JsonIgnore]
        public bool UsesSequence => TemplateEngine.ContainsSequence(Text);

        /// <summary><c>{input:名前}</c>（正規表現付きも含む）による複数回キャプチャを使うかどうか。</summary>
        [JsonIgnore]
        public bool UsesInputs => TemplateEngine.GetInputNames(Text).Count > 0;

        /// <summary>
        /// <c>{choice:名前:選択肢|選択肢}</c> を使うかどうか。
        /// 書き方を誤っていても true になる（設定画面で理由を出すため）。
        /// </summary>
        [JsonIgnore]
        public bool UsesChoices => TemplateEngine.ContainsChoice(Text);

        /// <summary>クリップボードに応じて表示されるスマートアクションかどうか。</summary>
        [JsonIgnore]
        public bool HasSmartCondition => ClipboardCondition != ClipboardMatchKind.Always;

        /// <summary>スマートアクションの条件として正規表現を使うかどうか。</summary>
        [JsonIgnore]
        public bool IsRegexCondition => ClipboardCondition == ClipboardMatchKind.Regex;

        /// <summary>前面アプリによる絞り込みが設定されているかどうか。</summary>
        [JsonIgnore]
        public bool HasAppCondition
            => !string.IsNullOrWhiteSpace(AppProcess) || !string.IsNullOrWhiteSpace(AppTitlePattern);

        /// <summary>区切り線ではない通常の項目かどうか（テンプレートの切り替えに使う）。</summary>
        [JsonIgnore]
        public bool IsNotSeparator => !IsSeparator;

        /// <summary>カテゴリが設定されているかどうか（バッジの表示に使う）。</summary>
        [JsonIgnore]
        public bool HasCategory
            => !string.IsNullOrWhiteSpace(CategoryId) || !string.IsNullOrWhiteSpace(Category);

        /// <summary>一覧の 1 行目に出す名前。</summary>
        [JsonIgnore]
        public string DisplayLabel
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Name))
                {
                    return Name;
                }

                return string.IsNullOrWhiteSpace(Text)
                    ? "(名前なし)"
                    : TemplateEngine.ToSingleLine(Text, 40);
            }
        }

        /// <summary>一覧の 2 行目に出すコピー文字列のプレビュー。</summary>
        [JsonIgnore]
        public string TextPreview
            => IsRichTemplate ? "書式付き　" + TemplateEngine.ToSingleLine(Text, 60)
                : IsSnapshot ? "そのまま登録　" + TemplateEngine.ToSingleLine(SnapshotInfo, 60)
                : string.IsNullOrEmpty(Text) ? "(空)" : TemplateEngine.ToSingleLine(Text, 60);

        /// <summary>設定画面の一覧に出す表示用テキスト。</summary>
        [JsonIgnore]
        public string DisplayName
        {
            get
            {
                if (IsSeparator)
                {
                    return "──────────  (区切り線)";
                }

                string label = string.IsNullOrWhiteSpace(Name) ? "(名前なし)" : Name;
                string prefix = string.IsNullOrWhiteSpace(Category) ? string.Empty : Category + " / ";
                return prefix + label;
            }
        }

        /// <summary>
        /// 連番を出力件数分進める。int の範囲を超える場合は負数などへ周回させず、
        /// 設定画面の「1 に戻す」と同じ初期値へ戻す。
        /// </summary>
        /// <returns>上限または下限を超えるため 1 に戻した場合は true。</returns>
        public bool AdvanceSequence(int count = 1)
        {
            int step = SequenceStep == 0 ? 1 : SequenceStep;
            long next = SequenceValue + (long)step * count;

            if (next is < int.MinValue or > int.MaxValue)
            {
                ResetSequence();
                return true;
            }

            SequenceValue = (int)next;
            return false;
        }

        /// <summary>連番を初期値へ戻す。</summary>
        public void ResetSequence() => SequenceValue = InitialSequenceValue;

        // 設定の編集用コピーと保存済み項目で共有するため、中身は変更せず辞書ごと差し替える。
        private Dictionary<string, byte[]>? _snapshot;

        [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        internal Dictionary<string, byte[]>? Snapshot
        {
            get => _snapshot;
            set
            {
                _layout = null;
                Set(ref _snapshot, value, nameof(Snapshot), nameof(IsSnapshot), nameof(IsTemplate), nameof(HasExpansionTrigger),
                    nameof(CanEditSnapshotText), nameof(SnapshotInfo), nameof(TextPreview),
                    nameof(ShowOriginal), nameof(ShowEditor), nameof(HasRichSource));
            }
        }

        private RichTemplate? _layout;
        private string[]? _richParts;
        private int _richIndex;

        [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        internal string[]? RichParts
        {
            get => _richParts;
            set => Set(ref _richParts, value, nameof(RichParts), nameof(IsRichTemplate), nameof(ShowOriginal),
                nameof(ShowEditor), nameof(RichLabels), nameof(ProtectedText), nameof(RichIndex),
                nameof(EditorText), nameof(IsRichLinePlain), nameof(TextPreview));
        }

        // 元の行の先頭の編集箇所をキーにする。差し込みで文字数や改行が変わってもずれない。
        private HashSet<int>? _plainRichLines;

        [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        internal HashSet<int>? PlainRichLines
        {
            get => _plainRichLines;
            set => Set(ref _plainRichLines, value, nameof(PlainRichLines), nameof(IsRichLinePlain));
        }

        [JsonIgnore]
        public bool IsRichLinePlain
        {
            get => IsRichTemplate && Layout?.LineKey(RichIndex) is int key && PlainRichLines?.Contains(key) == true;
            set
            {
                if (!IsRichTemplate || Layout?.LineKey(RichIndex) is not int key || IsRichLinePlain == value) return;
                HashSet<int> lines = new(PlainRichLines ?? []);
                if (value) lines.Add(key);
                else lines.Remove(key);
                PlainRichLines = lines.Count == 0 ? null : lines;
            }
        }

        internal RichTemplate? Layout => _layout ??= RichTemplate.Parse(Snapshot);

        [JsonIgnore] public bool IsRichTemplate => RichParts != null;
        [JsonIgnore] public bool HasRichSource => CanEditSnapshotText && Snapshot!.ContainsKey("HTML Format");
        [JsonIgnore] public bool ShowOriginal => IsSnapshot && !IsRichTemplate;
        [JsonIgnore] public bool ShowEditor => IsTemplate || IsRichTemplate;
        [JsonIgnore] public string[] RichLabels => IsRichTemplate ? Layout?.Labels ?? [] : [];
        [JsonIgnore] public string ProtectedText => IsRichTemplate ? Layout?.ProtectedText ?? "" : "";

        [JsonIgnore]
        public int RichIndex
        {
            get => _richIndex;
            set
            {
                if (RichParts != null && value >= 0 && value < RichParts.Length)
                    Set(ref _richIndex, value, nameof(RichIndex), nameof(EditorText), nameof(IsRichLinePlain));
            }
        }

        [JsonIgnore]
        public string EditorText
        {
            get => RichParts == null ? Text : RichParts.ElementAtOrDefault(RichIndex) ?? "";
            set
            {
                if (RichParts == null) { Text = value; return; }
                if (RichIndex >= RichParts.Length || EditorText == value) return;
                RichParts[RichIndex] = value;
                // 入力・選択肢・連番の検出には編集可能な箇所だけを渡す。
                Text = string.Join('\n', RichParts);
            }
        }

        internal bool BeginRichEdit()
        {
            if (!ShowOriginal || Layout == null) return false;
            _richIndex = 0;
            RichParts = Layout.InitialParts;
            Text = string.Join('\n', RichParts);
            return true;
        }

        internal void ResetRichEdit()
        {
            _richIndex = 0;
            PlainRichLines = null;
            RichParts = null;
            Text = string.Empty;
        }

        internal RichOutput? RenderRich(DateTime now, ExpandValues values)
        {
            if (!IsRichTemplate) return null;
            return Layout?.Render(this, now, values);
        }

        [JsonIgnore]
        public bool CanEditSnapshotText => Snapshot != null && ClipboardService.IsValidSnapshot(Snapshot)
            && Snapshot.TryGetValue("UnicodeText", out var bytes) && bytes.Length % 2 == 0;

        internal bool ConvertSnapshotToTemplate()
        {
            if (!CanEditSnapshotText) return false;

            // 一覧表示用のプレビューは改行と長い本文が失われるため使わない。
            string text = System.Text.Encoding.Unicode.GetString(Snapshot!["UnicodeText"]);
            int end = text.IndexOf('\0');
            Text = TemplateEngine.EscapeLiteral(end < 0 ? text : text[..end]);
            Format = ClipFormat.Plain;
            Snapshot = null;
            return true;
        }

        [JsonIgnore]
        public bool IsSnapshot => Snapshot != null;

        [JsonIgnore]
        public bool IsTemplate => !IsSnapshot;

        [JsonIgnore]
        public string SnapshotInfo => Snapshot == null ? string.Empty
            : ClipboardService.IsValidSnapshot(Snapshot)
                ? $"保存形式　{string.Join(" / ", Snapshot.Keys)}\n{ClipboardService.SnapshotPreview(Snapshot)}"
                : "保存データが無効です。クリップボードから差し替えてください。";

        public ClipItem Clone() => new()
        {
            Id = Id,
            Snapshot = Snapshot,
            RichParts = RichParts?.ToArray(),
            PlainRichLines = PlainRichLines?.ToHashSet(),
            Name = Name,
            UseForms = UseForms,
            OptionalFields = new(OptionalFields ?? [], StringComparer.OrdinalIgnoreCase),
            RememberFields = new(RememberFields ?? [], StringComparer.OrdinalIgnoreCase),
            UseVariables = UseVariables,
            ExpansionTrigger = ExpansionTrigger,
            Text = Text,
            Category = Category,
            CategoryId = CategoryId,
            Format = Format,
            IsSeparator = IsSeparator,
            SequenceValue = SequenceValue,
            SequenceStep = SequenceStep,
            AskSequenceRange = AskSequenceRange,
            ClipboardCondition = ClipboardCondition,
            ClipboardPattern = ClipboardPattern,
            ApplyToEachLine = ApplyToEachLine,
            AppProcess = AppProcess,
            AppTitlePattern = AppTitlePattern,
        };

        public event PropertyChangedEventHandler? PropertyChanged;

        private void Set<T>(ref T field, T value, params string[] names)
        {
            if (EqualityComparer<T>.Default.Equals(field, value))
            {
                return;
            }

            field = value;
            foreach (string name in names)
            {
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
            }
        }
    }
}
