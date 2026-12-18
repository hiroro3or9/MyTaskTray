using System.IO;
using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public sealed class SelectionTests
{
    [Theory]
    [InlineData("snake", "Hello World", "hello_world")]
    [InlineData("camel", "XML_http-client", "xmlHttpClient")]
    [InlineData("pascal", "helloWorld", "HelloWorld")]
    [InlineData("kebab", "HTTPServer ID", "http-server-id")]
    [InlineData("wide", "ｶﾞﾊﾟ", "ガパ")]
    [InlineData("narrow", "ガパ", "ｶﾞﾊﾟ")]
    [InlineData("wide", "① Ａｶﾞ㍍", "①　Ａガ㍍")]
    [InlineData("narrow", "①　Ａガ㍍", "① Aｶﾞ㍍")]
    [InlineData("hira", "abcｶﾞパ", "abcがぱ")]
    [InlineData("kata", "ぱんｶﾞ", "パンガ")]
    [InlineData("unique", "A\r\nB\r\nA\r\n", "A\r\nB\r\n")]
    [InlineData("asc", "b\ra", "a\rb")]
    [InlineData("desc", "a\nb\n", "b\na\n")]
    [InlineData("blank", "a\n  \nb", "a\nb")]
    [InlineData("number", "a\r\nb\n", "1. a\r\n2. b\n")]
    [InlineData("compress", "a  b\r\nc\t\tD", "a b\r\nc D")]
    [InlineData("spaces", "a　 b\rc", "abc")]
    [InlineData("trim", " {seq} ", "{seq}")]
    [InlineData("bold", "a\nb", "**a\nb**")]
    public void BuiltIn(string id, string source, string expected)
    {
        var candidate = SelectionTransforms.Apply(new(id, id), source);
        Assert.True(candidate.Available, candidate.Error);
        Assert.Equal(expected, candidate.Text);
    }

    [Fact]
    public void RuleValidationAndEmptyOutputs()
    {
        SelectionRule rule = new("user-1", "番号", true, @"B(\d+)", "A$1", true);
        Assert.Equal("A42", SelectionTransforms.Apply(rule, "B42").Text);
        Assert.Equal("$1", SelectionTransforms.Apply(rule with { Regex = false, Search = ".", Replacement = "$1" }, ".").Text);
        Assert.False(SelectionTransforms.Apply(rule with { Search = "[" }, "x").Available);
        Assert.False(SelectionTransforms.Apply(rule with { Search = "" }, "x").Available);
        Assert.False(SelectionTransforms.Apply(rule with { Replacement = "" }, "B42").Available);
        Assert.False(SelectionTransforms.Apply(new("trim", ""), "  ").Available);
        Assert.False(SelectionTransforms.Apply(rule with { Search = "x", Replacement = new string('a', 1024) },
            new string('x', 1000)).Available);
    }

    [Fact]
    public void SmartActionsUseSelectionAndDoNotAdvanceCounters()
    {
        ClipItem item = new() { Name = "選択", Text = "【{clip}】", ClipboardCondition = ClipboardMatchKind.HasText };
        ClipItem seq = new() { Name = "連番", Text = "{seq}", ClipboardCondition = ClipboardMatchKind.HasText, SequenceValue = 9 };
        AppSettings settings = new() { Items = [item, seq], SelectionRules = [new("lower", "小文字", false)] };
        var candidates = SelectionTransforms.Candidates(settings, new("test.exe", "test"), "{date}", DateTime.Now, default).ToList();
        Assert.DoesNotContain(candidates, c => c.Name == "小文字");
        Assert.Equal("【{date}】", candidates.Single(c => c.Name == "項目　選択").Text);
        Assert.False(candidates.Single(c => c.Name == "項目　連番").Available);
        Assert.Equal(9, seq.SequenceValue);
        using CancellationTokenSource cancel = new();
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() =>
            SelectionTransforms.Candidates(settings, ForegroundApp.Unknown, "a", DateTime.Now, cancel.Token).ToList());
    }

    [Fact]
    public void DifferentRangeOrControlWithSameTextCannotBeReplaced()
    {
        Assert.True(SelectionTarget.SameSelection([1, 2], [1, 2], "x", "x", true));
        Assert.False(SelectionTarget.SameSelection([1], [1], "x", "x", false));
        Assert.False(SelectionTarget.SameSelection([1], [2], "x", "x", true));
        Assert.False(SelectionTarget.SameSelection([1], [1], "x", "y", true));
        Assert.False(SelectionTarget.SameSelection([], [], "x", "x", true));
    }

    [Fact]
    public void VerifyClipboardOriginAndChange()
    {
        Assert.True(SelectionTarget.ValidCopy(7, 9, 11, 11, "a\nb", "a\r\nb"));
        Assert.False(SelectionTarget.ValidCopy(7, 7, 11, 11, "a", "a"));
        Assert.False(SelectionTarget.ValidCopy(7, 9, 11, 12, "a", "a"));
        Assert.False(SelectionTarget.ValidCopy(7, 9, 11, 11, "a", "b"));
        Assert.False(SelectionTarget.ValidCopy(7, 9, 11, 11, "a", null));
        Assert.False(SelectionTarget.ValidCopy(7, 0, 11, 11, "a", "a"));
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 0)]
    [InlineData(true, false, 0)]
    public void CancellationRestoresOnlyConfirmedCopy(bool keep, bool interrupted, int expected)
    {
        int writes = 0;
        uint number = 2;
        bool Write(Dictionary<string, byte[]> data, IntPtr owner, uint? previous, out uint written)
        {
            Assert.Equal(2u, previous);
            writes++;
            written = ++number;
            return true;
        }
        WorkflowClipboard clipboard = new(1, [], () => number, Write);
        clipboard.AdoptSelection(2);
        if (keep) clipboard.KeepResult();
        if (interrupted) number++;
        SelectionSession session = new(1) { Clipboard = clipboard };
        var token = session.Token;
        session.Dispose();
        session.Dispose();
        Assert.True(token.IsCancellationRequested);
        Assert.Equal(expected, writes);
    }

    [Fact]
    public void RuleOrderVisibilityAndKeysRoundTrip()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string file = Path.Combine(folder.FullName, "settings.json");
            File.WriteAllText(file, "{\"Version\":4}");
            AppSettings settings = SettingsStore.Load(file);
            Assert.True(settings.RestoreSelectionClipboard);
            Assert.Empty(settings.SelectionHotKey);
            settings.RestoreSelectionClipboard = false;
            settings.SelectionHotKey = "Ctrl+Alt+T";
            settings.SelectionRules = [new("user-1", "置換", true, "x", "y"), new("wide", "全角", false)];
            SettingsStore.Save(settings.Clone(), file);
            var result = SettingsStore.Load(file);
            Assert.Equal(settings.SelectionRules, result.SelectionRules);
            Assert.False(result.RestoreSelectionClipboard);
            Assert.Equal("Ctrl+Alt+T", result.SelectionHotKey);
            result.JoinHotKey = "Ctrl+Alt+T";
            Assert.NotNull(WorkflowKeys.Validate(result));
            var rules = SelectionTransforms.Normalize(result.SelectionRules);
            Assert.Equal("user-1", rules[0].Id);
            Assert.False(rules[1].Visible);
            Assert.Single(rules, r => r.Id == "wide");
        }
        finally { folder.Delete(true); }
    }
}
