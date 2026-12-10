// Adapted from owner project E:\emulators\vibe-emulator-002, src/Mos6502/CycleExact/StateMachineCpuCore.Phases.Branches.cs.
namespace WpfApp4.Emu.Cpu.Mos6502.CycleExact;

/// <summary>
/// Fazy rozgałęzień warunkowych (etap C): odczyt offsetu, dummy read spod PC z testem warunku,
/// dummy read przy przejściu strony. Część <c>partial</c> rdzenia — dispatch w <c>StateMachineCpuCore.Phases.cs</c>.
/// </summary>
public sealed partial class StateMachineCpuCore
{
    private void ExecuteBranchOperand()
    {
        // Etap C: drugi cykl rozgałęzienia. Odczyt offsetu i test warunku.
        // Warunek fałszywy: koniec po 2 cyklach. Warunek prawdziwy: BranchTaken (dummy read).
        _lo = _bus.Read(_state.PC);
        _state.PC++;
        _phase = BranchCondition(_entry.Action) ? Phase.BranchTaken : Phase.Fetch;
    }

    private void ExecuteBranchTaken()
    {
        // Etap C: trzeci cykl rozgałęzienia (tylko gdy warunek prawdziwy). Dummy read spod PC,
        // potem PC += offset zapisany w _lo (jako sbyte); przy przejściu strony — BranchCrossed.
        _ = _bus.Read(_state.PC);
        if (!BranchCondition(_entry.Action))
        {
            // Nieosiągalne: warunek sprawdzany w BranchOperand. Zabezpieczenie przed JAM.
            _phase = Phase.Fetch;
            return;
        }

        sbyte offset = (sbyte)_lo;
        ushort target = (ushort)(_state.PC + offset);
        if ((_state.PC & 0xFF00) == (target & 0xFF00))
        {
            // A taken same-page branch delays interrupt acknowledgment by one instruction (HWRM §3.4): the poll that
            // Fetch makes next sees the lines as they were at the end of cycle 1, not cycle 2. A line that rose in
            // cycle 2 stays pending and is served after the following instruction (Lorenz nmi/irq, opcode $10).
            _irqH1 = _irqH2;
            _nmiH1 = _nmiH2;
            _state.PC = target;
            _phase = Phase.Fetch;
            return;
        }

        // Przejście strony: drugi dummy read spod adresu bez korekty, potem PC = target.
        _baseAddress = _state.PC;
        _address = target;
        _phase = Phase.BranchCrossed;
    }

    private void ExecuteBranchCrossed()
    {
        // Etap C: czwarty cykl rozgałęzienia przy przejściu strony. Dummy read spod adresu
        // bez korekty strony: (PC & 0xFF00) | (target & 0xFF).
        _ = _bus.Read((ushort)((_baseAddress & 0xFF00) | (_address & 0xFF)));
        _state.PC = _address;
        _phase = Phase.Fetch;
    }
}
