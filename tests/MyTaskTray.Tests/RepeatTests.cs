using MyTaskTray.Models;
using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public class RepeatTests
{
    private static readonly DateTimeOffset Noon = new(DateTime.Today.AddHours(12));

    [Fact]
    public void FifthAtBoundaryNotifiesOnlyOnce()
    {
        using var counter = new RepeatCounter();
        for (uint i = 1; i <= 4; i++) Assert.Null(counter.Observe(i, "本文", Noon));
        Assert.Null(counter.Observe(4, "本文", Noon));
        var hash = counter.Observe(5, "本文", Noon.AddMinutes(30));
        Assert.NotNull(hash);
        Assert.True(counter.Matches(hash, "本文"));
        Assert.False(counter.Matches(hash, "本文 "));
        for (uint i = 6; i < 15; i++) Assert.Null(counter.Observe(i, "本文", Noon.AddHours(2)));
        counter.Expire(Noon.AddDays(1));
        Assert.False(counter.Matches(hash, "本文"));
        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public void ExpiredEventsAndDifferentTextDoNotCombine()
    {
        using var counter = new RepeatCounter();
        Assert.Null(counter.Observe(0, "A", Noon));
        Assert.Null(counter.Observe(1, " ", Noon));
        Assert.Null(counter.Observe(2, new string('x', WorkflowList.MaxLength + 1), Noon));
        Assert.Equal(0, counter.Count);
        Assert.Null(counter.Observe(3, "A", Noon));
        var later = Noon.AddMinutes(30).AddTicks(1);
        for (uint i = 4; i < 8; i++) Assert.Null(counter.Observe(i, "A", later));
        Assert.Null(counter.Observe(8, "a", later));
        Assert.Null(counter.Observe(9, "A\n", later));
        Assert.Equal(3, counter.Count);
        var hash = counter.Observe(10, "A", later);
        Assert.NotNull(hash);
        counter.Dispose();
        Assert.False(counter.Matches(hash, "A"));
        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public void BoundedAndIndependentAcrossRuns()
    {
        using var first = new RepeatCounter();
        using var second = new RepeatCounter();
        for (uint i = 1; i <= 1001; i++) first.Observe(i, i.ToString(), Noon);
        Assert.Equal(1000, first.Count);
        string? a = null, b = null;
        for (uint i=1002; i<=1006; i++)
        {
            a = first.Observe(i, "private", Noon.AddMinutes(1));
            b = second.Observe(i, "private", Noon.AddMinutes(1));
        }
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.NotEqual(a,b);
        Assert.DoesNotContain("private", a);
    }

    [Fact]
    public void DisabledByDefaultAndExclusionsRespectExeSuffix()
    {
        AppSettings settings = new();
        Assert.False(settings.RepeatEnabled);
        Assert.True(settings.RepeatKeysOnly);
        Assert.Empty(settings.RepeatHotKey);
        Assert.False(RepeatMonitor.Allowed("", ""));
        Assert.False(RepeatMonitor.Allowed("app.exe", "APP, test"));
        Assert.True(RepeatMonitor.Allowed("other.exe", "APP, test"));
        settings.RepeatEnabled = true;
        settings.RepeatExcludedApps = "APP";
        settings.RepeatHotKey = "Ctrl+Alt+R";
        var path = System.IO.Path.GetTempFileName();
        try
        {
            SettingsStore.Save(settings.Clone(), path);
            var loaded = SettingsStore.Load(path);
            Assert.True(loaded.RepeatEnabled);
            Assert.Equal("APP", loaded.RepeatExcludedApps);
            Assert.Equal(settings.RepeatHotKey, loaded.RepeatHotKey);
            Assert.DoesNotContain("hash", System.IO.File.ReadAllText(path), StringComparison.OrdinalIgnoreCase);
        }
        finally { System.IO.File.Delete(path); }
    }
}
