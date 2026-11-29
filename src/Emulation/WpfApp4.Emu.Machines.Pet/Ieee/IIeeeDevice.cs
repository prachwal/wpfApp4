// Port z E:\emulators\cpu-vibe-001\src\Cpu.Pet\Devices (projekt uzytkownika): IIeeeDevice.cs.
namespace WpfApp4.Emu.Machines.Pet.Ieee;

public interface IIeeeDevice
{
    int PrimaryAddress { get; }
    bool DataAvailable { get; }

    /// <summary>Ostatnio wysłany bajt był ostatnim w pliku (linia EOI).</summary>
    bool Eoi { get; }

    void OpenForRead(byte secondaryAddr);
    void OpenForWrite(byte secondaryAddr);
    void Close();
    void Write(byte data);
    bool TryRead(out byte data);
}
