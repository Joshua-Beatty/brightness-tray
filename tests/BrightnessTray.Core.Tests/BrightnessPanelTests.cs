using BrightnessTray.Core;

namespace BrightnessTray.Core.Tests;

public class BrightnessPanelTests
{
    [Fact]
    public void No_monitors_gives_an_empty_panel()
    {
        using var panel = new BrightnessPanel([]);

        Assert.True(panel.IsEmpty);
        Assert.False(panel.HasAll);
        Assert.Empty(panel.Monitors);
    }

    [Fact]
    public void One_monitor_gets_one_slider_and_no_all_slider()
    {
        using var panel = new BrightnessPanel([new FakeMonitor("A")]);

        Assert.Single(panel.Monitors);
        Assert.Null(panel.All);
        Assert.False(panel.IsEmpty);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void Several_monitors_get_a_slider_each_plus_all(int count)
    {
        var monitors = Enumerable.Range(1, count).Select(i => new FakeMonitor($"M{i}")).ToList();
        using var panel = new BrightnessPanel(monitors);

        Assert.Equal(count, panel.Monitors.Count);
        Assert.NotNull(panel.All);
        Assert.Equal(monitors.Select(m => m.Name), panel.Monitors.Select(s => s.Name));
    }

    [Fact]
    public void Refresh_reads_each_monitor_and_puts_all_at_the_average_without_writing()
    {
        var a = new FakeMonitor("A", 20);
        var b = new FakeMonitor("B", 45);
        using var panel = new BrightnessPanel([a, b]);

        panel.Refresh();

        Assert.Equal(20, panel.Monitors[0].Value);
        Assert.Equal(45, panel.Monitors[1].Value);
        Assert.Equal(33, panel.All!.Value);
        Assert.Empty(a.Writes);
        Assert.Empty(b.Writes);
    }

    [Fact]
    public async Task Moving_all_sets_every_monitor_to_the_same_value()
    {
        var a = new FakeMonitor("A", 20);
        var b = new FakeMonitor("B", 45);
        using var panel = new BrightnessPanel([a, b]);
        panel.Refresh();

        panel.All!.Value = 70;
        await panel.WritesIdle();

        Assert.Equal(70, a.Brightness);
        Assert.Equal(70, b.Brightness);
        Assert.All(panel.Monitors, s => Assert.Equal(70, s.Value));
    }

    [Fact]
    public async Task Moving_one_monitor_writes_only_that_monitor_and_moves_the_all_thumb()
    {
        var a = new FakeMonitor("A", 20);
        var b = new FakeMonitor("B", 20);
        using var panel = new BrightnessPanel([a, b]);
        panel.Refresh();

        panel.Monitors[1].Value = 80;
        await panel.WritesIdle();

        Assert.Empty(a.Writes);
        Assert.Equal([80], b.Writes);
        Assert.Equal(20, panel.Monitors[0].Value);
        Assert.Equal(50, panel.All!.Value);
    }

    [Fact]
    public void A_monitor_that_stops_answering_is_marked_failed_until_it_answers_again()
    {
        var a = new FakeMonitor("A", 20) { FailReads = true };
        using var panel = new BrightnessPanel([a]);

        panel.Refresh();
        Assert.True(panel.Monitors[0].Failed);

        a.FailReads = false;
        panel.Refresh();
        Assert.False(panel.Monitors[0].Failed);
        Assert.Equal(20, panel.Monitors[0].Value);
    }

    [Fact]
    public async Task A_write_that_fails_twice_marks_the_slider_failed()
    {
        var a = new FakeMonitor("A", 20) { FailNextWrites = 2 };
        using var panel = new BrightnessPanel([a]);

        panel.Monitors[0].Value = 60;
        await panel.WritesIdle();

        Assert.True(panel.Monitors[0].Failed);
    }

    [Fact]
    public void Slider_changes_raise_property_changed()
    {
        using var panel = new BrightnessPanel([new FakeMonitor("A", 20), new FakeMonitor("B", 20)]);
        var raised = new List<string?>();
        panel.All!.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        panel.Monitors[0].Value = 40;

        Assert.Contains(nameof(SliderModel.Value), raised);
    }

    [Fact]
    public void Dispose_releases_the_monitors()
    {
        var a = new FakeMonitor("A");
        var panel = new BrightnessPanel([a]);

        panel.Dispose();

        Assert.True(a.Disposed);
    }
}
