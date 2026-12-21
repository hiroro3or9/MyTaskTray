using System.Text.Json;
using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public class SequenceRangeTests
{
    [Theory]
    [InlineData(1, 2, 6, 3, 5)]
    [InlineData(5, -2, -1, 4, -1)]
    [InlineData(8, -1, 8, 1, 8)]
    [InlineData(0, 0, 999, 1000, 999)]
    [InlineData(int.MaxValue, int.MinValue, int.MinValue, 2, -1)]
    public void RangeIncludesOnlyReachableNumbers(int start, int step, int end, int count, int last)
    {
        var range = SequenceRange.Create(start, step, end);
        Assert.Equal(count, range.Count);
        Assert.Equal(last, range.Last);
    }

    [Theory]
    [InlineData(1, -1, 2)]
    [InlineData(2, 1, 1)]
    [InlineData(0, 1, 1000)]
    [InlineData(int.MinValue, 1, int.MaxValue)]
    public void InvalidRangeFailsBeforeExpansion(int start, int step, int end)
        => Assert.Throws<FormatException>(() => SequenceRange.Create(start, step, end));

    [Fact]
    public void ExpansionDoesNotCommitUnsentNumbers()
    {
        var item = new ClipItem { Text = "{clip}-{seq:000}/{calc:{seq}*2}", SequenceStep = 2 };
        var catalog = new PaletteCatalog(new(), ForegroundApp.Unknown, "A", DateTime.Now);
        PaletteEntry entry = new("i", "", Item: item);
        Assert.Null(catalog.Preview(entry).ExpandSequence);
        item.AskSequenceRange = true;
        Assert.True(JsonSerializer.Deserialize<ClipItem>(JsonSerializer.Serialize(item.Clone()))!.AskSequenceRange);
        var range = SequenceRange.Create(item.SequenceValue, item.SequenceStep, 6);
        var list = range.Expand(catalog.Preview(entry).ExpandSequence!);
        Assert.Equal(["A-001/2", "A-003/6", "A-005/10"], list.Items.Select(i => i.Value));
        Assert.Equal(1, item.SequenceValue);
        var batch = item.Clone();
        batch.AdvanceSequence(range.Count);
        Assert.Equal(7, batch.SequenceValue);
        item.AdvanceSequence();
        Assert.Equal(3, item.SequenceValue);
    }

    [Fact]
    public void OverflowResetsAndLargeOutputsAreRejected()
    {
        var item = new ClipItem { SequenceValue = int.MaxValue - 1 };
        Assert.True(item.AdvanceSequence(2));
        Assert.Equal(1, item.SequenceValue);
        Assert.Throws<FormatException>(() => SequenceRange.Create(1, 1, 2).Expand(_ => new string('a', 500001)));
    }
}
