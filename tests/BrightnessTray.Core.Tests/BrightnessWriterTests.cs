using BrightnessTray.Core;

namespace BrightnessTray.Core.Tests;

public class BrightnessWriterTests
{
    [Fact]
    public async Task Sends_a_requested_value()
    {
        var monitor = new FakeMonitor("A");
        var writer = new BrightnessWriter(monitor);

        writer.Request(30);
        await writer.Idle;

        Assert.Equal([30], monitor.Writes);
        Assert.False(writer.Busy);
    }

    [Fact]
    public async Task Keeps_only_the_newest_value_while_a_write_is_in_flight()
    {
        using var gate = new ManualResetEventSlim();
        var monitor = new FakeMonitor("A") { WriteGate = gate };
        var writer = new BrightnessWriter(monitor);

        writer.Request(10);
        Assert.True(await monitor.WriteStarted.WaitAsync(TimeSpan.FromSeconds(5)));
        writer.Request(20);
        writer.Request(30);
        writer.Request(40);
        Assert.True(writer.Busy);
        gate.Set();
        await writer.Idle;

        Assert.Equal([10, 40], monitor.Writes);
    }

    [Fact]
    public async Task Retries_a_failed_write_once()
    {
        var results = new List<bool>();
        var monitor = new FakeMonitor("A") { FailNextWrites = 1 };
        var writer = new BrightnessWriter(monitor, results.Add);

        writer.Request(60);
        await writer.Idle;

        Assert.Equal([60], monitor.Writes);
        Assert.Equal([true], results);
    }

    [Fact]
    public async Task Reports_failure_when_the_retry_also_fails()
    {
        var results = new List<bool>();
        var monitor = new FakeMonitor("A") { FailNextWrites = 2 };
        var writer = new BrightnessWriter(monitor, results.Add);

        writer.Request(60);
        await writer.Idle;

        Assert.Empty(monitor.Writes);
        Assert.Equal([false], results);
    }

    [Fact]
    public async Task Clamps_values_to_0_through_100()
    {
        var monitor = new FakeMonitor("A");
        var writer = new BrightnessWriter(monitor);

        writer.Request(250);
        await writer.Idle;
        writer.Request(-5);
        await writer.Idle;

        Assert.Equal([100, 0], monitor.Writes);
    }
}
