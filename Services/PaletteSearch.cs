using System.Text;
using MyTaskTray.Models;

namespace MyTaskTray.Services;

internal sealed record PaletteEntry(string Id, string Name, string Category = "", string Body = "",
    string Trigger = "", ClipItem? Item = null, SelectionRule? Rule = null, TrayActionDefinition? Tool = null,
    IReadOnlyList<IReadOnlyDictionary<string, string>>? Rows = null, WorkSet? Set = null)
{
    public bool Launch => Set != null || Tool?.Kind == TrayActionKind.Session;
    public string Detail => string.Join("　", new[] { Category, Trigger, Item?.HasSmartCondition == true
        ? "スマートアクション" : "" }.Where(s => s.Length > 0));
}

internal sealed record PaletteHit(PaletteEntry Entry, bool Favorite, PaletteUsage? Usage)
{
    public string Label => (Favorite ? "★  " : "") + Entry.Name;
    public string Detail => Entry.Detail + (Usage == null ? "" : $"　{Usage.Last.LocalDateTime:g}　{Usage.Count} 回");
}

// 索引はパレットを開いている間だけ保持する。正規化した値は出力に渡さない。
internal sealed class PaletteSearch(IEnumerable<PaletteEntry> entries)
{
    private sealed class Index(PaletteEntry entry)
    {
        public readonly PaletteEntry Entry = entry;
        private readonly string[] _fields = [Fold(entry.Item?.Name ?? entry.Name), Fold(entry.Trigger),
            Fold(entry.Category), Fold(entry.Body)];

        public int Score(string word)
        {
            if (_fields[0] == word || _fields[1] == word) return 0;
            if (_fields[0].StartsWith(word, StringComparison.Ordinal) ||
                _fields[1].StartsWith(word, StringComparison.Ordinal)) return 1;
            if (_fields[0].Contains(word) || _fields[1].Contains(word)) return 2;
            if (_fields[2].Contains(word) || _fields[3].Contains(word)) return 3;
            foreach (var field in _fields)
            {
                int i = 0;
                foreach (char c in field)
                    if (c == word[i] && ++i == word.Length) return 4;
            }
            return 5;
        }
    }

    private static string Fold(string s)
    {
        try { return JapaneseText.Kana(s.Normalize(NormalizationForm.FormKC), true).ToUpperInvariant(); }
        catch (ArgumentException) { return s.ToUpperInvariant(); }
    }

    private readonly Index[] _index = entries.DistinctBy(e => e.Id).Select(e => new Index(e)).ToArray();

    public List<PaletteHit> Find(string query, ISet<string> favorites, IReadOnlyDictionary<string, PaletteUsage> history)
    {
        var words = Fold(query).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        List<(int Rank, PaletteHit Hit)> hits = [];
        foreach (var index in _index)
        {
            int rank = 0;
            foreach (var word in words)
            {
                rank = Math.Max(rank, index.Score(word));
                if (rank == 5) break;
            }
            if (rank == 5) continue;
            var id = index.Entry.Id;
            hits.Add((rank, new(index.Entry, favorites.Contains(id), history.GetValueOrDefault(id))));
        }
        return hits.OrderBy(x => x.Rank).ThenByDescending(x => x.Hit.Favorite)
            .ThenByDescending(x => x.Hit.Usage?.Last).ThenByDescending(x => x.Hit.Usage?.Count)
            .Select(x => x.Hit).ToList();
    }
}
