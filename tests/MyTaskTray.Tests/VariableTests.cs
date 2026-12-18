using System.IO;
using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public class VariableTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("a:b")]
    [InlineData("a|b")]
    [InlineData("{a}")]
    [InlineData("a\nb")]
    public void InvalidNames(string name) => Assert.False(TemporaryMemory.ValidName(name));

    [Fact]
    public void IsolatedStoresAndEscapedValues()
    {
        var memory = new TemporaryMemory(() => DateTimeOffset.Now);
        memory.Put(" Id ", "{seq}", MemoryDuration.Session);
        ClipItem item = new() { Text = "{memory:ID}/{var:id}/{{memory:id}}" };
        var settings = new AppSettings();
        settings.FixedVariables["ID"] = "部署";
        Assert.Null(VariableValues.Read(item, settings.FixedVariables, memory));
        Assert.Equal("{memory:ID}/{var:id}/{memory:id}", TemplateEngine.Expand(item.Text, DateTime.Now, 8, new()));
        item.UseVariables = true;
        var read = VariableValues.Read(item, settings.FixedVariables, memory)!;
        Assert.Empty(read.Missing);
        Assert.Equal("{seq}/部署/{memory:id}", TemplateEngine.Expand(item.Text, DateTime.Now, 8, new() { Variables = read.Resolved }));
        memory.Remove();
        Assert.Equal(["memory:ID"], VariableValues.Read(item, settings.FixedVariables, memory)!.Missing);
        memory.Put("id", "", MemoryDuration.Session);
        Assert.Empty(VariableValues.Read(item, settings.FixedVariables, memory)!.Missing);
    }

    [Fact]
    public void RenameDoesNotExtendExpiry()
    {
        var now = DateTimeOffset.Now;
        var memory = new TemporaryMemory(() => now);
        memory.Put("a", "123", MemoryDuration.TenMinutes);
        now = now.AddMinutes(9);
        Assert.True(memory.Update("a", "b", "456"));
        Assert.Equal("456", memory.Snapshot()["B"].Text);
        now = now.AddMinutes(1);
        Assert.False(memory.Update("b", "c", "789"));
        Assert.Empty(memory.Snapshot());
    }

    [Fact]
    public void ClockChecksBoundaryAndSleep()
    {
        var now = new DateTimeOffset(DateTime.Today.AddHours(12));
        var memory = new TemporaryMemory(() => now);
        memory.Put("a", "x", MemoryDuration.TenMinutes);
        memory.Put("b", "y", MemoryDuration.Hour);
        memory.Put("c", "z", MemoryDuration.Today);
        memory.Put("d", "", MemoryDuration.Session);
        now = now.AddMinutes(10).AddSeconds(-1);
        Assert.Equal(4, memory.Snapshot().Count);
        now = now.AddSeconds(1);
        Assert.False(memory.Snapshot().ContainsKey("a"));
        now = now.AddMinutes(50);
        Assert.False(memory.Snapshot().ContainsKey("b"));
        Assert.True(memory.Snapshot().ContainsKey("c"));
        now = new DateTimeOffset(DateTime.Today.AddDays(1));
        Assert.Equal("d", Assert.Single(memory.Snapshot()).Key);
        now = now.AddDays(10);
        Assert.Single(memory.Snapshot());
    }

    [Fact]
    public void RenameOnlyRealReferences()
    {
        const string text = "{{var:部署}} {var:部署} {memory:部署} {calc:{var:部署}}";
        Assert.Equal(["var:部署", "memory:部署"], TemplateEngine.VariableKeys(text));
        Assert.Equal("{{var:部署}} {var:所属} {memory:部署} {calc:{var:所属}}",
            TemplateEngine.RenameVariable(text, "var:部署", "var:所属"));
        Assert.Empty(TemplateEngine.VariableKeys("{{memory:id}}"));
    }

    [Fact]
    public void FixedValuesSurviveAndTemporaryValuesStayPrivate()
    {
        string path = Path.GetTempFileName();
        try
        {
            var memory = new TemporaryMemory(() => DateTimeOffset.Now);
            memory.Put("temp", "一時値123", MemoryDuration.Session);
            var item = new ClipItem { UseVariables = true, Text = "{memory:temp}/{var:DEP}", Id = "a" };
            AppSettings settings = new() { Items = [item], MemoryHotKey = "Ctrl+Alt+M" };
            settings.FixedVariables["dep"] = "営業";
            var copy = settings.Clone();
            settings.FixedVariables.Clear();
            Assert.Equal("一時値123", VariableValues.Read(item, copy.FixedVariables, memory)!.Resolved["memory:temp"]);
            SettingsStore.Save(copy, path);
            Assert.DoesNotContain("一時値123", File.ReadAllText(path));
            var loaded = SettingsStore.Load(path);
            Assert.True(loaded.Items[0].UseVariables);
            Assert.Equal("営業", loaded.FixedVariables["DEP"]);
            Assert.Equal("Ctrl+Alt+M", loaded.MemoryHotKey);
            Assert.Equal(["memory:temp"], VariableValues.Read(loaded.Items[0], loaded.FixedVariables,
                new TemporaryMemory(() => DateTimeOffset.Now))!.Missing);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void MissingVariablesAndHtmlEscaping()
    {
        AppSettings settings = new();
        settings.FixedVariables["a"] = "<b>";
        var item = new ClipItem { Text = "{var:a}{memory:未登録}{memory:未登録}", UseVariables = true, Format = ClipFormat.Html };
        var catalog = new PaletteCatalog(settings, ForegroundApp.Unknown, "", DateTime.Now);
        PaletteEntry entry = new("item:a", "a", Item: item);
        Assert.True(catalog.Preview(entry).NeedsInput);
        var values = catalog.Variables(item)!;
        Assert.Single(values.Missing);
        values.Resolved["memory:未登録"] = "&";
        values.Missing.Clear();
        Assert.Equal("&lt;b&gt;&amp;&amp;", catalog.Preview(entry, variables: values).Text);
        Assert.True(catalog.Preview(entry).NeedsInput);
    }

    [Fact]
    public void TriggerValidationIsOptIn()
    {
        ClipItem item = new() { ExpansionTrigger = ";x", Text = "{var:name}" };
        Assert.True(TextExpansionMatcher.TryValidate([item], out _, out _));
        item.UseVariables = true;
        Assert.False(TextExpansionMatcher.TryValidate([item], out _, out _));
        item.Text = "{{var:name}}";
        Assert.True(TextExpansionMatcher.TryValidate([item], out _, out _));
    }
}
