using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public class ExampleRuleTests
{
    [Fact]
    public void UrlToIssuePersistsAsExistingSmartAction()
    {
        var rules = ExampleRules.Find([new("https://example.com/issues/4329","#4329"),
            new("https://example.com/issues/87","#87")], default);
        var item = rules.First(r => r.Label.StartsWith("URL 末尾")).Create();
        var json = System.Text.Json.JsonSerializer.Serialize(item);
        Assert.DoesNotContain("example.com", json);
        var restored = System.Text.Json.JsonSerializer.Deserialize<Models.ClipItem>(json)!;
        Assert.Equal("#12", RuleCandidate.Apply(restored, "https://other.org/12"));
        Assert.Null(RuleCandidate.Apply(restored, "https://other.org/12?a"));
    }

    [Theory]
    [InlineData("abc", "ABC", "xy", "XY")]
    [InlineData("2026/01/05", "2026-01-05", "2025/11/20", "2025-11-20")]
    [InlineData(@"C:\work\report.txt", "report.txt", @"D:\docs\file.csv", "file.csv")]
    [InlineData("A12/B34","34","C2/D123","123")]
    [InlineData("abc", "{seq}abc", "def", "{seq}def")]
    [InlineData("a-b-c","a/b/c","d-e-f","d/e/f")]
    public void AllExamplesMustMatch(string a, string b, string c, string d)
    {
        var rules = ExampleRules.Find([new(a,b),new(c,d)],default);
        Assert.NotEmpty(rules);
        foreach (var rule in rules)
        {
            var item = rule.Create();
            Assert.Equal(b, RuleCandidate.Apply(item, a));
            Assert.Equal(d, RuleCandidate.Apply(item, c));
        }
    }

    [Fact]
    public void RejectConflictsInvalidSizesAndCancellation()
    {
        Assert.Throws<FormatException>(() => ExampleRules.Find([new("a","b"),new("a","c")], default));
        Assert.Throws<FormatException>(() => ExampleRules.Find([new("","x")], default));
        Assert.Throws<FormatException>(() => ExampleRules.Find([new(new string('x',4097),"a")], default));
        Assert.Throws<FormatException>(() => ExampleRules.Find(Enumerable.Repeat(new RuleExample("a","b"),21).ToArray(),default));
        Assert.Throws<OperationCanceledException>(() => ExampleRules.Find([new("abc","ABC")], new(true)));
        Assert.Empty(ExampleRules.Find([new("ABC","xyz"),new("def","xyz")],default));
    }
}
