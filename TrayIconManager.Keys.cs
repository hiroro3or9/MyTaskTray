using MyTaskTray.Models;
using MyTaskTray.Services;

namespace MyTaskTray;

internal static class WorkflowKeys
{
    internal static (int Id, string Label, string Key)[] Bindings(AppSettings s) =>
    [
        (GlobalHotKeyIds.Menu, "メニュー", s.MenuHotKey),
        (GlobalHotKeyIds.SwapCopy, "Swap コピー", s.SwapCopyHotKey),
        (0x4D56, "分割して貼り付け", s.SplitHotKey),
        (0x4D57, "まとめる", s.JoinHotKey)
    ];

    public static string? Validate(AppSettings settings)
    {
        Dictionary<(uint, uint), string> assigned = [];
        foreach (var (_, label, key) in Bindings(settings))
        {
            if (string.IsNullOrWhiteSpace(key)) continue;
            if (!HotKeyGesture.TryParse(key, out var gesture, out var error)) return $"{label}　{error}";
            var pair = (gesture.Modifiers, gesture.VirtualKey);
            if (!assigned.TryAdd(pair, label)) return $"{label} と {assigned[pair]} のキーが同じです。";
        }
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
                    0x4D56 => () => OpenList(false),
                    _ => () => OpenList(true)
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
