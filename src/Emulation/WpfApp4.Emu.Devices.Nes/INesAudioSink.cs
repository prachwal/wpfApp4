namespace WpfApp4.Emu.Devices.Nes;

/// <summary>Receives the APU output, one sample per CPU cycle (the resampler to the host rate implements this).</summary>
public interface INesAudioSink
{
    void Push(float sample);
}
