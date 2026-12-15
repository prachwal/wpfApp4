namespace WpfApp4.Emu.Abstractions;

/// <summary>Transfers bytes between a processor and a DMA device.</summary>
public interface IDmaBus
{
    byte ReadInput();

    void WriteOutput(byte value);
}
