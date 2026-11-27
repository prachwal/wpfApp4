// Pochodzi z: E:\emulators\test-vibe-app-06\Emulator\Emulator.CPU6502\IMemoryBus.cs
// Port z projektu właściciela; adapter do kontraktów WpfApp.Emu dodany osobno.
namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>
/// Interfejs definiujący operacje odczytu i zapisu pamięci dla procesora 6502.
/// </summary>
public interface IMemoryBus
{
    /// <summary>
    /// Odczytuje bajt z podanego adresu.
    /// </summary>
    /// <param name="address">Adres 16-bitowy (0x0000-0xFFFF).</param>
    /// <returns>Wartość odczytana z pamięci.</returns>
    byte Read(ushort address);

    /// <summary>
    /// Zapisuje bajt pod podany adres.
    /// </summary>
    /// <param name="address">Adres 16-bitowy (0x0000-0xFFFF).</param>
    /// <param name="value">Wartość do zapisania.</param>
    void Write(ushort address, byte value);
}
