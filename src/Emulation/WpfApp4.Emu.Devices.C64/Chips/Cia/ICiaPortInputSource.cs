namespace WpfApp4.Emu.Chips.C64.Cia;

/// <summary>Źródło poziomów wejściowych portów układu CIA (np. matryca klawiatury, port joysticka).</summary>
/// <remarks>
/// Układ łączy wejścia wszystkich podłączonych źródeł funkcją AND: bit wejściowy jest 0, gdy
/// dowolne źródło ściąga linię do masy, a 1 tylko wtedy, gdy wszystkie źródła go nie ściągają.
/// Źródło nie zmienia stanu układu; dostaje bieżące piny obu portów (już z uwzględnieniem
/// rejestrów wyjściowych i kierunku), więc może na nie reagować, np. wybór wiersza matrycy.
/// </remarks>
public interface ICiaPortInputSource
{
    /// <summary>Wylicza poziomy wejść portów wystawiane przez to źródło.</summary>
    /// <param name="portAPins">Bieżące poziomy pinów portu A (<see cref="Cia6526.PortAPins"/>).</param>
    /// <param name="portBPins">Bieżące poziomy pinów portu B (<see cref="Cia6526.PortBPins"/>).</param>
    /// <param name="portAInput">Poziomy wejść portu A; bit 0 ściąga linię, 0xFF oznacza brak ściągania.</param>
    /// <param name="portBInput">Poziomy wejść portu B; bit 0 ściąga linię, 0xFF oznacza brak ściągania.</param>
    void Sample(byte portAPins, byte portBPins, out byte portAInput, out byte portBInput);
}
