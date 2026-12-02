// Pochodzi z: E:\emulators\test-vibe-app-06\Emulator\Emulator.CPU6502\Cpu6502.Flags.cs
// Port z projektu właściciela; adapter do kontraktów WpfApp.Emu dodany osobno.
using System.Runtime.CompilerServices;

namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>
/// Reprezentacja procesora MOS 6502.
/// </summary>
public partial class Cpu6502Engine
{
    #region Metody pomocnicze dla flag

    // perf-reviewed 2026-12-02: AggressiveInlining na gorącej ścieżce flag (commit f3be42b, perf(6502)).
    /// <summary>
    /// Sprawdza czy podana flaga jest ustawiona w rejestrze statusu.
    /// </summary>
    /// <param name="flag">Bit flagi do sprawdzenia.</param>
    /// <returns>True jeśli flaga jest ustawiona.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool GetFlag(byte flag) => (_p & flag) != 0;

    // perf-reviewed 2026-12-02: AggressiveInlining na gorącej ścieżce flag (commit f3be42b, perf(6502)).
    /// <summary>
    /// Ustawia lub kasuje podaną flagę w rejestrze statusu.
    /// </summary>
    /// <param name="flag">Bit flagi do modyfikacji.</param>
    /// <param name="value">Wartość do ustawienia (true = ustaw, false = kasuj).</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetFlag(byte flag, bool value)
    {
        if (value)
            _p |= flag;
        else
            _p &= (byte)~flag;
    }

    // perf-reviewed 2026-12-02: AggressiveInlining na gorącej ścieżce flag (commit f3be42b, perf(6502)).
    /// <summary>
    /// Ustawia flagi Negative i Zero na podstawie wartości.
    /// Wykorzystywane przez instrukcje load i store.
    /// </summary>
    /// <param name="value">Wartość do sprawdzenia.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SetNZ(byte value)
    {
        _p = (byte)((_p & ~(FlagN | FlagZ)) | (value & FlagN) | (value == 0 ? FlagZ : 0));
    }

    #endregion
}
