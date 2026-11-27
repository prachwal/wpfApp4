namespace WpfApp4.Emu.Abstractions;

/// <summary>
/// Macierz klawiatury C64 8x8 sterowana wprost (klawisz wcisniety/puszczony), tak jak fizyczna klawiatura: wiersz = bit portu A CIA1 (wybor),
/// kolumna = bit portu B CIA1 (odczyt). RESTORE nie nalezy do macierzy — to osobna linia NMI.
/// </summary>
public interface IC64KeyMatrix
{
    void SetKey(int row, int column, bool pressed);

    /// <summary>Klawisz RESTORE: wcisniecie wywoluje zbocze NMI.</summary>
    void SetRestore(bool pressed);
}
