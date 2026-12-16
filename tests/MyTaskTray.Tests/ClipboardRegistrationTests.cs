using System.IO;
using System.Text;
using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public sealed class ClipboardRegistrationTests
{
    [Fact]
    public void SettingsRoundTripKeepsOrderAndBytesWithoutTemplateExpansion()
    {
        var snapshot = new Dictionary<string, byte[]>
        {
            ["HTML Format"] = Encoding.UTF8.GetBytes("<b>日本語</b>\0"),
            ["Chromium Web Custom MIME Data Format"] = [0, 255, 42, 0],
            ["UnicodeText"] = Encoding.Unicode.GetBytes("  {seq}\r\n{input:名前}  \0")
        };
        var settings = new AppSettings
        {
            Items = [new ClipItem { Name = "保存", Snapshot = snapshot }, new ClipItem { Text = "普通" }]
        };
        string path = Path.GetTempFileName();
        try
        {
            SettingsStore.Save(settings.Clone(), path);
            var loaded = SettingsStore.Load(path);
            var item = loaded.Items[0];
            Assert.True(item.IsSnapshot);
            Assert.False(item.UsesSequence);
            Assert.False(item.UsesInputs);
            Assert.Contains("{seq}", item.SnapshotInfo);
            Assert.NotNull(item.Snapshot);
            Assert.Equal(snapshot.Keys.ToArray(), item.Snapshot.Keys.ToArray());
            foreach (var (name, bytes) in snapshot) Assert.Equal(bytes, item.Snapshot[name]);
            Assert.True(loaded.Items[1].IsTemplate);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EditingUsesFullLiteralTextAndLeavesSavedCopyIntact()
    {
        string text = "  {seq}\r\n" + new string('あ', 450) + "  ";
        var saved = new ClipItem
        {
            Id = "stable", Name = "名前", Category = "分類",
            Snapshot = new()
            {
                ["UnicodeText"] = Encoding.Unicode.GetBytes(text + "\0余白"),
                ["HTML Format"] = [1, 2]
            }
        };
        var edited = saved.Clone();
        var changed = new List<string?>();
        edited.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Assert.True(edited.ConvertSnapshotToTemplate());
        Assert.True(edited.IsTemplate);
        Assert.False(edited.UsesSequence);
        Assert.Equal(TemplateEngine.EscapeLiteral(text), edited.Text);
        Assert.Equal(("stable", "名前", "分類"), (edited.Id, edited.Name, edited.Category));
        Assert.Contains(nameof(ClipItem.IsTemplate), changed);
        Assert.Contains(nameof(ClipItem.TextPreview), changed);
        Assert.True(saved.IsSnapshot);
        Assert.Empty(saved.Text);
        Assert.Equal(2, saved.Snapshot!.Count);
    }

    [Fact]
    public void ReplacingAnImageUpdatesPreviewWithoutChangingOriginal()
    {
        var saved = new ClipItem { Snapshot = new() { ["PNG"] = [1, 2] } };
        var edited = saved.Clone();
        Assert.False(edited.ConvertSnapshotToTemplate());
        var changed = new List<string?>();
        edited.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        edited.Snapshot = new() { ["UnicodeText"] = Encoding.Unicode.GetBytes("更新済み\0") };
        Assert.Contains(nameof(ClipItem.SnapshotInfo), changed);
        Assert.Contains(nameof(ClipItem.CanEditSnapshotText), changed);
        Assert.Contains("更新済み", edited.SnapshotInfo);
        Assert.True(edited.CanEditSnapshotText);
        Assert.Contains("画像", saved.SnapshotInfo);
    }

    [Fact]
    public void RejectsUnknownFormatsEmptyDataAndOversizedTotals()
    {
        Assert.False(ClipboardService.IsValidSnapshot(new()));
        Assert.False(ClipboardService.IsValidSnapshot(new() { ["Object Descriptor"] = [1] }));
        Assert.False(ClipboardService.IsValidSnapshot(new() { ["PNG"] = [] }));
        var data = new Dictionary<string, byte[]> { ["PNG"] = new byte[ClipboardService.MaxSnapshotBytes] };
        Assert.True(ClipboardService.IsValidSnapshot(data));
        data["HTML Format"] = [1];
        Assert.False(ClipboardService.IsValidSnapshot(data));
    }

    [Fact]
    public void ImageNeedsNoTextAndCannotBeUsedForTextExpansion()
    {
        var item = new ClipItem { Snapshot = new() { ["PNG"] = [1, 2] }, ExpansionTrigger = ";img" };
        Assert.Contains("画像", item.SnapshotInfo);
        Assert.False(TextExpansionMatcher.TryValidate([item], out _, out _));
    }
}
