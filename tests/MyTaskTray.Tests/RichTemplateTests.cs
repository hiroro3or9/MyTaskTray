using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public sealed class RichTemplateTests
{
    private const string Custom = "Chromium Web Custom MIME Data Format";
    private const string Mention = """<span data-mention="u>1" contenteditable="false"><b>田中</b></span>""";
    private static readonly DateTime Now = new(2026, 12, 18);

    private static ClipItem Make(string fragment, string text)
    {
        var payload = WorkflowClipboard.Payload(text, ClipFormat.Plain);
        payload["HTML Format"] = Encoding.UTF8.GetBytes(CfHtml.Build(fragment) + "\0");
        payload[Custom] = [0, 127, 255, 0];
        return new ClipItem { Id = "msg", Name = "報告", Snapshot = payload };
    }

    private static string Fragment(Dictionary<string, byte[]> data)
    {
        var bytes = data["HTML Format"];
        var header = Encoding.UTF8.GetString(bytes);
        int Offset(string field) => int.Parse(Regex.Match(header, field + @":(\d+)").Groups[1].Value);
        Assert.Equal(bytes.Length - 1, Offset("EndHTML"));
        Assert.Equal(0, bytes[^1]);
        return Encoding.UTF8.GetString(bytes, Offset("StartFragment"), Offset("EndFragment") - Offset("StartFragment"));
    }

    [Fact]
    public void PlainLineAppliesAcrossTextRunsAndLeavesMentionsAndOtherLinesIntact()
    {
        const string body = "<p><b>前</b></p><p>" + Mention
            + " <span style='color:red'><strong>本日</strong></span><a href='https://example.com'>情報</a></p><i>後</i>";
        var item = Make(body, "前\r\n@田中 本日情報\r\n後");
        Assert.True(item.BeginRichEdit());
        item.RichIndex = 1;
        item.EditorText = "{date:MM/dd} {input:値}";
        item.IsRichLinePlain = true;
        item.RichIndex = 2;
        Assert.True(item.IsRichLinePlain);
        item.RichIndex = 3;
        Assert.False(item.IsRichLinePlain);
        var values = new ExpandValues { Inputs = new Dictionary<string, string> { ["値"] = "A<&>\r\nB" } };
        var output = item.RenderRich(Now, values)!;
        Assert.Equal("<p><b>前</b></p><p>" + Mention + " 12/18 A&lt;&amp;&gt;<br>B情報</p><i>後</i>",
            Fragment(output.Payload));
        Assert.Equal("前\r\n@田中 12/18 A<&>\r\nB情報\r\n後", output.Text);
        Assert.Equal(item.Snapshot![Custom], output.Payload[Custom]);
        item.RichIndex = 2;
        item.IsRichLinePlain = false;
        Assert.Equal(body.Replace("本日", "12/18 A&lt;&amp;&gt;<br>B"), Fragment(item.RenderRich(Now, values)!.Payload));
        Assert.Null(item.PlainRichLines);
    }

    [Fact]
    public void PlainLineSplitsSharedTagsAndSurvivesReload()
    {
        const string original = "<b><i>前<br>中<br>後</i></b>";
        var item = Make(original, "前\r\n中\r\n後");
        Assert.True(item.BeginRichEdit());
        item.RichIndex = 1;
        item.IsRichLinePlain = true;
        string path = Path.GetTempFileName();
        try
        {
            SettingsStore.Save(new AppSettings { Items = [item] }, path);
            var loaded = SettingsStore.Load(path).Items.Single();
            Assert.False(loaded.IsRichLinePlain);
            loaded.RichIndex = 1;
            Assert.True(loaded.IsRichLinePlain);
            Assert.Equal("<b><i>前<br></i></b>中<b><i><br>後</i></b>",
                Fragment(loaded.RenderRich(Now, new())!.Payload));
            var copy = loaded.Clone();
            copy.RichIndex = 1;
            copy.IsRichLinePlain = false;
            Assert.True(loaded.IsRichLinePlain);
            Assert.Same(copy.Snapshot, copy.RenderRich(Now, new())!.Payload);
            loaded.ResetRichEdit();
            Assert.Null(loaded.PlainRichLines);
            Assert.Equal(original, Fragment(loaded.Snapshot!));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void AppendedTextHasItsOwnPlainOptionWithinStyledParagraph()
    {
        var item = Make("<p style='color:red'>" + Mention + "<b>本文</b></p>", "@田中本文");
        Assert.True(item.BeginRichEdit());
        item.RichIndex = 1;
        item.EditorText = "\r\n{seq}";
        item.IsRichLinePlain = true;
        item.RichIndex = 0;
        Assert.False(item.IsRichLinePlain);
        var output = item.RenderRich(Now, new())!;
        string fragment = Fragment(output.Payload);
        Assert.StartsWith("<p style='color:red'>" + Mention + "<b>本文</b><span", fragment);
        Assert.Contains("color:initial", fragment);
        Assert.EndsWith("<br>1</span></p>", fragment);
        Assert.Equal("@田中本文\r\n1", output.Text);
    }

    [Fact]
    public void ExpandKeepsMetadataAndEscapesEditedTextOnce()
    {
        var item = Make(Mention + "&nbsp;<b>本日</b><br>内容", "@田中 本日\r\n内容");
        Assert.True(item.BeginRichEdit());
        Assert.Equal("田中", item.ProtectedText);
        Assert.Equal("本日", item.EditorText);
        item.EditorText = "{date:yyyyMMdd} #{seq}";
        item.RichIndex = 1;
        item.EditorText = "{clip} {input:本文}";
        Assert.True(item.UsesInputs);
        Assert.True(item.UsesSequence);
        var result = item.RenderRich(Now, new ExpandValues
        {
            Clipboard = () => "A & B",
            Inputs = new Dictionary<string, string> { ["本文"] = "<タグ>\r\n完了😀" }
        });
        Assert.NotNull(result);
        Assert.Equal("@田中 20261218 #1\r\nA & B <タグ>\r\n完了😀", result.Text);
        Assert.Equal(result.Text + "\0", Encoding.Unicode.GetString(result.Payload["UnicodeText"]));
        Assert.Equal(Mention + "&nbsp;<b>20261218 #1</b><br>A &amp; B &lt;タグ&gt;<br>完了😀", Fragment(result.Payload));
        Assert.Equal(item.Snapshot![Custom], result.Payload[Custom]);
        Assert.Contains("本日", Fragment(item.Snapshot));
    }

    [Fact]
    public void MentionOnlyCanAppendAndPaletteUsesSameGuid()
    {
        var item = Make(Mention, "@田中");
        Assert.True(item.BeginRichEdit());
        Assert.Single(item.RichLabels);
        item.EditorText = " {guid}";
        var catalog = new PaletteCatalog(new(), ForegroundApp.Unknown, "", Now);
        var result = catalog.Preview(new("msg", "報告", Item: item));
        Assert.True(result.CanExecute);
        Assert.NotNull(result.Payload);
        Assert.True(Guid.TryParse(result.Text[4..], out _));
        Assert.Equal(Mention + result.Text[3..], Fragment(result.Payload));
    }

    [Fact]
    public void SaveLoadCloneAndResetKeepOriginalAndIndependentEdits()
    {
        var item = Make("<i>{seq}</i>", "{seq}");
        Assert.True(item.BeginRichEdit());
        Assert.False(item.UsesSequence);
        Assert.Same(item.Snapshot, item.RenderRich(Now, new())!.Payload);
        item.EditorText += " {choice:敬称:様|御中}";
        string path = Path.GetTempFileName();
        try
        {
            SettingsStore.Save(new AppSettings { Items = [item.Clone()] }, path);
            var loaded = SettingsStore.Load(path).Items.Single();
            Assert.True(loaded.IsRichTemplate);
            Assert.True(loaded.UsesChoices);
            var result = loaded.RenderRich(Now, new() { Choices = new Dictionary<string, string> { ["敬称"] = "御中" } });
            Assert.Equal("<i>{seq} 御中</i>", Fragment(result!.Payload));
            var copy = loaded.Clone();
            copy.EditorText = "別の内容";
            Assert.NotEqual(copy.EditorText, loaded.EditorText);
            loaded.ResetRichEdit();
            Assert.True(loaded.ShowOriginal);
            Assert.False(loaded.UsesChoices);
            Assert.Equal("<i>{seq}</i>", Fragment(loaded.Snapshot!));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MultipleMentionsStayLockedInsideParagraphEvenWhenAtSignsDiffer()
    {
        string mentions = Mention + " <span class='mention'>@佐藤</span>";
        var item = Make("<p>" + mentions + "</p>", "@田中 佐藤");
        Assert.True(item.BeginRichEdit());
        Assert.Single(item.RichLabels);
        item.EditorText = " {date:MM/dd}";
        var result = item.RenderRich(Now, new());
        Assert.Equal("@田中 佐藤 12/18", result!.Text);
        Assert.Equal("<p>" + mentions + " 12/18</p>", Fragment(result.Payload));
    }

    [Fact]
    public void MismatchedTextAllowsOnlyAppending()
    {
        var item = Make("<div><b>別表記</b></div>", "表示名");
        Assert.True(item.BeginRichEdit());
        Assert.Single(item.RichLabels);
        item.EditorText = "\r\n連絡";
        var result = item.RenderRich(Now, new());
        Assert.Equal("表示名\r\n連絡", result!.Text);
        Assert.Equal("<div><b>別表記</b><br>連絡</div>", Fragment(result.Payload));
    }

    [Fact]
    public void ChromiumHeaderRetainsSourceAndUpdatesSelectionByByteCount()
    {
        const string header = "Version:1.0\r\nStartHTML:{0:D10}\r\nEndHTML:{1:D10}\r\n"
            + "StartFragment:{2:D10}\r\nEndFragment:{3:D10}\r\nStartSelection:{2:D10}\r\n"
            + "EndSelection:{3:D10}\r\nSourceURL:https://example.com/teams\r\n";
        const string before = "<html><body><!--StartFragment-->";
        const string after = "<!--EndFragment--></body></html>";
        const string body = "<p>予定</p>";
        int start = string.Format(header, 0, 0, 0, 0).Length;
        int from = start + before.Length;
        int to = from + Encoding.UTF8.GetByteCount(body);
        var item = Make(body, "予定");
        item.Snapshot!["HTML Format"] = Encoding.UTF8.GetBytes(
            string.Format(header, start, to + after.Length, from, to) + before + body + after + "\0");
        Assert.True(item.BeginRichEdit());
        item.EditorText = "明日の予定😀";
        var result = item.RenderRich(Now, new());
        Assert.NotNull(result);
        const string expected = "<p>明日の予定😀</p>";
        Assert.Equal(expected, Fragment(result.Payload));
        to = from + Encoding.UTF8.GetByteCount(expected);
        Assert.Equal(string.Format(header, start, to + after.Length, from, to) + before + expected + after + "\0",
            Encoding.UTF8.GetString(result.Payload["HTML Format"]));
    }

    [Fact]
    public void InvalidOrUnsupportedFormatsNeverDiscardSnapshot()
    {
        var item = Make("<script>alert()</script>", "alert()");
        Assert.False(item.BeginRichEdit());
        item.Snapshot = Make("テスト", "テスト").Snapshot;
        item.Snapshot!["Rich Text Format"] = [1];
        Assert.False(item.BeginRichEdit());
        item.Snapshot.Remove("Rich Text Format");
        item.Snapshot["HTML Format"] = [0xff, 0];
        Assert.False(item.BeginRichEdit());
        Assert.True(item.ShowOriginal);
        Assert.Equal(3, item.Snapshot.Count);
    }
}
