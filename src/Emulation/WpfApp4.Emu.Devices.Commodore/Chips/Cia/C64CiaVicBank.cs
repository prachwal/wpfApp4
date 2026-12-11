using WpfApp4.Emu.Devices.Cia;

namespace WpfApp4.Emu.Chips.C64.Cia;

/// <summary>Wyprowadza bank pamięci VIC-II z pinów portu A układu CIA2 ($DD00).</summary>
/// <remarks>
/// Bity 0–1 portu A wybierają bank widziany przez VIC-II, ale kodowanie jest odwrócone:
/// bank = (~PA) &amp; 3. Oznacza to PA=%11 → bank 0, %10 → bank 1, %01 → bank 2, %00 → bank 3.
/// Bity 2–7 nie wpływają na bank. Odwrócenie wynika z tego, że linie są aktywne-niskie.
/// </remarks>
public static class C64CiaVicBank
{
    /// <summary>Zwraca numer banku VIC-II (0–3) dla poziomów pinów portu A układu CIA2.</summary>
    /// <param name="pins">Poziomy pinów portu A, np. <see cref="Cia6526.PortAPins"/>; bity 0–1 wybierają bank.</param>
    /// <returns>Bank VIC-II 0–3, już po odwróceniu bitów.</returns>
    public static byte FromPortAPins(byte pins) => (byte)(~pins & 0x03);
}
