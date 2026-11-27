// Pochodzi z: E:\emulators\test-vibe-app-06\Emulator\Emulator.CPU6502\Cpu6502.Fields.cs
// Port z projektu właściciela; adapter do kontraktów WpfApp.Emu dodany osobno.
namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>
/// Reprezentacja procesora MOS 6502.
/// </summary>
public partial class Cpu6502Engine
{
    #region Rejestry CPU

    /// <summary>
    /// Accumulator - główny rejestr arytmetyczny.
    /// </summary>
    private byte _a;

    /// <summary>
    /// Rejestr indeksowy X.
    /// </summary>
    private byte _x;

    /// <summary>
    /// Rejestr indeksowy Y.
    /// </summary>
    private byte _y;

    /// <summary>
    /// Program Counter - wskaźnik bieżącej instrukcji.
    /// </summary>
    private ushort _pc;

    /// <summary>
    /// Stack Pointer - wskaźnik stosu (zawsze w zakresie 0x0100-0x01FF).
    /// </summary>
    private byte _sp;

    /// <summary>
    /// Processor Status Register - rejestr flag.
    /// </summary>
    private byte _p;

    #endregion

    #region Stan wewnętrzny - cykle instrukcji

    /// <summary>
    /// Instruction Register - przechowuje (opcode << 3) | cycleCounter.
    /// Dolne 3 bity = numer cyklu (0-7), górne bity = opcode.
    /// </summary>
    private byte _ir;

    /// <summary>
    /// Sygnalizuje, czy kolejny Tick() ma pobrać nowy opcode.
    /// </summary>
    private bool _sync;

    /// <summary>
    /// Licznik cykli zegara.
    /// </summary>
    private ulong _cycle;

    /// <summary>
    /// Bieżący numer cyklu instrukcji (0-7).
    /// </summary>
    private byte _cycleCount;

    /// <summary>
    /// Bieżący opcode (bez cyklu).
    /// </summary>
    private byte _currentOpcode;

    /// <summary>
    /// Licznik wykonanych instrukcji.
    /// </summary>
    private ulong _instructionCount;

    #endregion

    #region Zależności

    /// <summary>
    /// Interfejs magistrali pamięci do odczytu/zapisu.
    /// </summary>
    private readonly IMemoryBus _memory;
    private readonly Cpu6502Variant _variant;

    #endregion

    #region Obsługa przerwań

    /// <summary>
    /// Flaga sygnalizująca oczekujące przerwanie IRQ.
    /// </summary>
    private bool _irqPending;

    /// <summary>
    /// Flaga sygnalizująca zatrzaskane przerwanie NMI.
    /// </summary>
    private bool _nmiLatched;

    /// <summary>
    /// Poprzedni stan pinu NMI (do wykrywania zbocza).
    /// </summary>
    private bool _previousNMI;

    /// <summary>
    /// Opóźnienie sprawdzania przerwań o 1 instrukcję.
    /// Używane po CLI i RTI (instrukcje które mogą odblokować IRQ).
    /// </summary>
    private bool _interruptDelay;

    /// <summary>
    /// Flaga sygnalizująca, że CLI ma zostać wykonane z opóźnieniem o 1 instrukcję.
    /// </summary>
    private bool _shouldClearI;

    /// <summary>
    /// IRQ gotowe do obsługi na początku następnego Tick().
    /// </summary>
    private bool _irqReadyAtBoundary;

    /// <summary>
    /// Jednorazowo blokuje obsługę IRQ na końcu bieżącej instrukcji.
    /// </summary>
    private bool _suppressPostInstructionIrq;

    /// <summary>
    /// Flaga sygnalizująca, czy branch został wykonany.
    /// </summary>
    private bool _branchTaken;

    /// <summary>
    /// Flaga sygnalizująca, że CPU jest zatrzymany (KIL/JAM).
    /// </summary>
    private bool _halted;
    private bool _waitingForInterrupt;

    #endregion

    #region Zmienne tymczasowe dla wielocyklowych instrukcji

    /// <summary>
    /// Tymczasowy adres operacji (do użycia przez instrukcje wielocyklowe).
    /// </summary>
    private ushort _tempAddr;

    /// <summary>
    /// Tymczasowa wartość bajtu (do użycia przez instrukcje wielocyklowe).
    /// </summary>
    private byte _tempValue;

    /// <summary>
    /// Tymczasowy wskaźnik zero-page dla adresowań pośrednich.
    /// </summary>
    private byte _tempZp;

    /// <summary>
    /// Flaga przekroczenia strony przy adresowaniu indeksowanym.
    /// </summary>
    private bool _pageCrossed;

    #endregion
}
