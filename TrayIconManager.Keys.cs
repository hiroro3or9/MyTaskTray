using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

internal static class WorkflowKeys
{
    internal static (int Id, string Label, string Key)[] Bindings(AppSettings s) =>
    [
        (GlobalHotKeyIds.Menu, "トレイメニューを開く", s.MenuHotKey),
        (GlobalHotKeyIds.SwapCopy, "Swap コピー", s.SwapCopyHotKey),
        (0x4D5F, "連続コピー＆ペースト", s.SequentialHotKey),
        (0x4D56, "分割して貼り付け", s.SplitHotKey),
        (0x4D57, "まとめる", s.JoinHotKey),
        (0x4D5E, "繰り返しコピーの設定を開く", s.RepeatHotKey),
        (0x4D5D, "作業セット", s.WorkSetHotKey),
        (0x4D5C, "例からルールを作成", s.ExampleHotKey),
        (0x4D5B, "穴埋め式テンプレート", s.FormHotKey),
        (0x4D5A, "一時メモリ", s.MemoryHotKey),
        (0x4D59, "検索パレット", s.PaletteHotKey),
        (0x4D58, "選択文字列のその場変換", s.SelectionHotKey)
    ];

    /// <summary>
    /// 各キーの誤りを、渡した順に返す。誤りがなければ空文字。空欄は「無効」として受け付ける。
    /// 重複は、どちらを直してもよいため両方に付ける。
    /// </summary>
    internal static IReadOnlyList<string> FindErrors(IReadOnlyList<(string Label, string Key)> keys)
    {
        string[] errors = [.. keys.Select(_ => "")];
        Dictionary<(uint, uint), int> assigned = [];
        for (int i = 0; i < keys.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(keys[i].Key)) continue;
            if (!HotKeyGesture.TryParse(keys[i].Key, out var gesture, out errors[i])) continue;
            var pair = (gesture.Modifiers, gesture.VirtualKey);
            if (assigned.TryAdd(pair, i)) continue;
            int first = assigned[pair];
            errors[i] = $"「{keys[first].Label}」と同じキーです。";
            if (errors[first].Length == 0) errors[first] = $"「{keys[i].Label}」と同じキーです。";
        }
        return errors;
    }

    public static string? Validate(AppSettings settings)
    {
        var bindings = Bindings(settings);
        var errors = FindErrors([.. bindings.Select(b => (b.Label, b.Key))]);
        for (int i = 0; i < errors.Count; i++)
            if (errors[i].Length > 0) return $"{bindings[i].Label}　{errors[i]}";
        return null;
    }
}

public sealed partial class TrayIconManager
{
    private Dictionary<(uint, uint), GlobalHotKey> _registered = [];
    private Dictionary<(uint, uint), Action> _handlers = [];

    // 使用中の組み合わせは登録を維持して役割だけ交換する。保存失敗時は追加分だけ解放。
    private bool ApplyKeys(AppSettings settings, bool startup, bool save = false)
    {
        Dictionary<(uint, uint), GlobalHotKey> next = [];
        Dictionary<(uint, uint), Action> handlers = [];
        List<GlobalHotKey> added = [];
        try
        {
            foreach (var (id, label, key) in WorkflowKeys.Bindings(settings))
            {
                if (string.IsNullOrWhiteSpace(key)) continue;
                if (!HotKeyGesture.TryParse(key, out var gesture, out var error))
                {
                    ToastWindow.ShowToast($"{label} のキーが不正です", error);
                    if (!startup) return false;
                    continue;
                }
                var pair = (gesture.Modifiers, gesture.VirtualKey);
                if (!_registered.TryGetValue(pair, out var registration))
                {
                    try
                    {
                        registration = new GlobalHotKey(gesture, () => _handlers.GetValueOrDefault(pair)?.Invoke(), id);
                        added.Add(registration);
                    }
                    catch (Exception) { registration = null; }
                }
                if (registration?.IsRegistered != true || !next.TryAdd(pair, registration))
                {
                    ToastWindow.ShowToast($"{label} のキーを登録できません", $"{gesture.DisplayName} の競合を確認してください。");
                    if (!startup) return false;
                    continue;
                }
                handlers[pair] = id switch
                {
                    GlobalHotKeyIds.Menu => ShowMenuFromHotKey,
                    GlobalHotKeyIds.SwapCopy => RunSwapCopy,
                    0x4D5F => StartSequentialFromHotKey,
                    0x4D56 => () => OpenList(false),
                    0x4D57 => () => OpenList(true),
                    0x4D5E => ShowRepeatSettings,
                    0x4D5D => () => StartPalette(TextExpansionTarget.Capture(), setsOnly: true),
                    0x4D5C => OpenExampleRules,
                    0x4D5B => () => StartPalette(TextExpansionTarget.Capture(), formsOnly: true),
                    0x4D5A => OpenMemory,
                    0x4D59 => () => StartPalette(TextExpansionTarget.Capture()),
                    0x4D58 => () => StartSelection(TextExpansionTarget.Capture()),
                    _ => throw new InvalidOperationException("未登録の操作です。")
                };
            }
            if (save) SettingsStore.Save(settings);
            var previous = _registered;
            _registered = next;
            _handlers = handlers;
            foreach (var (pair, registration) in previous)
                if (!next.ContainsKey(pair)) registration.Dispose();
            return true;
        }
        finally
        {
            foreach (var key in added)
                if (!_registered.ContainsValue(key)) key.Dispose();
        }
    }
}
