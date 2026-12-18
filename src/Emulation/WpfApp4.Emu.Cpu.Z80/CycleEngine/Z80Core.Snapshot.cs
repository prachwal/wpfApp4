namespace WpfApp4.Emu.Cpu.Z80.CycleEngine;

public sealed partial class Z80Core
{
    public bool PendingNmi => _pendingNmi;

    public void RequestNmi() => _pendingNmi = true;

    public void RestoreBoundaryState(Z80State state, bool halted, long cycles)
    {
        if (_instructionActive || _interruptActive)
        {
            throw new InvalidOperationException("Migawkę Z80 można przywrócić tylko na granicy instrukcji.");
        }

        _state = state;
        _halted = halted;
        _cycles = cycles;
        _instructionWaits = _m1WaitRemaining = 0;
    }
}
