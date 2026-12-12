// Adapted from owner project E:\emulators\vibe-emulator-002, src/Mos6502/CycleExact/StateMachineCpuCore.Phases.cs.
using WpfApp4.Emu.Cpu.Mos6502;

namespace WpfApp4.Emu.Cpu.Mos6502.CycleExact;

/// <summary>
/// Fazy maszyny stanów: fetch, operand, indeksowanie, dummy read, dostęp i RMW.
/// Część <c>partial</c> rdzenia — operacje i ALU są w <c>StateMachineCpuCore.Operations.cs</c>.
/// </summary>
public sealed partial class StateMachineCpuCore
{
    private void Execute()
    {
        switch (_phase)
        {
            case Phase.Fetch:
                Fetch();
                break;

            case Phase.OperandLow:
                FetchOperandLow();
                break;

            case Phase.IndexInternal:
                // Dummy read spod adresu zerowej strony przed dodaniem indeksu — obie warianty (wektory).
                _ = _bus.Read(_lo);
                _index = SelectIndex();
                _address = (byte)(_lo + _index);
                _phase = _entry.Mode == AddressingMode.IndexedIndirect ? Phase.PointerLow : Phase.Access;
                break;

            case Phase.OperandHigh:
                FetchOperandHigh();
                break;

            case Phase.DummyRead:
                // Adres dummy read zależy od wariantu (IndexedDummyRead); odczyt jest tylko w cyklu dodatkowym.
                // Etap B: RMW w abs,X/abs,Y w 65C02 czyta spod PC-1 (jak odczyt), nie spod adresu bez korekty.
                // Wektory: FE/DE bez page cross pokazują odczyt spod PC-1 (cykl 4 = ostatni bajt operandu),
                // a 5E/7E z page cross — też spod PC-1, nie spod bazy+indeks.
                // Etap H: Jump (JMP (abs,X)) czyta spod adresu low bajtu operandu = PC-2 (wektory wdc65c02/7c);
                // po dummy read idzie do odczytu wskaźnika, nie do Access.
                _ = _bus.Read(_entry.Kind == OpKind.Jump
                    ? (ushort)(_state.PC - 2)
                    : _ghostIndexedDummy
                        ? (ushort)((_baseAddress & 0xFF00) | ((_baseAddress + _index) & 0xFF))
                        : (ushort)(_state.PC - 1));
                _phase = _entry.Kind == OpKind.Jump ? Phase.JmpAxPointerLow : Phase.Access;
                break;

            case Phase.Access:
                Access();
                break;

            case Phase.BranchOperand:
                ExecuteBranchOperand();
                break;

            case Phase.ImpliedRead:
                // Drugi cykl instrukcji jednobajtowej: dummy read spod PC; operacja wykonuje się w tym cyklu.
                _ = _bus.Read(_state.PC);
                ApplyImplied(_entry.Action);
                _internal--;
                _phase = _internal > 0 ? Phase.Internal : Phase.Fetch;
                break;

            case Phase.KilDummy:
                // Etap K: KIL — drugi cykl to zwykły dummy read spod PC (jak w Implied), ale bez
                // wykonywania akcji: rdzeń ma się zatrzymać po pełnej sekwencji dostępów.
                _ = _bus.Read(_state.PC);
                _phase = Phase.KilRead;
                break;

            case Phase.KilRead:
                // Etap K: wzorzec dostępów z wektorów KIL (02.json … F2.json, 10 000 testów każdy):
                // $FFFF, $FFFE, $FFFE, a potem $FFFF do końca. Po ostatnim cyklu rdzeń się zatrzymuje.
                _ = _bus.Read(KilReadAddress(_internal));
                _internal--;
                if (_internal <= 0)
                {
                    _jammed = true;
                    _phase = Phase.Fetch;
                }

                break;

            case Phase.NopExtra:
                _ = _bus.Read((ushort)(_state.PC - 1));
                _internal--;
                if (_internal <= 0)
                    _phase = Phase.Fetch;
                break;

            case Phase.Internal:
                _ = _bus.Read(_state.PC);
                _internal--;
                if (_internal <= 0)
                {
                    _phase = Phase.Fetch;
                }

                break;

            case Phase.AccumulatorRead:
                // 65C02 INC A / DEC A: dummy read spod PC i zmiana akumulatora w tym samym cyklu.
                _ = _bus.Read(_state.PC);
                ApplyImplied(_entry.Action);
                _phase = Phase.Fetch;
                break;

            case Phase.PointerLow:
                _pointer = _bus.Read(_address);
                _address = (byte)(_address + 1); // wskaźnik zawija się w stronie zerowej
                _phase = Phase.PointerHigh;
                break;

            case Phase.PointerHigh:
                FetchPointerHigh();
                break;

            case Phase.RmwOld:
                if (_doubleReadRmw)
                {
                    _ = _bus.Read(_address);
                }
                else
                {
                    _bus.Write(_address, _value);
                }

                _phase = Phase.RmwNew;
                break;

            case Phase.RmwNew:
                // Etap B: ApplyRead liczy wartość bez dostępu do _state (metoda statyczna).
                // Dla przesunięć/rotacji Carry liczymy tutaj z _value i bieżącego C (wejście ROL/ROR).
                byte result = ApplyRead(_entry.Action, _value);
                if (_entry.Action is CpuAction.Asl or CpuAction.Lsr or CpuAction.Rol or CpuAction.Ror)
                {
                    bool carryIn = _state.P.Has(StatusFlags.Carry);
                    bool carry;
                    result = _entry.Action switch
                    {
                        CpuAction.Asl => ShiftLeft(_value, out carry),
                        CpuAction.Lsr => ShiftRight(_value, out carry),
                        CpuAction.Rol => RotateLeft(_value, carryIn, out carry),
                        _ => RotateRight(_value, carryIn, out carry),
                    };
                    _state.P = _state.P.With(StatusFlags.Carry, carry);
                }
                else if (_entry.Action is CpuAction.Rmb or CpuAction.Smb)
                {
                    // Etap H: RMB/SMB — bit z CpuOpcode.BitNumber; **żadne flagi się nie zmieniają**
                    // (wektory wdc65c02: P bez zmian w 2000/2000 przypadków).
                    result = _entry.Action == CpuAction.Rmb
                        ? (byte)(_value & ~(1 << _entry.BitNumber))
                        : (byte)(_value | (1 << _entry.BitNumber));
                    _bus.Write(_address, result);
                    _phase = Phase.Fetch;
                    break;
                }
                else if (_entry.Action is CpuAction.Tsb or CpuAction.Trb)
                {
                    // Etap H: TSB = M | A, TRB = M & ~A; Z z (A & M), N/V/C bez zmian (wektory wdc65c02).
                    result = _entry.Action == CpuAction.Tsb
                        ? (byte)(_value | _state.A)
                        : (byte)(_value & ~_state.A);
                    _state.P = _state.P.With(StatusFlags.Zero, (_state.A & _value) == 0);
                    _bus.Write(_address, result);
                    _phase = Phase.Fetch;
                    break;
                }
                else if (_entry.Action is CpuAction.Slo or CpuAction.Rla or CpuAction.Sre
                    or CpuAction.Rra or CpuAction.Dcp or CpuAction.Isc)
                {
                    // Etap J: rodziny łączące — najpierw modyfikacja pamięci (zapis nowej wartości),
                    // potem ALU na akumulatorze z **nową** wartością (wektory NMOS).
                    // SLO: ASL + ORA; RLA: ROL + AND; SRE: LSR + EOR; RRA: ROR + ADC;
                    // DCP: DEC + CMP; ISC: INC + SBC.
                    bool carryIn = _state.P.Has(StatusFlags.Carry);
                    bool carry = false;
                    byte modified = _entry.Action switch
                    {
                        CpuAction.Slo => ShiftLeft(_value, out carry),
                        CpuAction.Rla => RotateLeft(_value, carryIn, out carry),
                        CpuAction.Sre => ShiftRight(_value, out carry),
                        CpuAction.Rra => RotateRight(_value, carryIn, out carry),
                        CpuAction.Dcp => (byte)(_value - 1),
                        _ => (byte)(_value + 1),
                    };

                    _bus.Write(_address, modified);

                    switch (_entry.Action)
                    {
                        case CpuAction.Slo:
                            _state.P = _state.P.With(StatusFlags.Carry, carry);
                            _state.A |= modified;
                            SetZeroNegative(_state.A);
                            break;
                        case CpuAction.Rla:
                            _state.P = _state.P.With(StatusFlags.Carry, carry);
                            _state.A &= modified;
                            SetZeroNegative(_state.A);
                            break;
                        case CpuAction.Sre:
                            _state.P = _state.P.With(StatusFlags.Carry, carry);
                            _state.A ^= modified;
                            SetZeroNegative(_state.A);
                            break;
                        case CpuAction.Rra:
                            // RRA: ADC używa carry **z rotacji**, nie sprzed niej (wektory NMOS 67).
                            _state.P = _state.P.With(StatusFlags.Carry, carry);
                            Adc(modified);
                            break;
                        case CpuAction.Dcp:
                            Compare(_state.A, modified);
                            break;
                        default: // Isc
                            Sbc(modified);
                            break;
                    }

                    _phase = Phase.Fetch;
                    break;
                }

                _bus.Write(_address, result);
                SetZeroNegative(result);
                _phase = Phase.Fetch;
                break;

            case Phase.BranchTaken:
                ExecuteBranchTaken();
                break;

            case Phase.BranchCrossed:
                ExecuteBranchCrossed();
                break;

            case Phase.StackDummy:
                ExecuteStackDummy();
                break;

            case Phase.Push:
                ExecutePush();
                break;

            case Phase.PullDummy:
                ExecutePullDummy();
                break;

            case Phase.Pull:
                ExecutePull();
                break;

            case Phase.JsrDummy:
                ExecuteJsrDummy();
                break;

            case Phase.JsrPushHigh:
                ExecuteJsrPushHigh();
                break;

            case Phase.JsrPushLow:
                ExecuteJsrPushLow();
                break;

            case Phase.JsrFetch:
                ExecuteJsrFetch();
                break;

            case Phase.RtsDummy:
                ExecuteRtsDummy();
                break;

            case Phase.RtsPullDummy:
                ExecuteRtsPullDummy();
                break;

            case Phase.RtsPullLow:
                ExecuteRtsPullLow();
                break;

            case Phase.RtsPullHigh:
                ExecuteRtsPullHigh();
                break;

            case Phase.RtsFetch:
                ExecuteRtsFetch();
                break;

            case Phase.RtiDummy:
                ExecuteRtiDummy();
                break;

            case Phase.RtiPullDummy:
                ExecuteRtiPullDummy();
                break;

            case Phase.RtiPullStatus:
                ExecuteRtiPullStatus();
                break;

            case Phase.RtiPullLow:
                ExecuteRtiPullLow();
                break;

            case Phase.RtiPullHigh:
                ExecuteRtiPullHigh();
                break;

            case Phase.JmpIndirectLow:
                ExecuteJmpIndirectLow();
                break;

            case Phase.JmpIndirectHigh:
                ExecuteJmpIndirectHigh();
                break;

            case Phase.JmpIndirectFixup:
                ExecuteJmpIndirectFixup();
                break;

            case Phase.InterruptSignature:
                ExecuteInterruptSignature();
                break;

            case Phase.InterruptPushPch:
                ExecuteInterruptPushPch();
                break;

            case Phase.InterruptPushPcl:
                ExecuteInterruptPushPcl();
                break;

            case Phase.InterruptPushP:
                ExecuteInterruptPushP();
                break;

            case Phase.InterruptVectorLow:
                ExecuteInterruptVectorLow();
                break;

            case Phase.InterruptVectorHigh:
                ExecuteInterruptVectorHigh();
                break;

            case Phase.DecimalExtra:
                ExecuteDecimalExtra();
                break;

            case Phase.BitBranchDummy:
                ExecuteBitBranchDummy();
                break;

            case Phase.BitBranchRead:
                ExecuteBitBranchRead();
                break;

            case Phase.BitBranchRel:
                ExecuteBitBranchRel();
                break;

            case Phase.BitBranchTaken:
                ExecuteBitBranchTaken();
                break;

            case Phase.BitBranchCrossed:
                ExecuteBitBranchCrossed();
                break;

            case Phase.JmpAxPointerLow:
                ExecuteJmpAxPointerLow();
                break;

            case Phase.JmpAxPointerHigh:
                ExecuteJmpAxPointerHigh();
                break;
        }
    }

    private void Fetch()
    {
        _rdyStalledInstruction = false;
        // Etap F: przerwania próbkowane na granicy instrukcji, przed pobraniem opkodu.
        // NMI (zatrzaśnięte zbocze) ma priorytet i nie zależy od I. IRQ jest próbkowane na Fetch;
        // _deferIrq opóźnia je po wyczyszczeniu I, a _irqAccepted zachowuje próbkę sprzed ustawienia I.
        var deferInterruptsAfterEntry = _deferInterruptAfterEntry;
        _deferInterruptAfterEntry = false;

        if (!deferInterruptsAfterEntry && (_nmiPollsEarly ? _nmiH1 : _nmiH2))
        {
            ConsumeNmi();
            _irqAccepted = false;
            StartInterrupt(InterruptSource.Nmi);
            return;
        }

        if (!deferInterruptsAfterEntry && _irqAccepted)
        {
            _irqAccepted = false;
            StartInterrupt(InterruptSource.Irq);
            return;
        }

        if (_deferIrq)
        {
            _deferIrq = false;
        }
        else if (!deferInterruptsAfterEntry && _irqH2 && !_state.P.Has(StatusFlags.InterruptDisable))
        {
            StartInterrupt(InterruptSource.Irq);
            return;
        }

        InstructionPc = _state.PC;
        byte opcode = _bus.Read(_state.PC);
        Opcode = opcode;
        _state.PC++;

        CpuOpcode? found = _table[opcode];

        if (found is null)
        {
            _jammed = true;
            return;
        }

        _entry = found.Value;

        switch (_entry.Kind)
        {
            case OpKind.Implied:
                _internal = Math.Max(1, _entry.InternalCycles);
                _phase = Phase.ImpliedRead;
                break;

            case OpKind.Accumulator:
                _phase = Phase.AccumulatorRead;
                break;

            case OpKind.Jump:
                _phase = Phase.OperandLow;
                break;

            case OpKind.Branch:
                _phase = Phase.BranchOperand;
                break;

            case OpKind.Push:
            case OpKind.Pull:
                _phase = Phase.StackDummy;
                break;

            case OpKind.Subroutine:
                // Etap E: JSR czyta low operandu, potem dummy/pushe; high-byte dopiero w JsrFetch.
                // RTS/RTI zaczynają od dummy read spod PC.
                _phase = _entry.Action == CpuAction.Jsr ? Phase.OperandLow
                    : _entry.Action == CpuAction.Rts ? Phase.RtsDummy
                    : Phase.RtiDummy;
                break;

            case OpKind.Interrupt:
                // Etap F: BRK — opkod już pobrany, PC wskazuje bajt sygnatury. Sekwencja
                // siedmiu cykli kończy się skokiem przez wektor $FFFE/$FFFF.
                StartInterrupt(InterruptSource.Brk);
                break;

            case OpKind.BitBranch:
                // Etap H: BBR/BBS — odczyt bajtu zp, potem dummy read zp (wektory wdc65c02).
                _phase = Phase.OperandLow;
                break;

            case OpKind.NopByte:
                // Etap I: jednobajtowy NOP 65C02 — tylko fetch, koniec instrukcji (wektory: 1 cykl).
                _phase = Phase.Fetch;
                break;

            case OpKind.Kil:
                // Etap K: KIL — dummy read spod PC, potem KilRead × InternalCycles (9).
                _internal = Math.Max(1, _entry.InternalCycles);
                _phase = Phase.KilDummy;
                break;

            default:
                _phase = _entry.Mode switch
                {
                    AddressingMode.Immediate => Phase.Access,
                    AddressingMode.ZeroPage
                        or AddressingMode.ZeroPageX
                        or AddressingMode.ZeroPageY
                        or AddressingMode.Absolute
                        or AddressingMode.AbsoluteX
                        or AddressingMode.AbsoluteY
                        or AddressingMode.IndexedIndirect
                        or AddressingMode.IndirectIndexed
                        or AddressingMode.IndirectZeroPage
                        or AddressingMode.ZeroPageRelative
                        or AddressingMode.IndirectAbsoluteX => Phase.OperandLow,
                    _ => Jam(),
                };
                break;
        }
    }

    private Phase Jam()
    {
        _jammed = true;
        return Phase.Fetch;
    }

    /// <summary>
    /// Etap K: adres kolejnego dostępu KIL. Wektory pokazują sekwencję <c>$FFFF, $FFFE, $FFFE, $FFFF…</c>
    /// (9 dostępów po fetchu i dummy read), więc dwa ostatnie z początku sekwencji to <c>$FFFE</c>.
    /// </summary>
    /// <param name="remaining">Liczba dostępów pozostałych do wykonania (przed dekrementacją).</param>
    private static ushort KilReadAddress(int remaining) => remaining is 8 or 7 ? (ushort)0xFFFE : (ushort)0xFFFF;
}
