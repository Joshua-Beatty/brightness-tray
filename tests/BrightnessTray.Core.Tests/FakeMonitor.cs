using BrightnessTray.Core;

namespace BrightnessTray.Core.Tests;

internal sealed class FakeMonitor(string name, int brightness = 50) : IMonitor, IDisposable
{
    private readonly object _gate = new();
    private readonly List<int> _writes = [];

    public string Name { get; } = name;
    public int Brightness { get; set; } = brightness;
    public bool FailReads { get; set; }
    public int FailNextWrites { get; set; }
    public bool Disposed { get; private set; }

    /// <summary>When set, each write blocks until this is signalled.</summary>
    public ManualResetEventSlim? WriteGate { get; set; }
    public SemaphoreSlim WriteStarted { get; } = new(0);

    public IReadOnlyList<int> Writes
    {
        get { lock (_gate) return _writes.ToList(); }
    }

    public int ReadBrightness() => FailReads ? throw new InvalidOperationException("no reply") : Brightness;

    public void SetBrightness(int percent)
    {
        WriteStarted.Release();
        WriteGate?.Wait();
        lock (_gate)
        {
            if (FailNextWrites > 0)
            {
                FailNextWrites--;
                throw new InvalidOperationException("write rejected");
            }
            _writes.Add(percent);
            Brightness = percent;
        }
    }

    public void Dispose() => Disposed = true;
}
