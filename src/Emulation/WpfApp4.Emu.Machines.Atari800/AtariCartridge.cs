using System.Buffers.Binary;
using System.Security.Cryptography;

namespace WpfApp4.Emu.Machines.Atari800;

public enum AtariCartridgeSlot { Left, Right }

public sealed record AtariCartridgeStateSnapshot(
    int Type, string RomSha256, int Bank, bool Enabled,
    bool CombinedBanks, int CombinedFirst, int CombinedSecond);

public interface IAtariCartridgePort
{
    bool IsXl { get; }
    IAtariCartridge? GetCartridge(AtariCartridgeSlot slot);
    void Insert(IAtariCartridge cartridge);
    void Eject(AtariCartridgeSlot slot);
    void PressReset();
    void RestartAfterCartridgeChange();
}

public interface IAtariCartridge
{
    int Type { get; }
    string Name { get; }
    int Size { get; }
    AtariCartridgeSlot Slot { get; }
    bool ClaimsAddress(ushort address);
    byte Read(ushort address);
    byte? ReadCctl(ushort address) => null;
    void Write(ushort address, byte value);
    void Access(ushort address);
    void Reset();
    AtariCartridgeStateSnapshot CaptureState();
    void RestoreState(AtariCartridgeStateSnapshot state);
}

/// <summary>Wczytuje pliki Atari CART oraz surowe obrazy ROM.</summary>
public static class AtariCartridgeImage
{
    public static IAtariCartridge Load(string path, AtariCartridgeSlot slot = AtariCartridgeSlot.Left)
    {
        var file = path;
        int? forced = null;
        var marker = path.LastIndexOf("?type=", StringComparison.OrdinalIgnoreCase);
        if (marker >= 0)
        {
            file = path[..marker];
            if (!int.TryParse(path[(marker + 6)..], out var type))
                throw new ArgumentException($"Nieprawidłowy typ kartridża w '{path}'.", nameof(path));
            forced = type;
        }
        var image = File.ReadAllBytes(file);
        if (Path.GetExtension(file).Equals(".car", StringComparison.OrdinalIgnoreCase) && !image.AsSpan().StartsWith("CART"u8))
            throw new InvalidDataException($"{Path.GetFileName(file)}: plik .car nie zawiera nagłówka CART.");
        return Create(image, Path.GetFileNameWithoutExtension(file), slot, forced);
    }

    public static IAtariCartridge Create(byte[] image, string name, AtariCartridgeSlot slot = AtariCartridgeSlot.Left, int? forcedType = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        var type = forcedType;
        var offset = 0;
        if (image.AsSpan().StartsWith("CART"u8))
        {
            if (image.Length < 16) throw new InvalidDataException($"{name}: nagłówek CART jest krótszy niż 16 bajtów.");
            var rawType = BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(4, 4));
            if (rawType > int.MaxValue) throw new InvalidDataException($"{name}: typ kartridża CART {rawType} nie jest obsługiwany.");
            type = (int)rawType;
            var expected = BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(8, 4));
            offset = 16;
            uint sum = 0;
            foreach (var value in image.AsSpan(offset)) sum += value;
            if (sum != expected) throw new InvalidDataException($"{name}: suma kontrolna CART jest niezgodna (oczekiwano 0x{expected:X8}, obliczono 0x{sum:X8}).");
        }
        else if (type is null)
        {
            type = image.Length switch
            {
                2 * 1024 when slot == AtariCartridgeSlot.Right => throw new InvalidDataException($"{name}: surowy ROM 2 KB nie jest obsługiwany w prawym slocie."),
                4 * 1024 when slot == AtariCartridgeSlot.Right => 59,
                8 * 1024 when slot == AtariCartridgeSlot.Right => 21,
                16 * 1024 when slot == AtariCartridgeSlot.Right => throw new InvalidDataException($"{name}: surowy ROM 16 KB nie jest obsługiwany w prawym slocie."),
                2 * 1024 => 57, 4 * 1024 => 58, 8 * 1024 => 1, 16 * 1024 => 2,
                _ => throw new InvalidDataException($"{name}: surowy ROM {image.Length / 1024} KB jest niejednoznaczny. Użyj pliku .car lub dopisz ?type=<id>.")
            };
        }
        var id = type!.Value;
        var payload = image.AsSpan(offset).ToArray();
        return AtariRomCartridge.Create(payload, name, id, slot);
    }
}

internal sealed class AtariRomCartridge : IAtariCartridge
{
    private readonly byte[] _rom;
    private readonly int _windowStart;
    private readonly int _windowSize;
    private readonly int _bankSize;
    private readonly int _fixedBank;
    private readonly int _mode;
    private int _bank;
    private bool _combinedBanks;
    private int _combinedFirst;
    private int _combinedSecond;
    private bool _enabled = true;

    private AtariRomCartridge(byte[] rom, string name, int type, AtariCartridgeSlot slot, int start, int window, int bankSize, int mode, int fixedBank = -1)
    {
        _rom = rom; Name = name; Type = type; Slot = slot; _windowStart = start;
        _windowSize = window; _bankSize = bankSize; _mode = mode; _fixedBank = fixedBank;
        if (type == 67) _bank = -1;
    }

    public int Type { get; }
    public string Name { get; }
    public int Size => _rom.Length;
    public AtariCartridgeSlot Slot { get; }
    public bool ClaimsAddress(ushort address) => _enabled && address >= _windowStart && address < _windowStart + _windowSize;

    public byte Read(ushort address)
    {
        if (!ClaimsAddress(address)) return 0xFF;
        var within = address - _windowStart;
        if (Type == 57 && within < 0x1800 || Type is 58 or 59 && within < 0x1000) return 0xFF;
        if (Type == 57) return _rom[within - 0x1800];
        if (Type is 58 or 59) return _rom[within - 0x1000];
        if (Type == 67 && within < _bankSize && _bank < 0 || _mode == 5 && within < _bankSize && _bank < 0) return 0xFF;
        if (_mode == 5 && within < _bankSize && _combinedBanks)
        {
            return (byte)(_rom[_combinedFirst * _bankSize + within % _bankSize] & _rom[_combinedSecond * _bankSize + within % _bankSize]);
        }
        var bank = _mode switch
        {
            1 when within >= _bankSize => _fixedBank,
            1 => _bank,
            2 when within >= _bankSize => _fixedBank,
            2 => _bank,
            3 => _bank,
            4 => _bank,
            5 when within >= _bankSize => _fixedBank,
            5 => _bank,
            _ => 0,
        };
        return _rom[(bank * _bankSize) + (within % _bankSize)];
    }

    public void Write(ushort address, byte value)
    {
        if (address is < 0xD500 or > 0xD5FF) return;
        var low = address & 0xFF;
        switch (_mode)
        {
            case 1: // XEGS: 8 KB switchable lower bank, fixed upper bank.
                _enabled = Type is < 33 or > 38 || (value & 0x80) == 0;
                _bank = Type == 67 ? (value & 8) != 0 ? value & 7 : -1 : value % (_rom.Length / _bankSize);
                break;
            case 2: // DB: bank on D5xx low two bits.
                _bank = low & 3;
                break;
            case 3: // MegaCart: switch 16 KB window, optional disable bit.
                _enabled = (value & 0x80) == 0;
                _bank = value & ((_rom.Length / _bankSize) - 1);
                break;
        }
    }

    public void Access(ushort address)
    {
        if (address is < 0xD500 or > 0xD5FF) return;
        var low = address & 0xFF;
        switch (_mode)
        {
            case 4:
                var bankCommand = low & (Type == 76 ? 0x0B : 0x0F);
                _enabled = (bankCommand & 8) == 0;
                if (_enabled) _bank = bankCommand % (_rom.Length / _bankSize);
                break;
            case 2:
                _bank = low & 3;
                break;
            case 5:
                _combinedBanks = false;
                var ossCommand = address & 0x0F;
                if (Type == 44)
                {
                    var a3 = (ossCommand & 8) != 0;
                    var a0 = (ossCommand & 1) != 0;
                    _enabled = !a3 || a0;
                    _bank = a3 ? 0 : 1;
                }
                else if (Type == 15)
                {
                    var a3 = (ossCommand & 8) != 0;
                    var a0 = (ossCommand & 1) != 0;
                    _enabled = !a3 || a0;
                    _bank = a3 ? 2 : a0 ? 3 : 1;
                }
                else
                {
                    _enabled = (ossCommand & 8) == 0;
                    _combinedBanks = ossCommand is 1 or 5;
                    _combinedFirst = ossCommand == 5 ? 1 : 0;
                    _combinedSecond = ossCommand == 1 ? (Type == 3 ? 1 : 2) : 2;
                    _bank = ossCommand switch
                    {
                        0 => 0,
                        1 or 5 => 0,
                        3 or 7 => Type == 3 ? 1 : 2,
                        4 => Type == 3 ? 2 : 1,
                        2 or 6 => -1,
                        _ => 0
                    };
                }
                break;
        }
    }

    public void Reset()
    {
        _enabled = true;
        _bank = Type == 67 ? -1 : 0;
        _combinedBanks = false;
        _combinedFirst = _combinedSecond = 0;
    }

    public AtariCartridgeStateSnapshot CaptureState() => new(
        Type, Convert.ToHexString(SHA256.HashData(_rom)), _bank, _enabled,
        _combinedBanks, _combinedFirst, _combinedSecond);

    public void RestoreState(AtariCartridgeStateSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _bank = state.Bank;
        _enabled = state.Enabled;
        _combinedBanks = state.CombinedBanks;
        _combinedFirst = state.CombinedFirst;
        _combinedSecond = state.CombinedSecond;
    }

    internal static AtariRomCartridge Create(byte[] rom, string name, int type, AtariCartridgeSlot slot)
    {
        var (size, start, window, bank, mode, fixedBank) = type switch
        {
            1 => (8192, 0xA000, 8192, 8192, 0, -1),
            2 => (16384, 0x8000, 16384, 16384, 0, -1),
            57 => (2048, 0xA000, 8192, 2048, 0, -1),
            58 => (4096, 0xA000, 8192, 4096, 0, -1),
            21 => (8192, 0x8000, 8192, 8192, 0, -1),
            59 => (4096, 0x8000, 8192, 4096, 0, -1),
            53 => (8192, 0x8000, 8192, 8192, 0, -1),
            5 => (32768, 0x8000, 16384, 8192, 2, 3),
            12 or 13 or 14 or 23 or 24 or 25 or 67 or 33 or 34 or 35 or 36 or 37 or 38 =>
                (Expected(type), 0x8000, 16384, 8192, 1, (Expected(type) / 8192) - 1),
            >= 26 and <= 32 or 64 => (Expected(type), 0x8000, 16384, 16384, 3, -1),
            3 or 15 or 44 or 45 => (type == 44 ? 8192 : 16384, 0xA000, 8192, 4096, 5, type is 3 or 45 ? 3 : 0),
            8 or 22 or 76 => (Expected(type), 0xA000, 8192, 8192, 4, -1),
            _ => throw new InvalidDataException($"Nieobsługiwany typ kartridża Atari {type}; typy Atari 5200 i niezaimplementowane mappery nie są obsługiwane.")
        };
        if (type is 21 or 59 && slot != AtariCartridgeSlot.Right)
            throw new InvalidDataException($"Typ kartridża {type} jest przeznaczony do prawego slotu Atari 800.");
        if (slot == AtariCartridgeSlot.Right && type is not (21 or 59))
            throw new InvalidDataException($"Typ kartridża {type} nie jest obsługiwany w prawym slocie Atari 800.");
        if (rom.Length != size)
            throw new InvalidDataException($"{name}: kartridż typu {type} wymaga {size / 1024} KB, otrzymano {rom.Length / 1024} KB.");
        return new AtariRomCartridge(rom, name, type, slot, start, window, bank, mode, fixedBank);
    }

    private static int Expected(int type) => type switch
    {
        8 => 65536, 22 => 32768, 76 => 16384,
        12 or 33 => 32768, 13 or 34 or 67 => 65536, 14 or 35 => 131072,
        23 or 36 => 262144, 24 or 37 => 524288, 25 or 38 => 1048576,
        >= 26 and <= 32 => 16384 << (type - 26), 64 => 2097152,
        _ => throw new NotSupportedException($"Nieobsługiwany typ kartridża Atari {type}.")
    };
}
