namespace BrightnessTray.Core;

/// <summary>
/// The set of sliders for the current monitors: one per monitor, plus an "All monitors"
/// slider when there are two or more.
/// </summary>
public sealed class BrightnessPanel : IDisposable
{
    private sealed record Entry(IMonitor Monitor, SliderModel Slider, BrightnessWriter Writer);

    private readonly List<Entry> _entries = [];

    public BrightnessPanel(IEnumerable<IMonitor> monitors, string allName = "All monitors")
    {
        foreach (var monitor in monitors)
        {
            var slider = new SliderModel(monitor.Name);
            var writer = new BrightnessWriter(monitor, ok => slider.Failed = !ok);
            slider.UserChanged = value =>
            {
                writer.Request(value);
                UpdateAllThumb();
            };
            _entries.Add(new Entry(monitor, slider, writer));
        }

        Monitors = _entries.Select(e => e.Slider).ToList();

        if (_entries.Count >= 2)
        {
            All = new SliderModel(allName);
            All.UserChanged = value =>
            {
                foreach (var entry in _entries)
                {
                    entry.Slider.SetSilently(value);
                    entry.Writer.Request(value);
                }
            };
        }
    }

    /// <summary>One slider per monitor, in the order given.</summary>
    public IReadOnlyList<SliderModel> Monitors { get; }

    /// <summary>The slider that drives every monitor, or null with fewer than two monitors.</summary>
    public SliderModel? All { get; }

    public bool HasAll => All is not null;

    public bool IsEmpty => _entries.Count == 0;

    /// <summary>
    /// Re-reads brightness from every monitor. Blocks on DDC, so call it off the UI thread.
    /// A monitor with a write in flight is skipped so a refresh cannot fight a drag.
    /// </summary>
    public void Refresh()
    {
        foreach (var entry in _entries)
        {
            if (entry.Writer.Busy) continue;
            try
            {
                entry.Slider.SetSilently(entry.Monitor.ReadBrightness());
                entry.Slider.Failed = false;
            }
            catch (Exception)
            {
                entry.Slider.Failed = true;
            }
        }
        UpdateAllThumb();
    }

    /// <summary>Completes when all requested writes have gone out.</summary>
    public Task WritesIdle() => Task.WhenAll(_entries.Select(e => e.Writer.Idle));

    // The All thumb sits at the average of the monitors; moving it there writes nothing.
    private void UpdateAllThumb() =>
        All?.SetSilently((int)Math.Round(_entries.Average(e => e.Slider.Value), MidpointRounding.AwayFromZero));

    public void Dispose()
    {
        foreach (var entry in _entries)
        {
            try { entry.Writer.Idle.Wait(TimeSpan.FromSeconds(2)); } catch (Exception) { }
            (entry.Monitor as IDisposable)?.Dispose();
        }
    }
}
