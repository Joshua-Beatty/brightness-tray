namespace BrightnessTray.Core;

/// <summary>A monitor whose brightness can be read and set, as a percentage from 0 to 100.</summary>
public interface IMonitor
{
    string Name { get; }

    /// <summary>Reads the current brightness. Throws if the monitor does not answer.</summary>
    int ReadBrightness();

    /// <summary>Sets the brightness. Throws if the monitor rejects the write.</summary>
    void SetBrightness(int percent);
}
