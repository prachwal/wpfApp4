// Port z E:\emulators\cpu-vibe-001\src\Cpu.Pet\Devices (projekt uzytkownika): IIeeeDevice.cs.
namespace WpfApp4.Emu.Machines.Pet.Ieee;

public interface IIeeeDevice
{
    int PrimaryAddress { get; }
    bool DataAvailable { get; }

    /// <summary>Ostatnio wysłany bajt był ostatnim w pliku (linia EOI).</summary>
    bool Eoi { get; }

    /// <summary>OPEN z nazwą ($Fx): następne bajty do <see cref="EndTransfer"/> to nazwa pliku.</summary>
    void OpenName(byte channel);

    /// <summary>Transfer danych na kanale ($6x), w obu kierunkach.</summary>
    void SelectChannel(byte channel);

    /// <summary>UNLISTEN albo UNTALK: kończy nazwę lub komendę. Niczego nie zamyka.</summary>
    void EndTransfer();

    /// <summary>CLOSE ($Ex): dopiero teraz zapisywany plik trafia na dyskietkę.</summary>
    void CloseFile(byte channel);

    /// <summary>Reset magistrali: otwarte pliki przepadają, niedokończone zapisy nie zmieniają obrazu.</summary>
    void ResetChannels();

    void Write(byte data);
    bool TryRead(out byte data);
}
