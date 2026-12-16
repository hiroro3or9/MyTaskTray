using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public class FormTests
{
    [Theory]
    [InlineData("{ask:名前|山田}", "田中", "田中")]
    [InlineData("{multiline:備考}", "改行\nあり", "改行\nあり")]
    [InlineData("{number:金額}", "－１００．５０", "-100.5")]
    [InlineData("{calendar:日付}", "2024/02/29", "2024/02/29")]
    [InlineData("{timepicker:時間}", "９：００", "09:00")]
    [InlineData(@"{select:場所|A\|B|C}", "A|B", "A|B")]
    [InlineData("{check:添付|確認}", "0", "")]
    [InlineData("{check:添付|確認}", "1", "確認")]
    public void Normalize(string text, string input, string expected)
        => Assert.Equal(expected, Assert.Single(TemplateEngine.FormFields(text)).Normalize(input, false));

    [Theory]
    [InlineData("{ask:x}", "a\nb")]
    [InlineData("{ask:x}", "   ")]
    [InlineData("{calendar:x}", "2025/02/29")]
    [InlineData("{timepicker:x}", "24:00")]
    [InlineData("{number:x}", "1,000")]
    [InlineData("{select:x|a|b}", "c")]
    public void Invalid(string text, string input)
    {
        var field = Assert.Single(TemplateEngine.FormFields(text));
        Assert.Throws<FormatException>(() => field.Normalize(input, false));
        Assert.Equal("", field.Normalize("", true));
    }

    [Theory]
    [InlineData("{ask:a}{number:A}")]
    [InlineData("{ask:a|1}{ask:a|2}")]
    [InlineData("{select:場所|a}")]
    [InlineData("{select:場所|a|}")]
    [InlineData("{check:添付}")]
    public void RejectInvalidDefinitions(string text)
        => Assert.Throws<FormatException>(() => TemplateEngine.FormFields(text));

    [Fact]
    public void DeduplicateAndComputeOnlyWhenEnabled()
    {
        ClipItem item = new() { Text = "{ask:x}/{ask:X}/{ask:x}/{calc:{number:金額}*1.1}/{{ask:x}}" };
        var entry = new PaletteEntry("item:1", "計算", Item: item);
        var catalog = new PaletteCatalog(new(), ForegroundApp.Unknown, "", DateTime.Now);
        Assert.False(catalog.Preview(entry).NeedsInput);
        item.UseForms = true;
        Assert.True(catalog.Preview(entry).NeedsInput);
        Assert.Equal(["x", "金額"], TemplateEngine.FormFields(item.Text).Select(f => f.Name));
        var fields = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) { ["x"] = "{seq}", ["金額"] = "100" };
        Assert.Equal("{seq}/{seq}/{seq}/110/{ask:x}", catalog.Preview(entry, fields: fields).Text);
        item.Text = "{calc:{number:金額}/0}";
        Assert.False(catalog.Preview(entry, fields: fields).CanExecute);
    }

    [Fact]
    public void UnselectedBranchesDoNotRequireInput()
    {
        var text = TemplateEngine.ActiveFormText("{choice:種類:{ask:件名}|{ask:場所}} {var:部署}",
            new Dictionary<string,string[]> { ["種類"] = ["{ask:場所}"] });
        Assert.Equal("場所", Assert.Single(TemplateEngine.FormFields(text)).Name);
        Assert.Equal("var:部署", Assert.Single(TemplateEngine.VariableKeys(text)));
    }

    [Fact]
    public void FormSettingsRoundTripAndHotKeyConflict()
    {
        var path = System.IO.Path.GetTempFileName();
        try
        {
            AppSettings settings = new() { FormHotKey = "Ctrl+Alt+F", Items = [new()
            {
                Id = "form-a", UseForms = true, OptionalFields = ["Name"], RememberFields = ["Name"], Text = "{ask:Name}"
            }] };
            SettingsStore.Save(settings.Clone(), path);
            var restored = SettingsStore.Load(path);
            Assert.True(restored.Items[0].UseForms);
            Assert.Contains("name", restored.Items[0].OptionalFields, StringComparer.OrdinalIgnoreCase);
            Assert.Contains("name", restored.Items[0].RememberFields, StringComparer.OrdinalIgnoreCase);
            Assert.Null(WorkflowKeys.Validate(restored));
            restored.PaletteHotKey = restored.FormHotKey;
            Assert.NotNull(WorkflowKeys.Validate(restored));
        }
        finally { System.IO.File.Delete(path); }
    }

    [Fact]
    public void HistoryRequiresExplicitCommitAndMatchingDefinition()
    {
        ClipItem item = new() { Id = "form", UseForms = true, Text = "{ask:名前|山田}", RememberFields = ["名前"] };
        var field = TemplateEngine.FormFields(item.Text).Single();
        Assert.Equal("山田", FormHistory.Initial(item, field));
        FormHistory.Commit(item, new Dictionary<string, string> { ["名前"] = "田中" });
        Assert.Equal("田中", FormHistory.Initial(item, field));
        Assert.DoesNotContain("田中", System.Text.Json.JsonSerializer.Serialize(item.Clone()));
        item.Text = "{ask:名前|佐藤}";
        FormHistory.Prune([item]);
        Assert.Equal("山田", FormHistory.Initial(item, field));
        Assert.Equal("佐藤", FormHistory.Initial(item, TemplateEngine.FormFields(item.Text).Single()));
        FormHistory.Prune([]);
    }
}
