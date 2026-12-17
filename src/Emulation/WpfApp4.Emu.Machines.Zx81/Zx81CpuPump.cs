using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.ZxCassette;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Zx81;

/// <summary>
/// CPU core handed to the generic <see cref="Machine"/> runner: a Z80 core wrapped with the ZX81's
/// two-tier interrupt pump (unlike the ZX80's HALT-only one, <see cref="Zx80CpuPump"/>):
///
/// <list type="bullet">
/// <item><b>NMI tier</b> (border): while <see cref="Zx81Ula.NmiEnabled"/>, one NMI every 207 T-states
/// — a plain periodic pump, safe here (unlike the ZX80, where an equivalent periodic timer raced the
/// ROM's own HALT loop and was abandoned) because this tier and the INT tier never overlap: the real
/// ROM disables the NMI generator before the content-row loop starts. The accumulator is zeroed
/// while the generator is off, so re-enabling never fires a burst of stale NMIs.</item>
/// <item><b>INT tier</b> (content rows): detects the R register's low-7-bit 0x7F→0x00 wrap (the ULA
/// watches R on the refresh bus; bit 7 sticks from the last LD R,A) and asserts the maskable
/// interrupt line exactly like the real chip. The request is gated on IFF1 and on the core not being
/// in the one-instruction EI shadow — the same gate the core's own interrupt acceptance uses — so
/// the scanline bookkeeping only advances when the ROM's ISR is really about to run (an ungated
/// flush desynchronised glyph rows in the source machine, root-caused there). The line is held for
/// one instruction boundary — long enough for the core to accept it — then released.</item>
/// </list>
///
/// <para><see cref="Zx81Ula.FlushScanline"/> fires with B sampled <i>before</i> the wrap step, since
/// the ROM's own ISR advances B as part of the very step that services this interrupt.</para>
/// </summary>
// perf-reviewed 2026-12-13: per step costs two property reads before the step and two after (B, R,
// IFF1, EI shadow — direct core accessors, no register-snapshot rebuild); the NMI branch is one
// integer compare when the generator is off. Zx81PerformanceTests (Release): hot path allocates 0 B.
// perf-reviewed 2026-12-18: Release 2M steps, baseline -> tape motor check: JP 86.1 -> 76.0 ms,
// IN 97.1 -> 98.4 ms, 0 B. Repeat JP 125.1 -> 134.7 ms, IN 178.9 -> 159.6 ms.
public sealed class Zx81CpuPump : ICpuCore
{
    /// <summary>T-states per TV line (~3.25 MHz / 15,625 lines-per-second PAL rate).</summary>
    public const int CyclesPerLine = 207;

    /// <summary>The vector the IM 1 interrupt reads on the data bus (ignored by IM 1 itself).</summary>
    private const byte ContentInterruptVector = 0xFF;

    private readonly CpuZ80 _cpu;
    private readonly Zx81Ula _ula;
    private readonly ZxCassetteTape? _tape;
    private bool _interruptLatched;

    /// <summary>The ROM's SAVE/LOAD routine span: the deck's motor runs while the PC is inside it.</summary>
    public const ushort CassetteRoutineStart = 0x0340;
    public const ushort CassetteRoutineEnd = 0x03C3;

    public Zx81CpuPump(CpuZ80 cpu, Zx81Ula ula, ZxCassetteTape? tape = null)
    {
        _cpu = cpu;
        _ula = ula;
        _tape = tape;
    }

    public string Name => _cpu.Name;

    public long TotalCycles => _cpu.TotalCycles;

    public bool Halted => _cpu.Halted;

    public uint ProgramCounter => _cpu.ProgramCounter;

    /// <summary>T-states accumulated toward the next 207 T NMI tick; part of the save state (the
    /// bus's snapshot round-trips it through <see cref="Zx81MachineState.NmiCycleAccumulator"/>).</summary>
    public int NmiCycleAccumulator { get; internal set; }

    public void Reset()
    {
        _cpu.Reset();
        _cpu.SetIrq(false);
        _interruptLatched = false;
        NmiCycleAccumulator = 0;
    }

    public CpuStepResult Step()
    {
        // Sample the ROM's row counter and R before the step: the pump's own interrupts may run the
        // ROM's ISR inside the very next step and advance both mid-step (see Zx81Ula.FlushScanline).
        byte rowBefore = _cpu.RegB;
        byte r7Before = (byte)(_cpu.RegR & 0x7F);

        // Playback follows the ROM's LOAD routine. REC+PLAY keeps the motor running through
        // SAVE's calls outside that range; the deck ticks from the runner's device list.
        if (_tape is not null)
        {
            uint pc = _cpu.ProgramCounter;
            _tape.SetMotor(_tape.IsRecording || (pc >= CassetteRoutineStart && pc < CassetteRoutineEnd));
        }

        CpuStepResult result = _cpu.Step();

        // NMI tier: one NMI per TV line while the generator is enabled.
        NmiCycleAccumulator += result.Cycles;
        if (_ula.NmiEnabled)
        {
            while (NmiCycleAccumulator >= CyclesPerLine)
            {
                NmiCycleAccumulator -= CyclesPerLine;
                _cpu.RaiseNmi();
            }
        }
        else
        {
            NmiCycleAccumulator = 0; // don't let a stale accumulator fire a burst of NMIs once re-enabled
        }

        // The INT line is a one-boundary pulse: held from the wrap step until now, the core sampled
        // it at this step's first boundary (IFF1 and the EI shadow were checked when it was raised),
        // so release it regardless of whether that boundary took it.
        if (_interruptLatched)
        {
            _cpu.SetIrq(false);
            _interruptLatched = false;
        }

        // INT tier: the ULA asserts INT on the R wrap, when the core can actually accept it.
        byte r7After = (byte)(_cpu.RegR & 0x7F);
        if (r7Before == 0x7F && r7After == 0x00 && _cpu.Iff1 && !_cpu.InterruptBlockedByEiShadow)
        {
            _cpu.RaiseInterrupt(ContentInterruptVector);
            _interruptLatched = true;
            _ula.FlushScanline(rowBefore);
        }

        return result;
    }

    public CpuSnapshot Capture() => _cpu.Capture();

    public void Restore(CpuSnapshot snapshot) => _cpu.Restore(snapshot);
}
