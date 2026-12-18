using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public class WorkSetTests
{
    private static WorkResult Run(WorkSetEngine engine, string text = "") =>
        engine.Render(text, ["a","b"], ForegroundApp.Unknown, DateTime.Today,
            new Dictionary<string,string> { ["件名"] = "保存不可" }, new Dictionary<string,string>(),
            new Dictionary<string,string>());

    [Fact]
    public void SharedFieldsProduceThreeOutputsWithoutMutatingSource()
    {
        WorkSet set = new() { Steps = [
            new() { Kind = WorkStepKind.Clipboard },
            new() { Kind = WorkStepKind.Template, Argument = "【障害】{ask:件名}" },
            new() { Kind = WorkStepKind.Template, Argument = "{clip}" },
            new() { Kind = WorkStepKind.Template, Argument = "報告　{ask:件名} {clip}" },
            new() { Kind = WorkStepKind.Paste }
        ] };
        WorkSetEngine engine = new(set, new());
        Assert.Single(TemplateEngine.FormFields(engine.Validate().Text));
        Assert.Equal(["【障害】保存不可","URL","報告　保存不可 URL"], Run(engine,"URL").Values.Items.Select(v => v.Value));
        var copy = set.Copy(true);
        Assert.NotEqual(copy.Id, set.Id);
        Assert.NotEqual(copy.Steps[0].Id, set.Steps[0].Id);
    }

    [Fact]
    public void SplitTrimTransformDeduplicateAndJoin()
    {
        WorkSet set = new() { Steps = [
            new() { Kind = WorkStepKind.Clipboard },
            new() { Kind = WorkStepKind.Split, Argument = "改行" },
            new() { Kind = WorkStepKind.Transform, Reference = "upper" },
            new() { Kind = WorkStepKind.Join, Argument = "、", Trim = true, Unique = true },
            new() { Kind = WorkStepKind.Copy, FromWork = true }
        ] };
        Assert.Equal("A、B", Run(new(set,new()), " a \nA\n b").Values.Items.Single().Value);
        set.Steps.RemoveAt(3);
        Assert.Throws<FormatException>(() => Run(new(set,new()), "a\nb"));
    }

    [Fact]
    public void PreviewReservesButNeverAdvancesSequencesAndReferencesById()
    {
        ClipItem item = new() { Id = "item", Name = "名前", Text = "#{seq}", SequenceValue = 7 };
        AppSettings settings = new() { Items = [item] };
        WorkSet set = new() { Steps = [
            new() { Kind = WorkStepKind.Item, Reference = item.Id },
            new() { Kind = WorkStepKind.Item, Reference = item.Id },
            new() { Kind = WorkStepKind.Paste }
        ] };
        item.Name = "改名";
        var result = Run(new(set, settings));
        Assert.Equal(["#7","#8"], result.Values.Items.Select(v => v.Value));
        Assert.Equal(["item","item"], result.SequenceIds);
        Assert.Equal(7, item.SequenceValue);
        item.Id = "another";
        Assert.Throws<FormatException>(() => Run(new(set,settings)));
    }

    [Fact]
    public void InvalidOrderAndDuplicateFinalAreRejected()
    {
        WorkSet set = new() { Steps = [new() { Kind = WorkStepKind.Append },new() { Kind = WorkStepKind.Paste }] };
        Assert.Throws<FormatException>(() => Run(new(set,new())));
        set.Steps.Insert(0, new() { Kind = WorkStepKind.Collect });
        Assert.Equal(["a","b"], Run(new(set,new())).Values.Items.Select(v => v.Value));
        set.Steps.Add(new() { Kind = WorkStepKind.Copy });
        Assert.Throws<FormatException>(() => Run(new(set,new())));
    }

    [Fact]
    public void SettingsAndPaletteUseStableId()
    {
        string path = System.IO.Path.GetTempFileName();
        try
        {
            WorkSet set = new() { Steps = [new() { Kind = WorkStepKind.Template, Argument = "本文" },
                new() { Kind = WorkStepKind.Memory, Argument = "案件" }] };
            AppSettings settings = new() { WorkSets = [set] };
            SettingsStore.Save(settings.Clone(), path);
            var loaded = SettingsStore.Load(path);
            Assert.Equal(set.Id, loaded.WorkSets.Single().Id);
            var catalog = new PaletteCatalog(loaded, ForegroundApp.Unknown, "", DateTime.Now);
            var entry = Assert.Single(catalog.Entries(new([],[]), true));
            Assert.Equal("set:" + set.Id, entry.Id);
            Assert.True(entry.Launch);
            Assert.True(catalog.Preview(entry).CanExecute);
            loaded.ActionStates[TrayActionIds.WorkSets] = false;
            Assert.Empty(catalog.Entries(new([],[])));
        }
        finally { System.IO.File.Delete(path); }
    }
}
