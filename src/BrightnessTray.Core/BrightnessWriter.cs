namespace BrightnessTray.Core;

/// <summary>
/// Sends brightness values to one monitor on a background thread. DDC writes are slow, so
/// while one is in flight only the newest requested value is kept; older ones are dropped.
/// </summary>
public sealed class BrightnessWriter(IMonitor monitor, Action<bool>? onResult = null)
{
    private readonly object _gate = new();
    private int? _pending;
    private bool _running;
    private Task _drain = Task.CompletedTask;

    /// <summary>True while a write is in flight or queued.</summary>
    public bool Busy
    {
        get { lock (_gate) return _running; }
    }

    /// <summary>Completes when every value requested so far has been sent or dropped.</summary>
    public Task Idle
    {
        get { lock (_gate) return _drain; }
    }

    public void Request(int percent)
    {
        lock (_gate)
        {
            _pending = Math.Clamp(percent, 0, 100);
            if (_running) return;
            _running = true;
            _drain = Task.Run(Drain);
        }
    }

    private void Drain()
    {
        while (true)
        {
            int value;
            lock (_gate)
            {
                if (_pending is null)
                {
                    _running = false;
                    return;
                }
                value = _pending.Value;
                _pending = null;
            }

            // One retry: DDC/CI drops the occasional command.
            var ok = TryWrite(value) || TryWrite(value);
            onResult?.Invoke(ok);
        }
    }

    private bool TryWrite(int value)
    {
        try
        {
            monitor.SetBrightness(value);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
