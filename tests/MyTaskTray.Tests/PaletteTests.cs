using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows.Input;
using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public class PaletteTests
{
    private static string[] Find(PaletteEntry[] entries, string query)
        => new PaletteSearch(entries).Find(query, new HashSet<string>(), new Dictionary<string, PaletteUsage>())
            .Select(h => h.Entry.Id).ToArray();

    [Theory]
    [InlineData("ｶｲｷﾞ")]
    [InlineData("かいぎ")]
    [InlineData("カイキ\u3099")]
    [InlineData("ＤＥＶ　かぎ")]
    [InlineData("DEV 連絡")]
    [InlineData("ａｂＣ")]
    public void SearchAcrossFields(string query)
    {
        PaletteEntry item = new("a", "カイギ", "dev", "会議の連絡", "ABC");
        Assert.Equal(["a"], Find([item], query));
        Assert.Equal("カイギ", item.Name);
        Assert.Empty(Find([item], query + " 未登録"));
    }

    [Fact]
    public void RanksMatchQualityThenRegistrationAndUsesWeakestTerm()
    {
        PaletteEntry[] entries = [new("1", "a b c", "xy"), new("2", "q", "abc xy"),
            new("3", "xabc", "xy"), new("4", "abcd", "xy"), new("5", "abc", "x y"), new("6", "abc", "xy"),
            new("7", "q", "xy", Trigger: "abc")];
        Assert.Equal(["5","6","7","4","3","2","1"], Find(entries, "abc"));
        Assert.Equal(["2","3","4","6","7","1","5"], Find(entries, "xy abc"));
        Assert.Empty(Find(entries, "cba"));
    }

    [Fact]
    public void FavoritesRecencyFrequencyAndDuplicates()
    {
        var now = DateTimeOffset.UtcNow;
        var data = new Dictionary<string, PaletteUsage>
        {
            ["b"] = new(99, now.AddDays(-1)), ["c"] = new(1, now), ["d"] = new(2, now)
        };
        PaletteSearch search = new([new("a","a"), new("b","b"), new("c","c"), new("d","d"), new("a","a")]);
        var favorites = new HashSet<string> { "a" };
        Assert.Equal(["a","d","c","b"], search.Find("　", favorites, data).Select(h => h.Entry.Id));
        Assert.Equal("b", search.Find("b", favorites, data).Single().Entry.Id);
    }

    [Fact]
    public void PreviewCountsLineBreaksAndRejectsOversizeWithoutTruncating()
    {
        PaletteCatalog catalog = new(new(), new("test.exe", ""), new string('a', 333_333), DateTime.Now);
        IReadOnlyDictionary<string, string> row = new Dictionary<string, string>();
        PaletteEntry entry = new("id", "一覧", Item: new() { Text = "{clip}" }, Rows: [row, row, row]);
        Assert.False(catalog.Preview(entry).CanExecute);
        Assert.Equal(666_667, catalog.Preview(entry with { Rows = [row, row] }).Text.Length);
    }

    [Fact]
    public void ConditionsVisibilityAndSequencePreview()
    {
        AppSettings settings = new()
        {
            Items = [new() { Id="s", IsSeparator=true }, new() { Id="x", AppProcess="other.exe" },
                new() { Id="y", Text="{seq} {clip}", ClipboardCondition=ClipboardMatchKind.HasText, SequenceValue=17 }],
            SelectionRules = [new("user-1", "置換", true, "x", "y"), new("user-2", "非表示", false, "x", "z")]
        };
        PaletteCatalog catalog = new(settings, new("test.exe", ""), "x", DateTime.Now);
        var rows = catalog.Entries(new([], [])).ToList();
        Assert.Equal(["item:y", "rule:user-1"], rows.Select(r => r.Id));
        Assert.Equal("17 x", catalog.Preview(rows[0]).Text);
        Assert.Equal("y", catalog.Preview(rows[1]).Text);
        Assert.Equal("17 x", catalog.Preview(rows[0]).Text);
        Assert.Equal(17, settings.Items.Last().SequenceValue);
        Assert.Empty(new PaletteCatalog(settings, ForegroundApp.Unknown, "", DateTime.Now).Entries(new([], [])));
    }

    [Fact]
    public void PreviewRequiresInputAndRejectsBlankAndInvalidDate()
    {
        PaletteCatalog catalog = new(new(), ForegroundApp.Unknown, "invalid", DateTime.Now);
        PaletteEntry entry = new("i","",Item:new() { Text="{input:名前} {choice:色:赤|青}" });
        Assert.True(catalog.Preview(entry).NeedsInput);
        var result = catalog.Preview(entry, new Dictionary<string,string> { ["名前"] = "{seq}" },
            new Dictionary<string,string> { ["色"] = "赤" });
        Assert.False(result.NeedsInput);
        Assert.Equal("{seq} 赤", result.Text);
        Assert.False(catalog.Preview(new("j","",Item:new() { Text="{date@clip}" })).CanExecute);
        Assert.False(catalog.Preview(new("k","",Item:new())).CanExecute);
    }

    [Fact]
    public void HistoryStoresOnlyIdentifiersAndCounters()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "{");
            PaletteHistory history = new(path);
            Assert.Empty(history.Data);
            var now = DateTimeOffset.UtcNow;
            Assert.True(history.Record("item:a", now));
            Assert.True(history.Record("item:a", now));
            Assert.True(history.Record("item:b", now));
            var reloaded = new PaletteHistory(path);
            Assert.Equal(2, reloaded.Data["item:a"].Count);
            Assert.True(reloaded.Prune(["item:a"]));
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var row = Assert.Single(doc.RootElement.EnumerateObject());
            Assert.Equal("item:a", row.Name);
            Assert.Equal(["Count","Last"], row.Value.EnumerateObject().Select(p => p.Name));
            Assert.True(reloaded.Clear());
            Assert.False(File.Exists(path));
            Assert.Empty(reloaded.Data);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void SettingsRoundTripAndConflicts()
    {
        var path = Path.GetTempFileName();
        try
        {
            AppSettings settings = new();
            Assert.True(settings.ShowPalette && settings.RestorePaletteClipboard);
            Assert.False(settings.PaletteCopyOnEnter);
            Assert.Empty(settings.PaletteHotKey);
            settings.PaletteHotKey = settings.SelectionHotKey = "Ctrl+Alt+P";
            Assert.NotNull(WorkflowKeys.Validate(settings));
            settings.SelectionHotKey = "";
            Assert.Null(WorkflowKeys.Validate(settings));
            settings.Items = [new() { Id="a", Name="旧" }];
            settings.PaletteFavorites.Add("item:a");
            settings.PaletteCopyOnEnter = settings.PaletteCenter = true;
            var copy = settings.Clone();
            settings.PaletteFavorites.Clear();
            copy.Items[0].Name = "新";
            SettingsStore.Save(copy, path);
            var loaded = SettingsStore.Load(path);
            Assert.Equal("Ctrl+Alt+P", loaded.PaletteHotKey);
            Assert.True(loaded.PaletteCenter && loaded.PaletteCopyOnEnter);
            Assert.Contains("item:a", loaded.PaletteFavorites);
            Assert.Contains("item:a", PaletteHistory.ValidIds(loaded, []));
            loaded.Items.Clear();
            Assert.DoesNotContain("item:a", PaletteHistory.ValidIds(loaded, []));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void ImeAndRepeatDoNotExecute()
    {
        Assert.True(PaletteWindow.IgnoreKey(Key.ImeProcessed, false, false));
        Assert.True(PaletteWindow.IgnoreKey(Key.Enter, true, false));
        Assert.True(PaletteWindow.IgnoreKey(Key.Enter, false, true));
        Assert.False(PaletteWindow.IgnoreKey(Key.Down, false, true));
        Assert.False(PaletteWindow.IgnoreKey(Key.Enter, false, false));
    }

    [Fact]
    public void CaretMustRemainAtSameRange()
    {
        Assert.True(SelectionTarget.SameSelection([42], [42], "", "", true));
        Assert.False(SelectionTarget.SameSelection([42], [42], "", "", false));
        Assert.False(SelectionTarget.SameSelection([42], [43], "", "", true));
    }

    [Theory]
    [InlineData("取消", false, 0, 0)]
    [InlineData("対象消失", false, 0, 0)]
    [InlineData("送信前の移動", false, 2, 0)]
    [InlineData("外部更新", false, 1, 0)]
    [InlineData("送信失敗", false, 2, 1)]
    [InlineData("復元", true, 2, 1)]
    [InlineData("復元なし", true, 1, 1)]
    [InlineData("コピー", true, 1, 0)]
    public async Task DeliveryRequiresVerifiedOutput(string scenario, bool success, int writes, int sends)
    {
        int verified = 0, written = 0, sent = 0;
        uint number = 1;
        bool Write(Dictionary<string,byte[]> data, IntPtr owner, uint? expected, out uint next)
        {
            Assert.Equal(number, expected);
            written++;
            next = ++number;
            return true;
        }
        Task<bool> Verify()
        {
            verified++;
            if (scenario == "外部更新" && verified == 2) number++;
            return Task.FromResult(scenario != "対象消失" && !(scenario == "送信前の移動" && verified == 2));
        }
        WorkflowClipboard clipboard = new(number, [], () => number, Write);
        using (var session = new SelectionSession(1) { Clipboard = clipboard })
        {
            var ok = await PaletteDelivery.TryOutput(clipboard, 1, WorkflowClipboard.Payload("確認", ClipFormat.Plain),
                scenario == "コピー", scenario != "復元なし", () => scenario != "取消", Verify,
                () => { sent++; return scenario != "送信失敗"; });
            Assert.Equal(success, ok);
        }
        Assert.Equal(writes, written);
        Assert.Equal(sends, sent);
        if (scenario == "コピー") Assert.Equal(0, verified);
    }

    [Fact]
    public void RichPayloadPreservesExternalChanges()
    {
        var payload = WorkflowClipboard.Payload("<b>日</b>", ClipFormat.Html);
        Assert.Contains("<b>日</b>", Encoding.UTF8.GetString(payload["HTML Format"]));
        Assert.Equal("<b>日</b>\0", Encoding.Unicode.GetString(payload["UnicodeText"]));
        uint sequence = 1;
        int writes = 0;
        bool Write(Dictionary<string,byte[]> data, IntPtr owner, uint? expected, out uint written)
        {
            writes++;
            written = ++sequence;
            return true;
        }
        WorkflowClipboard clipboard = new(sequence, [], () => sequence, Write);
        Assert.True(clipboard.WriteFormats(payload, 1));
        sequence++;
        clipboard.Restore(1);
        Assert.False(clipboard.WriteFormats(payload, 1));
        Assert.Equal(1, writes);
    }
}
