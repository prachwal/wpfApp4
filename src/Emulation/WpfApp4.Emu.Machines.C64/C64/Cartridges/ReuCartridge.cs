using System.Text.Json;

namespace WpfApp4.Emu.Machines.C64.Cartridges;

/// <summary>Urządzenie w porcie rozszerzeń, które wymaga dostępu DMA do RAM komputera (np. REU). Magistrala woła to przy włożeniu.</summary>
public interface IC64RamClient
{
    void AttachRam(Func<ushort, byte> read, Action<ushort, byte> write);
}

/// <summary>
/// Commodore REU 1700 (128 KB), 1764 (256 KB) i 1750 (512 KB) oraz warianty do 16 MB: rejestry REC w oknie IO2 (<c>$DF00</c>–<c>$DF0A</c>)
/// i transfery DMA C64↔REU (stash, fetch, swap, verify). Transfer wykonuje się natychmiast w chwili zapisu komendy; magistrala odbiera
/// CPU po jednym cyklu za każdy przetworzony bajt.
/// </summary>
public sealed class ReuCartridge : IC64Cartridge, IC64RamClient
{
    /// <summary>Wartość <see cref="HardwareType"/> (spoza zakresu typów CRT).</summary>
    public const int ReuHardwareType = 1000;

    private const byte StatusIrq = 0x80, StatusEndOfBlock = 0x40, StatusFault = 0x20, StatusSize256 = 0x10;
    private const byte CommandExecute = 0x80, CommandAutoload = 0x20, CommandNoFf00 = 0x10, CommandTypeMask = 0x03;
    private const byte MaskInterruptEnable = 0x80, MaskEndOfBlock = 0x40, MaskFault = 0x20;
    private const byte ControlFixC64 = 0x80, ControlFixReu = 0x40;

    private static readonly int[] SupportedSizesKb = [128, 256, 512, 1024, 2048, 4096, 8192, 16384];

    private readonly byte[] _memory;
    private readonly int _addressMask;
    private Func<ushort, byte>? _readRam;
    private Action<ushort, byte>? _writeRam;
    private byte _status;
    private byte _command = CommandNoFf00;
    private ushort _c64Address;
    private ushort _reuAddress;
    private byte _bank;
    private ushort _length = 0xFFFF;
    private byte _mask;
    private byte _control;
    private bool _waitingForFf00;
    private int _dmaCycles;

    public ReuCartridge(int sizeKb)
    {
        if (Array.IndexOf(SupportedSizesKb, sizeKb) < 0)
            throw new ArgumentOutOfRangeException(nameof(sizeKb), $"REU obsługuje rozmiary: {string.Join(", ", SupportedSizesKb)} KB.");
        SizeKb = sizeKb;
        _memory = new byte[sizeKb * 1024];
        _addressMask = _memory.Length - 1;
    }

    public static IReadOnlyList<int> SizesKb => SupportedSizesKb;

    public static bool IsSupportedSize(int sizeKb) => Array.IndexOf(SupportedSizesKb, sizeKb) >= 0;

    public string Name => $"REU {SizeKb} KB";
    public int HardwareType => ReuHardwareType;
    public int SizeKb { get; }
    public bool Game => false;      // brak ROM: /GAME i /EXROM nieaktywne
    public bool Exrom => false;
    public bool Irq => (_status & StatusIrq) != 0;

    /// <summary>Surowa zawartość pamięci REU (do testów i podglądu).</summary>
    public ReadOnlySpan<byte> Memory => _memory;

    /// <summary>Komenda czeka na zapis do $FF00 (bit „FF00 disable” = 0).</summary>
    public bool WaitingForFf00 => _waitingForFf00;

    public void AttachRam(Func<ushort, byte> read, Action<ushort, byte> write)
    {
        _readRam = read ?? throw new ArgumentNullException(nameof(read));
        _writeRam = write ?? throw new ArgumentNullException(nameof(write));
    }

    public byte ReadRoml(ushort offset) => 0xFF;
    public byte ReadRomh(ushort offset) => 0xFF;

    public byte ReadIo2(byte offset)
    {
        switch (offset)
        {
            case 0x00:
                var status = (byte)(_status | (SizeKb >= 256 ? StatusSize256 : 0));
                _status &= 0x1F;               // odczyt kasuje IRQ, koniec bloku i błąd
                return status;
            case 0x01: return _command;
            case 0x02: return (byte)_c64Address;
            case 0x03: return (byte)(_c64Address >> 8);
            case 0x04: return (byte)_reuAddress;
            case 0x05: return (byte)(_reuAddress >> 8);
            case 0x06: return (byte)(_bank | 0xF8);
            case 0x07: return (byte)_length;
            case 0x08: return (byte)(_length >> 8);
            case 0x09: return (byte)(_mask | 0x1F);
            case 0x0A: return (byte)(_control | 0x3F);
            default: return 0xFF;
        }
    }

    public void WriteIo2(byte offset, byte value)
    {
        switch (offset)
        {
            case 0x01:
                _command = (byte)(value & ~CommandExecute);
                if ((value & CommandExecute) == 0) break;
                if ((value & CommandNoFf00) != 0) Execute();
                else _waitingForFf00 = true;
                break;
            case 0x02: _c64Address = (ushort)((_c64Address & 0xFF00) | value); break;
            case 0x03: _c64Address = (ushort)((_c64Address & 0x00FF) | (value << 8)); break;
            case 0x04: _reuAddress = (ushort)((_reuAddress & 0xFF00) | value); break;
            case 0x05: _reuAddress = (ushort)((_reuAddress & 0x00FF) | (value << 8)); break;
            case 0x06: _bank = value; break;
            case 0x07: _length = (ushort)((_length & 0xFF00) | value); break;
            case 0x08: _length = (ushort)((_length & 0x00FF) | (value << 8)); break;
            case 0x09: _mask = (byte)(value & 0xE0); UpdateIrq(); break;
            case 0x0A: _control = (byte)(value & 0xC0); break;
        }
    }

    public void WriteFf00(byte value)
    {
        if (_waitingForFf00) Execute();
    }

    public int TakeDmaCycles()
    {
        var cycles = _dmaCycles;
        _dmaCycles = 0;
        return cycles;
    }

    public void Reset()
    {
        _status = 0;
        _command = CommandNoFf00;
        _c64Address = _reuAddress = 0;
        _bank = 0;
        _length = 0xFFFF;
        _mask = _control = 0;
        _waitingForFf00 = false;
        _dmaCycles = 0;
    }

    public ReuCartridgeState CaptureState() => new(
        ReuCartridgeState.CurrentVersion,
        SizeKb,
        (byte[])_memory.Clone(),
        _status,
        _command,
        _c64Address,
        _reuAddress,
        _bank,
        _length,
        _mask,
        _control,
        _waitingForFf00,
        _dmaCycles);

    public byte[] SerializeState() => JsonSerializer.SerializeToUtf8Bytes(CaptureState());

    public static void ValidateStateSnapshot(ReuCartridgeState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != ReuCartridgeState.CurrentVersion
            || !IsSupportedSize(state.SizeKb)
            || state.Memory is null
            || state.Memory.Length != state.SizeKb * 1024
            || state.DmaCycles < 0)
        {
            throw new ArgumentException("Nieprawidlowy stan kartridza REU.", nameof(state));
        }
    }

    public void ValidateState(ReuCartridgeState state)
    {
        ValidateStateSnapshot(state);
        if (state.SizeKb != SizeKb || state.Memory.Length != _memory.Length)
        {
            throw new ArgumentException("Nieprawidlowy rozmiar stanu kartridza REU.", nameof(state));
        }
    }

    public void RestoreState(ReuCartridgeState state)
    {
        ValidateState(state);
        state.Memory.CopyTo(_memory, 0);
        _status = state.Status;
        _command = state.Command;
        _c64Address = state.C64Address;
        _reuAddress = state.ReuAddress;
        _bank = state.Bank;
        _length = state.Length;
        _mask = state.Mask;
        _control = state.Control;
        _waitingForFf00 = state.WaitingForFf00;
        _dmaCycles = state.DmaCycles;
    }

    public void RestoreSerializedState(ReadOnlySpan<byte> state) =>
        RestoreState(JsonSerializer.Deserialize<ReuCartridgeState>(state)
            ?? throw new ArgumentException("Nieprawidlowy stan kartridza REU.", nameof(state)));

    private void Execute()
    {
        _waitingForFf00 = false;
        if (_readRam is null || _writeRam is null) return;
        var type = _command & CommandTypeMask;
        var autoload = (_command & CommandAutoload) != 0;
        var c64 = (int)_c64Address;
        var reu = (_bank << 16) | _reuAddress;
        var remaining = _length == 0 ? 0x10000 : _length;
        var fixC64 = (_control & ControlFixC64) != 0;
        var fixReu = (_control & ControlFixReu) != 0;
        var fault = false;

        while (remaining > 0)
        {
            var index = reu & _addressMask;
            var c64Address = (ushort)c64;
            switch (type)
            {
                case 0: _memory[index] = _readRam(c64Address); break;                           // stash: C64 → REU
                case 1: _writeRam(c64Address, _memory[index]); break;                           // fetch: REU → C64
                case 2:                                                                          // swap
                    var ram = _readRam(c64Address);
                    _writeRam(c64Address, _memory[index]);
                    _memory[index] = ram;
                    break;
                default: fault = _readRam(c64Address) != _memory[index]; break;                 // verify
            }

            if (!fixC64) c64 = (c64 + 1) & 0xFFFF;
            if (!fixReu) reu = (reu + 1) & 0xFFFFFF;
            remaining--;
            _dmaCycles++;
            if (fault) break;                                                                    // verify zatrzymuje się na pierwszej różnicy
        }

        if (!autoload)
        {
            _c64Address = (ushort)c64;
            _reuAddress = (ushort)reu;
            _bank = (byte)(reu >> 16);
            _length = (ushort)(remaining == 0 ? 1 : remaining);
        }

        _status |= fault ? StatusFault : StatusEndOfBlock;
        UpdateIrq();
    }

    private void UpdateIrq()
    {
        var pending = (_mask & MaskInterruptEnable) != 0
            && (((_mask & MaskEndOfBlock) != 0 && (_status & StatusEndOfBlock) != 0) || ((_mask & MaskFault) != 0 && (_status & StatusFault) != 0));
        _status = (byte)(pending ? _status | StatusIrq : _status & ~StatusIrq);
    }
}
