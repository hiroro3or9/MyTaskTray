using System.IO;
using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public sealed class WorkflowTests
{
    [Theory]
    [InlineData("A\t\tC\r\nD\tE\tF\r\n", false, "A||C|D|E|F")]
    [InlineData("A\t\tC\r\nD\tE\tF\r\n", true, "A|D||E|C|F")]
    [InlineData("\"東京,本社\",山田,", false, "東京,本社|山田|")]
    [InlineData("\"A\"\"B\r\nC\",D\n", false, "A\"B\r\nC|D")]
    [InlineData("a\r\nb\rc\n\n", false, "a|b|c|")]
    [InlineData("a,b\nc", false, "a,b|c")]
    public void Auto(string text, bool columns, string expected)
    {
        var (list, _) = WorkflowList.Split(text, SplitMode.Auto, columns: columns);
        Assert.Equal(expected.Split('|'), list.Items.Select(i => i.Value));
        Assert.Equal(list.Items.Count, list.Items.Select(i => i.Id).Distinct().Count());
    }

    [Fact]
    public void RaggedTableRequiresExplicitPadding()
    {
        Assert.Throws<FormatException>(() => WorkflowList.Split("a\tb\nc", SplitMode.Tab));
        var last = WorkflowList.Split("a\tb\nc", SplitMode.Tab, pad: true).List.Items.Last();
        Assert.Equal(2, last.Column);
        Assert.Equal(2, last.Row);
        Assert.Empty(last.Value);
        Assert.Equal(last.Id, (last with { Value = "d" }).Id);
    }

    [Fact]
    public void RegexAndLiteral()
    {
        Assert.Equal(3, WorkflowList.Split("a1b2", SplitMode.Regex, "(\\d)").List.Items.Count);
        Assert.Equal(3, WorkflowList.Split("a....b", SplitMode.Literal, "..").List.Items.Count);
        Assert.Throws<FormatException>(() => WorkflowList.Split("abc", SplitMode.Regex, "^"));
        Assert.Throws<FormatException>(() => WorkflowList.Split("abc", SplitMode.Regex, "["));
        Assert.Throws<FormatException>(() => WorkflowList.Split("abc", SplitMode.Literal));
        Assert.Throws<FormatException>(() => WorkflowList.Split("\"abc", SplitMode.Csv));
    }

    [Fact]
    public void LimitsApplyBeforeOutput()
    {
        Assert.Equal(1000, WorkflowList.Split(new string('\t', 999), SplitMode.Tab).List.Items.Count);
        Assert.Throws<FormatException>(() => WorkflowList.Split(new string('\t', 1000), SplitMode.Tab));
        Assert.Throws<FormatException>(() => WorkflowList.Split(new string('\t', 50) + new string('\n', 50), SplitMode.Tab, pad: true));
        WorkflowList list = new([new(new string('a', 1_000_000))]);
        Assert.Throws<FormatException>(() => new WorkflowJoin("", "{value}.").Render(list));
        Assert.Throws<FormatException>(() => new WorkflowList([.. list.Items, new("a")]));
        Assert.Throws<FormatException>(() => new WorkflowList([new("a\0b")]));
    }

    [Fact]
    public void JoinDoesNotReinterpretValuesOrChangeInput()
    {
        var values = new WorkflowList([new(" B "), new("A"), new("B")]);
        var result = new WorkflowJoin("\r\n", "{index}. 【{value}】", true, true, true, 1).Render(values);
        Assert.Equal(("1. 【A】\r\n2. 【B】", 2), result);
        Assert.Equal(" B ", values.Items[0].Value);
        Assert.Equal("{{index}}", new WorkflowJoin("", "{{{value}}}").Render(new([new("{index}")])).Text);
        Assert.Equal("\"a\"\"b\",\"\"", new WorkflowJoin(",", Quote: true).Render(new([new("a\"b"), new("")])).Text);
        Assert.Throws<FormatException>(() => new WorkflowJoin("", "{seq}").Render(values));
        Assert.Throws<FormatException>(() => new WorkflowJoin("", RemoveEmpty: true).Render(new([new("")])));
    }

    [Fact]
    public void QueueAndCancellation()
    {
        SequentialCopyPasteQueue queue = new();
        Assert.False(queue.TryLoad(new([])));
        Assert.True(queue.TryLoad(new([new(""), new("a")])));
        Assert.False(queue.TryLoad(new([new("x")])));
        Assert.Equal("", queue.Next!.Value);
        queue.Advance();
        Assert.Equal("a", queue.Next!.Value);
        Assert.True(SequentialCopyPasteSession.NeedsTab(true, 1));
        Assert.False(SequentialCopyPasteSession.NeedsTab(true, 0));
        Assert.False(SequentialCopyPasteSession.NeedsTab(false, 1));
        using ActionSessionManager manager = new();
        using MemoryStream first = new(), second = new();
        Assert.True(manager.TryStart("a", "分割", first));
        Assert.False(manager.TryStart("a", "分割", second));
        Assert.True(manager.CancelCurrent());
        Assert.False(first.CanRead);
        Assert.True(manager.TryStart("a", "分割", second));
        Assert.False(manager.Cancel("a", first));
        Assert.True(second.CanRead);
    }

    [Fact]
    public void SplitPasteAndRestoreUseSequenceAfterClose()
    {
        uint number = 1;
        List<string> values = [];
        bool Write(Dictionary<string, byte[]> data, IntPtr owner, uint? expected, out uint written)
        {
            Assert.Equal(number, expected);
            values.Add(System.Text.Encoding.Unicode.GetString(data["UnicodeText"]).TrimEnd('\0'));
            number++;
            written = ClipboardService.CloseAndGetWrittenSequence(owner,
                () => { number += 3; return true; }, () => number, () => owner);
            return written != 0;
        }

        var original = WorkflowClipboard.Payload("A,B", ClipFormat.Plain);
        var clipboard = new WorkflowClipboard(number, original, () => number, Write);
        foreach (var item in WorkflowList.Split("A,B", SplitMode.Auto).List.Items)
        {
            Assert.True(clipboard.Write(item.Value, 1));
            Assert.True(clipboard.Current);
        }
        clipboard.Restore(1);
        Assert.Equal(new[] { "A", "B", "A,B" }, values);
    }

    [Fact]
    public void RejectUnconfirmedClipboardWriteAfterClose()
    {
        Assert.Equal(0u, ClipboardService.CloseAndGetWrittenSequence(1, () => false, () => 5, () => 1));
        Assert.Equal(0u, ClipboardService.CloseAndGetWrittenSequence(1, () => true, () => 0, () => 1));
        Assert.Equal(0u, ClipboardService.CloseAndGetWrittenSequence(1, () => true, () => 5, () => 2));
        uint number = 5;
        Assert.Equal(0u, ClipboardService.CloseAndGetWrittenSequence(1, () => true, () => number++, () => 1));
    }

    [Fact]
    public void ClipboardOwnershipRequiresKnownUnchangedNumber()
    {
        Assert.False(WorkflowClipboard.Matches(0, 0));
        Assert.False(WorkflowClipboard.Matches(123, 124));
        Assert.True(WorkflowClipboard.Matches(123, 123));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RestoreOnlyOurLastWrite(bool interrupted)
    {
        uint number = 17;
        List<Dictionary<string, byte[]>> writes = [];
        Dictionary<string, byte[]> original = new() { ["UnicodeText"] = [65, 0, 0, 0] };
        bool Write(Dictionary<string, byte[]> data, IntPtr owner, uint? expected, out uint written)
        {
            Assert.Equal(number, expected);
            writes.Add(data);
            written = ++number;
            return true;
        }
        WorkflowClipboard clipboard = new(number, original, () => number, Write);
        Assert.True(clipboard.Write("", 1));
        clipboard.Restore(1);
        Assert.Empty(writes);
        Assert.True(clipboard.Write("B", 1));
        Assert.True(clipboard.Write("C", 1));
        if (interrupted)
        {
            number++;
            Assert.False(clipboard.Write("D", 1));
            Assert.False(clipboard.Write("", 1));
        }
        clipboard.Restore(1);
        clipboard.Restore(1);
        Assert.Equal(interrupted ? 2 : 3, writes.Count);
        if (!interrupted) Assert.Same(original, writes.Last());
    }

    [Fact]
    public void AutoIgnoresTabInQuotedCsvCell()
    {
        var result = WorkflowList.Split("\"a\tb\",c", SplitMode.Auto);
        Assert.Equal(SplitMode.Csv, result.Mode);
        Assert.Equal("a\tb", result.List.Items[0].Value);
    }

    [Fact]
    public void MigrationBackupAndSettingsRoundTrip()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(dir.FullName, "settings.json");
            const string json = "{\"Version\":3,\"MenuHotKey\":\"Ctrl+Alt+V\",\"Items\":[{\"Id\":\"old\",\"Text\":\"{seq}\"}]}";
            File.WriteAllText(file, json);
            var s = SettingsStore.Load(file);
            Assert.Equal(json, File.ReadAllText(file + ".v3.bak"));
            Assert.Equal(4, s.Version);
            Assert.Empty(s.SplitHotKey);
            Assert.Empty(s.JoinHotKey);
            Assert.True(s.RestoreSplitClipboard);
            s.SplitHotKey = "Ｃｔｒｌ＋Ａｌｔ＋Ｖ";
            Assert.NotNull(WorkflowKeys.Validate(s));
            s.SplitHotKey = "Ctrl+Alt+S";
            s.JoinHotKey = "Ctrl+Alt+J";
            s.RestoreSplitClipboard = false;
            Assert.Null(WorkflowKeys.Validate(s));
            SettingsStore.Save(s.Clone(), file);
            var saved = SettingsStore.Load(file);
            Assert.False(saved.RestoreSplitClipboard);
            Assert.Equal("Ctrl+Alt+J", saved.JoinHotKey);
            Assert.Equal("Ctrl+Alt+S", saved.SplitHotKey);
            Assert.Equal("old", saved.Items.Single().Id);
            Assert.Equal("{seq}", saved.Items.Single().Text);
            saved.IsFallback = true;
            Assert.Throws<InvalidOperationException>(() => SettingsStore.Save(saved, file));
        }
        finally { dir.Delete(true); }
    }
}
