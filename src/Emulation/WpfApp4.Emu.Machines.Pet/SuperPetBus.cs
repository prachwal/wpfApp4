using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;

namespace WpfApp4.Emu.Machines.Pet;

/// <summary>
/// Płytka SuperPET nad magistralą 8032: 64 KB RAM w oknie 9000h (16 banków po 4 KB), ROM-y Waterloo widoczne tylko dla
/// 6809, ACIA 6551 pod EFF0h, klucz 6702 pod EFE0h i rejestry przełączające procesor (EFF8h), bank (EFFCh) i RAM/ROM (EFFEh).
/// </summary>
public sealed class SuperPetBus : IBus, IDevice, IMachineFrameDisplay<PetFrame>, IAudioStreamSource
{
    public const ushort BankWindow = 0x9000;
    public const ushort BankRegister = 0xEFFC;
    public const ushort SystemRegister = 0xEFF8;
    public const ushort AciaAddress = 0xEFF0;
    public const ushort DongleAddress = 0xEFE0;
    public const ushort RamRomRegister = 0xEFFE;
    private readonly PetBus _pet;
    private readonly byte[] _bankedRam = new byte[0x10000];
    private readonly byte[] _waterlooRom;
    private byte _systemLatch = 0x0B;
    private byte _bankLatch = 0x80;
    private byte _ramRomLatch;
    private bool _cpu6809;
    private bool _ramWriteProtected;
    private readonly SuperPetDongle6702 _dongle = new();

    public SuperPetBus(PetBus pet, ReadOnlyMemory<byte> waterlooRom, Mos6551 acia)
    {
        _pet = pet ?? throw new ArgumentNullException(nameof(pet));
        if (waterlooRom.Length != 0x6000) throw new ArgumentException("Zestaw Waterloo 6809 musi zawierać sześć ROM-ów po 4 KiB (24 KiB).", nameof(waterlooRom));
        _waterlooRom = waterlooRom.ToArray();
        Acia = acia ?? throw new ArgumentNullException(nameof(acia));
        // microAPL przełącza generator na zestaw APL linią CA2; razem z nim zmienia się znaczenie klawiszy.
        pet.Keyboard.Layout = () => !_cpu6809 ? PetKeyboardLayout.Commodore
            : pet.Via.Ca2 ? PetKeyboardLayout.WaterlooApl : PetKeyboardLayout.Waterloo;
    }

    public string Name => "SuperPET memory and I/O";
    public PetBus Pet => _pet;
    public Mos6551 Acia { get; }
    public int SelectedBank => _bankLatch & 15;
    public bool Is6809Active => _cpu6809;

    /// <summary>6809 z zestawem APL (CA2 w stanie wysokim): tak pracuje microAPL.</summary>
    public bool IsAplActive => _cpu6809 && _pet.Via.Ca2;
    public byte SystemLatch => _systemLatch;

    internal void SetCpu6809(bool active)
    {
        _cpu6809 = active;
        _pet.UseAlternateCharacters = active;
    }

    public int Columns => _pet.Columns;

    public int Rows => _pet.Rows;

    public long FrameVersion => _pet.FrameVersion;

    public ReadOnlySpan<byte> TextCells => _pet.TextCells;

    public (int Width, int Height) FrameSize => _pet.FrameSize;

    public long CopyFrameTo(Span<uint> argb) => _pet.CopyFrameTo(argb);

    public int SampleRate => _pet.SampleRate;

    public int ReadSamples(Span<short> destination) => _pet.ReadSamples(destination);

    /// <summary>Odczyt dla debuggera, bez skutków ubocznych.</summary>
    public byte Peek(ushort address)
    {
        if (address is >= 0xEFF0 and <= 0xEFF3) return Acia.Peek((uint)(address - AciaAddress));
        if (address is >= DongleAddress and <= DongleAddress + 3) return _dongle.Read();
        if ((address & 0xF000) == BankWindow) return (_ramRomLatch & 1) == 0 ? _bankedRam[SelectedBank * 0x1000 + (address & 0x0FFF)] : _pet.Peek(address);
        return _cpu6809 && IsWaterlooRom(address) ? ReadWaterlooRom(address) : _pet.Peek(address);
    }

    public SuperPetBusState CaptureState() => new([.. _bankedRam], _systemLatch, _bankLatch, _ramRomLatch, _cpu6809,
        _ramWriteProtected, _dongle.CaptureState(), Acia.CaptureState());

    public void RestoreState(SuperPetBusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.BankedRam?.Length != _bankedRam.Length) throw new ArgumentException("Nieprawidłowy RAM SuperPET w migawce.", nameof(state));
        state.BankedRam.CopyTo(_bankedRam, 0);
        (_systemLatch, _bankLatch, _ramRomLatch, _ramWriteProtected) = (state.SystemLatch, state.BankLatch, state.RamRomLatch, state.RamWriteProtected);
        _dongle.RestoreState(state.Dongle);
        Acia.RestoreState(state.Acia);
        SetCpu6809(state.Cpu6809);
    }

    public byte Read(uint address)
    {
        var a = (ushort)address;
        if (a is >= DongleAddress and <= DongleAddress + 3) return _dongle.Read();
        if (a is >= 0xEFF0 and <= 0xEFF3) return Acia.Read((uint)(a - AciaAddress));
        if ((a & 0xF000) == BankWindow)
        {
            var offset = SelectedBank * 0x1000 + (a & 0x0FFF);
            return (_ramRomLatch & 1) == 0 ? _bankedRam[offset] : _pet.Read(a);
        }
        if (_cpu6809 && IsWaterlooRom(a)) return ReadWaterlooRom(a);
        return _pet.Read(a);
    }

    public void Write(uint address, byte value)
    {
        var a = (ushort)address;
        if (a is >= DongleAddress and <= DongleAddress + 3) { _dongle.Write(value); return; }
        if (a is >= 0xEFF0 and <= 0xEFF3) { Acia.Write((uint)(a - AciaAddress), value); return; }
        if (a is >= 0xEFFC and <= 0xEFFD) { _bankLatch = value; return; }
        if (a is >= 0xEFF8 and <= 0xEFFB)
        {
            if ((_bankLatch & 0x80) == 0) return;
            _systemLatch = value;
            _ramWriteProtected = (value & 2) == 0;
            SetCpu6809((value & 1) == 0);
            return;
        }
        if (a is >= 0xEFFE and <= 0xEFFF) { _ramRomLatch = value; return; }
        if ((a & 0xF000) == BankWindow)
        {
            if ((_ramRomLatch & 1) == 0 && !_ramWriteProtected)
                _bankedRam[SelectedBank * 0x1000 + (a & 0x0FFF)] = value;
            return;
        }
        if (_cpu6809 && IsWaterlooRom(a)) return;
        _pet.Write(a, value);
    }

    public void Reset()
    {
        _pet.Reset();
        Array.Clear(_bankedRam);
        _systemLatch = 0x0B;
        _bankLatch = 0x80;
        _ramRomLatch = 0;
        SetCpu6809(false);
        _ramWriteProtected = false;
        _dongle.Reset();
        Acia.Reset();
    }

    public void Advance(long cycles) => _pet.Advance(cycles);

    private static bool IsWaterlooRom(ushort address) => address is >= 0xA000 and < 0xE800 or >= 0xF000;

    private byte ReadWaterlooRom(ushort address)
    {
        var offset = address < 0xE800 ? address - 0xA000 : 0x5000 + address - 0xF000;
        return _waterlooRom[offset];
    }
}

public sealed record SuperPetBusState(
    byte[] BankedRam, byte SystemLatch, byte BankLatch, byte RamRomLatch, bool Cpu6809, bool RamWriteProtected,
    SuperPetDongleState Dongle, Mos6551State Acia);
