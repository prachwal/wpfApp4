namespace WpfApp4.Emu.Devices.Audio;

/// <summary>Układ, który może kierować wygenerowane próbki PCM do bufora hosta.</summary>
public interface IPcmOutput
{
    PcmRing? Pcm { get; }
}