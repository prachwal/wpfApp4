// Adapted from owner project E:\emulators\vibe-emulator-002, src/Mos6502/CycleExact/StateMachineCpuCore.Phases.Stack.cs.
namespace WpfApp4.Emu.Cpu.Mos6502.CycleExact;

/// <summary>
/// Fazy stosu (etap D): push (PHA/PHP) i pull (PLA/PLP). Część <c>partial</c> rdzenia —
/// dispatch w <c>StateMachineCpuCore.Phases.cs</c>.
/// </summary>
public sealed partial class StateMachineCpuCore
{
    private void ExecuteStackDummy()
    {
        // Etap D: drugi cykl push/pull — dummy read spod PC (wektory PHA/PHP/PLA/PLP).
        _ = _bus.Read(_state.PC);
        _phase = _entry.Kind == OpKind.Push ? Phase.Push : Phase.PullDummy;
    }

    private void ExecutePush()
    {
        // Etap D: trzeci cykl push — zapis pod $0100+S, potem S-- (zawijanie 8-bitowe).
        // PHA odkłada A; PHP odkłada P z bitami B i Unused (wektory: write = P | 0x30);
        // etap H: PHX/PHY odkładają X/Y.
        _bus.Write((ushort)(0x0100 | (_state.SP & 0xFF)), _entry.Action switch
        {
            CpuAction.Pha => _state.A,
            CpuAction.Phx => _state.X,
            CpuAction.Phy => _state.Y,
            _ => (byte)((byte)_state.P | 0x30),
        });
        _state.SP = (ushort)((_state.SP - 1) & 0xFF);
        _phase = Phase.Fetch;
    }

    private void ExecutePullDummy()
    {
        // Etap D: trzeci cykl pull — dummy read spod $0100+S (stare S), potem S++.
        _ = _bus.Read((ushort)(0x0100 | (_state.SP & 0xFF)));
        _state.SP = (ushort)((_state.SP + 1) & 0xFF);
        _phase = Phase.Pull;
    }

    private void ExecutePull()
    {
        // Etap D: czwarty cykl pull — odczyt spod $0100+S (nowe S).
        // PLA ładuje A i ustawia N/Z; PLP ładuje P z wyzerowanymi B i bit5 i wymuszonym
        // Unused=1 (wektory: P = (stack & 0xCF) | 0x20); etap H: PLX/PLY ładują X/Y z N/Z.
        byte stackValue = _bus.Read((ushort)(0x0100 | (_state.SP & 0xFF)));
        switch (_entry.Action)
        {
            case CpuAction.Pla:
                _state.A = stackValue;
                SetZeroNegative(_state.A);
                break;
            case CpuAction.Plx:
                _state.X = stackValue;
                SetZeroNegative(_state.X);
                break;
            case CpuAction.Ply:
                _state.Y = stackValue;
                SetZeroNegative(_state.Y);
                break;
            default:
                // PLP opóźnia IRQ po wyczyszczeniu I albo zachowuje zaakceptowane IRQ przed ustawieniem I.
                var wasInterruptMasked = _state.P.Has(StatusFlags.InterruptDisable);
                var restoresInterruptMask = (stackValue & (byte)StatusFlags.InterruptDisable) != 0;
                _deferIrq = IrqLevel && wasInterruptMasked && !restoresInterruptMask;
                _irqAccepted = IrqLevel && !wasInterruptMasked && restoresInterruptMask;
                _state.P = (StatusFlags)((stackValue & 0xCF) | 0x20);
                break;
        }

        _phase = Phase.Fetch;
    }
}
