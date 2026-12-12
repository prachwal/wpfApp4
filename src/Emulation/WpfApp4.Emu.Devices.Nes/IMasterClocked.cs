namespace WpfApp4.Emu.Devices.Nes;

/// <summary>A device that advances its own state up to a given master clock.</summary>
public interface IMasterClocked
{
    void RunTo(long masterClock);
}
