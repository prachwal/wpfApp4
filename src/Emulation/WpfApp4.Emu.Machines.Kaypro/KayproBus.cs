using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Z80Pio;
using WpfApp4.Emu.Devices.Z80Sio;

namespace WpfApp4.Emu.Machines.Kaypro;

/// <summary>
/// Kaypro II / 4 memory and I/O bus: 64 KB RAM + 2 KB boot ROM + 80×24 video RAM (<c>$3000–$3BFF</c>)
/// bank-switched via system port <c>0x1C</c> bit 7, Z80 SIO/PIO, WD1793 FDC, parallel printer, and bell.
/// </summary>
public sealed class KayproBus : IBus, IPortBus, IDevice, IAudioStreamSource
{
    public const uint VideoStart = 0x3000;
    public const uint VideoEnd = 0x3BFF;
    public const byte SystemPort = 0x1C;
    public const byte RomBankBit = 0x80;

    // System port 1Ch as the 81-149C ROM uses it: the disk routines (from $0364 in RAM) set and clear bit 5 around a delay, which is
    // the drive motor (low = on); the bell is bit 6 (BIT 6 / SET 6 from $0416); the LIST routines (from $05EA) read the printer's
    // ready flag from bit 3 and pulse bit 4 as the strobe after putting the byte on port 08h.
    private const byte PrinterReadyBit = 0x08;
    private const byte PrinterStrobeBit = 0x10;
    private const byte MotorOffBit = 0x20;

    private readonly byte[] _ram = new byte[ushort.MaxValue + 1];
    private readonly byte[] _rom;
    private IInterruptible? _cpu;
    private byte _systemPort = RomBankBit | 0x04;
    private bool _lastNmi;

    public KayproBus(
        ReadOnlySpan<byte> rom,
        KayproVideo video,
        KayproKeyboard keyboard,
        KayproSioEndpoint serial,
        KayproParallelPrinter printer,
        Z80Sio sio,
        Z80Pio pioGeneral,
        Z80Pio pioSystem,
        Wd1793 fdc,
        KayproBell bell)
    {
        if (rom.Length is not (KayproMachine.RomSize or KayproMachine.Kaypro4RomSize))
        {
            throw new ArgumentException("Kaypro boot ROM must be 2048 or 4096 bytes.", nameof(rom));
        }

        _rom = rom.ToArray();
        Video = video ?? throw new ArgumentNullException(nameof(video));
        Keyboard = keyboard ?? throw new ArgumentNullException(nameof(keyboard));
        Serial = serial ?? throw new ArgumentNullException(nameof(serial));
        Printer = printer ?? throw new ArgumentNullException(nameof(printer));
        Sio = sio ?? throw new ArgumentNullException(nameof(sio));
        PioGeneral = pioGeneral ?? throw new ArgumentNullException(nameof(pioGeneral));
        PioSystem = pioSystem ?? throw new ArgumentNullException(nameof(pioSystem));
        Fdc = fdc ?? throw new ArgumentNullException(nameof(fdc));
        Bell = bell ?? throw new ArgumentNullException(nameof(bell));
    }

    public string Name => "Kaypro II bus";

    public int SampleRate => Bell.SampleRate;

    public bool RomBankSelected => (_systemPort & RomBankBit) != 0;

    public byte SystemPortValue => _systemPort;

    public bool LastNmi => _lastNmi;

    public KayproVideo Video { get; }

    public KayproKeyboard Keyboard { get; }

    public KayproSioEndpoint Serial { get; }

    public KayproParallelPrinter Printer { get; }

    public KayproParallelPrinter ParallelPrinter => Printer;

    public Z80Sio Sio { get; }

    public Z80Pio PioGeneral { get; }

    public Z80Pio PioSystem { get; }

    public Wd1793 Fdc { get; }

    public KayproBell Bell { get; }

    public void AttachCpu(IInterruptible cpu) => _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

    public int ReadSamples(Span<short> destination) => Bell.ReadSamples(destination);

    /// <summary>
    /// Video RAM at <c>$3000–$3BFF</c> is mapped when ROM bank (bit 7 of port <c>0x1C</c>) is active;
    /// otherwise <c>$0000–$FFFF</c> accesses 64 KB main RAM.
    /// </summary>
    private bool VideoMapped(uint address) => RomBankSelected && address is >= VideoStart and <= VideoEnd;

    public byte Read(uint address)
    {
        if (address > ushort.MaxValue)
        {
            return 0xFF;
        }

        if (VideoMapped(address))
        {
            return Video.Read(address - VideoStart);
        }

        if (RomBankSelected && address < _rom.Length)
        {
            return _rom[address];
        }

        return _ram[address];
    }

    public void Write(uint address, byte value)
    {
        if (address > ushort.MaxValue)
        {
            return;
        }

        if (VideoMapped(address))
        {
            Video.Write(address - VideoStart, value);
        }
        else
        {
            _ram[address] = value;
        }
    }

    public byte In(ushort port)
    {
        byte decoded = (byte)port;
        return decoded switch
        {
            >= 0x04 and <= 0x07 => Sio.In((ushort)(decoded - 0x04)),
            >= 0x08 and <= 0x0B => PioGeneral.In(PioRegister(decoded - 0x08)),
            >= 0x10 and <= 0x13 => Fdc.In((ushort)(decoded - 0x10)),
            SystemPort => (byte)((_systemPort & ~PrinterReadyBit) | (Printer.Busy ? 0 : PrinterReadyBit)),
            >= 0x1D and <= 0x1F => PioSystem.In(PioRegister(decoded - SystemPort)),
            _ => 0xFF
        };
    }

    public void Out(ushort port, byte value)
    {
        byte decoded = (byte)port;
        switch (decoded)
        {
            case 0x08:
                Printer.WriteData(value);
                break;
            case >= 0x04 and <= 0x07:
                Sio.Out((ushort)(decoded - 0x04), value);
                break;
            case >= 0x08 and <= 0x0B:
                PioGeneral.Out(PioRegister(decoded - 0x08), value);
                break;
            case >= 0x10 and <= 0x13:
                Fdc.Out((ushort)(decoded - 0x10), value);
                break;
            case SystemPort:
                Printer.SetStrobe((value & PrinterStrobeBit) != 0);
                ApplySystemPortLines(value);
                break;
            case >= 0x1D and <= 0x1F:
                PioSystem.Out(PioRegister(decoded - SystemPort), value);
                break;
        }
    }

    public byte[] CaptureRam() => (byte[])_ram.Clone();

    public void RestoreState(ReadOnlySpan<byte> ram, byte systemPort, bool lastNmi)
    {
        if (ram.Length != _ram.Length)
        {
            throw new ArgumentException($"RAM snapshot must be {_ram.Length} bytes.", nameof(ram));
        }

        ram.CopyTo(_ram);
        ApplySystemPortLines(systemPort);
        _lastNmi = lastNmi;
    }

    // Kaypro wires PIO A/B to A1 and control/data to A0.
    private static ushort PioRegister(int offset) => (ushort)(((offset & 1) << 1) | ((offset & 2) >> 1));

    private void ApplySystemPortLines(byte value)
    {
        _systemPort = value;
        // Port 1Ch: bit 0 selects drive A, bit 1 selects drive B; neither set keeps the previous selection.
        if ((value & 0x02) != 0)
        {
            Fdc.SelectedDrive = 1;
        }
        else if ((value & 0x01) != 0)
        {
            Fdc.SelectedDrive = 0;
        }

        Fdc.SelectedSide = (value & 0x04) == 0 ? 1 : 0;
        Fdc.MotorOn = (value & MotorOffBit) == 0;
    }

    public void Reset()
    {
        Array.Clear(_ram);
        _systemPort = RomBankBit | 0x04;
        _lastNmi = false;
        Video.Reset();
        Keyboard.Reset();
        Serial.Reset();
        Printer.Reset();
        Bell.Reset();
        Sio.Reset();
        PioGeneral.Reset();
        PioSystem.Reset();
        Fdc.Reset();
    }

    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (cycles == 0)
        {
            return;
        }

        Fdc.Advance(cycles);
        // Kaypro gates the FDC request with the Z80 HALT output.
        bool nmi = _cpu is ICpuCore { Halted: true } && (Fdc.Drq || Fdc.InterruptRequest);
        if (nmi && !_lastNmi)
        {
            _cpu?.RaiseNmi();
        }

        _lastNmi = nmi;
        Sio.Advance(cycles);
        PioGeneral.Advance(cycles);
        PioSystem.Advance(cycles);
        Keyboard.Advance(cycles);
        Serial.Advance(cycles);
        Printer.Advance(cycles);
        Bell.Advance(cycles);
    }
}
