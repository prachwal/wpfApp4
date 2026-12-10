namespace WpfApp4.Emu.Chips.C64.Cia;

/// <summary>Niezmienny snapshot pełnego stanu wewnętrznego układu CIA 6526.</summary>
/// <remarks>
/// Obejmuje rejestry, timery, TOD (w tym zatrzask odczytu), rejestr szeregowy, piny CNT/FLAG/SP, wyjścia timerów
/// i licznik taktów. Okablowanie (źródła wejść, zdarzenia, zegar systemowy) nie jest stanem i zostaje w układzie.
/// Wejścia portów (<see cref="PortAInput"/>, <see cref="PortBInput"/>) są częścią stanu, bo wpływają na odczyt.
/// </remarks>
public sealed record Cia6526State(
    int Version,
    C64SystemClock SystemClock,
    byte PortA,
    byte PortB,
    byte DataDirectionA,
    byte DataDirectionB,
    ushort TimerACounter,
    ushort TimerALatch,
    ushort TimerBCounter,
    ushort TimerBLatch,
    byte TimeOfDayTenths,
    byte TimeOfDaySeconds,
    byte TimeOfDayMinutes,
    byte TimeOfDayHours,
    byte TimeOfDayAlarmTenths,
    byte TimeOfDayAlarmSeconds,
    byte TimeOfDayAlarmMinutes,
    byte TimeOfDayAlarmHours,
    byte SerialData,
    byte InterruptLatch,
    byte InterruptMask,
    byte ControlA,
    byte ControlB,
    byte PortAInput,
    byte PortBInput,
    bool CntPinHigh,
    bool FlagPinHigh,
    int TimeOfDayPulses,
    bool TimeOfDayLatched,
    byte TimeOfDayLatchTenths,
    byte TimeOfDayLatchSeconds,
    byte TimeOfDayLatchMinutes,
    int PcPulseRemaining,
    bool SpPinHigh,
    bool SpOutputLevel,
    byte SerialShift,
    int SerialBitsIn,
    int SerialBitsLeft,
    bool SerialHalfPhase,
    bool SerialActive,
    bool SerialBuffered,
    byte SerialBuffer,
    bool TimerAOutput,
    bool TimerBOutput,
    int TimerAPulseRemaining,
    int TimerBPulseRemaining,
    int TimeOfDayCounter,
    ulong Tick,
    byte TimeOfDayLatchHours = 0,
    bool TimeOfDayStopped = false,
    bool TimeOfDayExternallyClocked = false,
    bool CntOutputLevel = false,
    int TimerAPipeline = -1,
    int TimerBPipeline = -1,
    bool InterruptHeld = false)
{
    /// <summary>Bieżąca wersja kontraktu stanu CIA.</summary>
    public const int CurrentVersion = 1;
}
