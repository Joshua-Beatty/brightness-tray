using System.ComponentModel;

namespace BrightnessTray.Core;

/// <summary>One slider in the flyout: a monitor, or the "All monitors" slider.</summary>
public sealed class SliderModel(string name) : INotifyPropertyChanged
{
    private int _value;
    private bool _failed;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; } = name;

    /// <summary>Called when the user moves the slider, not when the value is synced from elsewhere.</summary>
    internal Action<int>? UserChanged { get; set; }

    /// <summary>Brightness from 0 to 100. Setting it counts as a user change.</summary>
    public int Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0, 100);
            if (value == _value) return;
            _value = value;
            Raise(nameof(Value));
            UserChanged?.Invoke(value);
        }
    }

    /// <summary>True when the last read or write to the monitor failed.</summary>
    public bool Failed
    {
        get => _failed;
        internal set
        {
            if (value == _failed) return;
            _failed = value;
            Raise(nameof(Failed));
        }
    }

    /// <summary>Moves the thumb without telling the monitor.</summary>
    internal void SetSilently(int value)
    {
        value = Math.Clamp(value, 0, 100);
        if (value == _value) return;
        _value = value;
        Raise(nameof(Value));
    }

    private void Raise(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
