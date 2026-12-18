using System.IO;
using System.Text.Json;
using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed record PaletteUsage(long Count, DateTimeOffset Last);

internal sealed class PaletteHistory(string path)
{
    public static PaletteHistory Local { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MyTaskTray", "usage.json"));

    private readonly Dictionary<string, PaletteUsage> _data = Read(path);
    public IReadOnlyDictionary<string, PaletteUsage> Data => _data;

    private static Dictionary<string, PaletteUsage> Read(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Dictionary<string, PaletteUsage>>(File.ReadAllText(path))?
                    .Where(x => x.Value is { Count: > 0 }).ToDictionary() ?? [];
        }
        catch (Exception) { }
        return [];
    }

    public bool Record(string id, DateTimeOffset now)
    {
        long count = _data.GetValueOrDefault(id)?.Count ?? 0;
        _data[id] = new(count == long.MaxValue ? count : count + 1, now);
        return Save();
    }

    public bool Prune(HashSet<string> valid)
    {
        var stale = _data.Keys.Except(valid).ToArray();
        foreach (var id in stale) _data.Remove(id);
        return stale.Length == 0 || Save();
    }

    public bool Clear()
    {
        try
        {
            File.Delete(path + ".tmp");
            File.Delete(path);
            _data.Clear();
            return true;
        }
        catch (DirectoryNotFoundException) { _data.Clear(); return true; }
        catch (Exception) { return false; }
    }

    private bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(_data));
            File.Move(path + ".tmp", path, true);
            return true;
        }
        catch (Exception) { return false; }
    }

    internal static HashSet<string> ValidIds(AppSettings settings, IEnumerable<TrayActionDefinition> tools)
        => settings.Items.Where(i => !i.IsSeparator).Select(i => "item:" + i.Id)
            .Concat(SelectionTransforms.Normalize(settings.SelectionRules).Where(r => r.Custom).Select(r => "rule:" + r.Id))
            .Concat(settings.WorkSets.Select(s => "set:" + s.Id))
            .Concat(tools.Select(t => "tool:" + t.Id)).ToHashSet();
}
