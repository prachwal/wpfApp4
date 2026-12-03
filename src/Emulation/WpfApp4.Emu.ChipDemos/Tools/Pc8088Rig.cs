using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.ChipDemos.Tools;

/// <summary>
/// Minimalny PC dla dem: 1 MiB RAM, prawdziwy 8088 (<see cref="Cpu8086"/>), PIC 8259 pod 20h/21h (z kaskadą: slave pod A0h/A1h, IRQ2)
/// i dowolne urządzenia portowe dołożone przez <see cref="Map"/>. Przerwania jak w PcBus: po każdym kroku CPU, gdy przyjmuje INTR, cykl INTA w PIC i <see cref="Cpu8086.RaiseInterrupt"/>.
/// </summary>
public sealed class Pc8088Rig : IBus, IPortBus
{
    /// <summary>Gdy CPU stoi na HLT z IF=1, urządzenia biegną porcjami tylu taktów zamiast kroków CPU (szybki przebieg 1 s czasu PC).</summary>
    private const int HaltQuantum = 16;
    private readonly byte[] _ram = new byte[0x100000];
    private readonly List<(ushort Start, ushort End, IPortMapped Device)> _ports = [];
    private readonly List<IPortMapped> _devices = [];
    private readonly CascadedPic8259? _cascade;
    private bool _interruptRaised;

    public Pc8088Rig(bool cascade = false)
    {
        Cpu = new Cpu8086(this, this, is8088: true);
        if (cascade)
        {
            _cascade = new CascadedPic8259();
            Pic = _cascade.Master;
            Slave = _cascade.Slave;
            Map(0x20, 2, _cascade);
            Map(0xA0, 2, _cascade);
        }
        else
        {
            Pic = new Pic8259();
            Map(0x20, 2, Pic);
        }
    }

    public Cpu8086 Cpu { get; }
    public Pic8259 Pic { get; }
    public Pic8259? Slave { get; }
    /// <summary>Takty od utworzenia (kroki CPU i takty przestoju na HLT).</summary>
    public long Cycles { get; private set; }

    /// <summary>Cykl INTA: wektor podany CPU (z kaskadą: wektor slave'a).</summary>
    public event Action<byte>? InterruptAcknowledged;
    /// <summary>Zapis portu przez CPU lub hosta, po przekazaniu do urządzenia.</summary>
    public event Action<ushort, byte>? PortWritten;
    /// <summary>CPU zaczyna wykonywać IRET (CFh pod CS:IP).</summary>
    public event Action? Iret;

    public void Map(ushort basePort, ushort count, IPortMapped device)
    {
        ArgumentNullException.ThrowIfNull(device);
        ArgumentOutOfRangeException.ThrowIfZero(count);
        _ports.Add((basePort, (ushort)(basePort + count - 1), device));
        if (!_devices.Contains(device)) _devices.Add(device);
    }

    public void Load(ushort segment, ushort offset, ReadOnlySpan<byte> code)
    {
        for (var i = 0; i < code.Length; i++) _ram[Physical(segment, (ushort)(offset + i))] = code[i];
    }

    public void SetVector(byte vector, ushort segment, ushort offset)
    {
        var address = vector * 4;
        _ram[address] = (byte)offset; _ram[address + 1] = (byte)(offset >> 8);
        _ram[address + 2] = (byte)segment; _ram[address + 3] = (byte)(segment >> 8);
    }

    public ushort ReadWord(ushort segment, ushort offset) => (ushort)(_ram[Physical(segment, offset)] | (_ram[Physical(segment, (ushort)(offset + 1))] << 8));

    /// <summary>Zgłasza IRQ 0–15 (8–15 tylko z kaskadą) jak linia urządzenia.</summary>
    public void RequestIrq(int irq)
    {
        if (_cascade is not null) _cascade.RequestIrq(irq);
        else Pic.RequestIrq(irq);
    }

    /// <summary>Wykonuje co najmniej <paramref name="cycles"/> taktów; zwraca faktycznie wykonane (ostatnia instrukcja może wyjść poza limit).</summary>
    // perf-reviewed 2026-12-03: pętla kroku CPU demonstracji (per krok, nie per takt maszyny). Bez alokacji: foreach po List i tupli, bez LINQ i zamknięć. Przeniesione 1:1 z wpf-app; brak pomiaru przed/po (narzędzie testowe, nie ścieżka emulacji maszyny).
    public long Run(long cycles)
    {
        long done = 0;
        while (done < cycles)
        {
            int step;
            if (Cpu.Halted && (Cpu.CanAcceptMaskableInterrupt || !Cpu.InterruptsEnabled))
                step = (int)Math.Min(HaltQuantum, cycles - done);
            else
            {
                // Przerwanie przyjęte w INTA (IF=1, bez cienia) CPU obsłuży w tym kroku zamiast instrukcji spod CS:IP.
                if (!_interruptRaised && _ram[Physical(Cpu.CodeSegment, Cpu.InstructionPointer)] == 0xCF) Iret?.Invoke();
                _interruptRaised = false;
                step = Cpu.Step().Cycles;
            }
            done += step;
            Cycles += step;
            foreach (var device in _devices) device.Advance(step);
            if (Cpu.CanAcceptMaskableInterrupt && Acknowledge(out var vector))
            {
                Cpu.RaiseInterrupt(vector);
                _interruptRaised = true;
                InterruptAcknowledged?.Invoke(vector);
            }
        }
        return done;
    }

    public byte Read(uint address) => _ram[address & 0xFFFFF];
    public void Write(uint address, byte value) => _ram[address & 0xFFFFF] = value;

    public byte In(ushort port)
    {
        foreach (var (start, end, device) in _ports)
            if (port >= start && port <= end) return device.In(port);
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        foreach (var (start, end, device) in _ports)
            if (port >= start && port <= end) { device.Out(port, value); break; }
        PortWritten?.Invoke(port, value);
    }

    private bool Acknowledge(out byte vector) => _cascade is not null ? _cascade.TryAcknowledge(out vector) : Pic.TryAcknowledge(out vector);

    private static int Physical(ushort segment, ushort offset) => ((segment << 4) + offset) & 0xFFFFF;
}
