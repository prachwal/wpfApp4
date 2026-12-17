namespace WpfApp4.Emu.Machines.Msx;

public sealed record MsxMemoryStateSnapshot(byte[] Ram, byte PrimarySlots, byte SecondarySlots, byte[]? Mapper = null);

/// <summary>
/// Sloty MSX1: BIOS w slocie 0, kartridż w slocie 1, slot 2 pusty, slot 3 = RAM
/// (rozszerzony z ROM-em dysku CF-3300: RAM tylko w podslocie 3-0, ROM dysku + FDC w 3-1).
/// Port z personal-003 <c>Msx1MemoryBus</c>; odchylenie: RAM nie w każdym podslocie 3.
/// </summary>
public sealed class MsxMemory : IMsxCartridgePort
{
    private const int PageSize = 16 * 1024;
    private const int BiosSize = 32 * 1024;
    private const int CombinedBiosSize = 48 * 1024;

    private readonly byte[] _bios;
    private readonly byte[]? _diskRom;
    private readonly byte[]? _subRom;
    private readonly bool _msx2;
    private readonly byte[] _mapper = new byte[4];
    private byte _secondary;

    public MsxMemory(byte[] bios, byte[]? diskRom = null, bool msx2 = false, byte[]? subRom = null)
    {
        if (bios.Length is not (BiosSize or CombinedBiosSize))
            throw new ArgumentException("MSX BIOS must be 32 KiB, or 48 KiB with the C-BIOS logo appended.", nameof(bios));
        if (diskRom is not null && diskRom.Length != PageSize)
            throw new ArgumentException("MSX disk ROM must be exactly 16 KiB.", nameof(diskRom));
        if (msx2 && (subRom is null || subRom.Length != PageSize || diskRom is not null))
            throw new ArgumentException("MSX2 requires a 16 KiB sub-ROM and no disk ROM.", nameof(subRom));

        // Indeksowane adresem CPU: logo 48 KB leży pod 0x8000, reszta 0xC000+ to 0xFF.
        _bios = [.. bios];
        _diskRom = diskRom is null ? null : [.. diskRom];
        _subRom = subRom is null ? null : [.. subRom];
        _msx2 = msx2;
        Ram = new byte[msx2 ? 512 * 1024 : 0x10000];
        ResetMapper();
    }

    /// <summary>Rejestr slotów podstawowych (port 0xA8): 2 bity na stronę 16 KB.</summary>
    public byte PrimarySlots { get; set; }

    /// <summary>Rejestr slotów wtórnych (pod 0xFFFF, tylko gdy slot 3 rozszerzony). Odczyt zwraca ~wartość.</summary>
    public byte SecondarySlots => _secondary;

    public bool Expanded => _diskRom is not null || _msx2;

    public IMsxCartridge? Cartridge { get; set; }

    public byte[] Ram { get; }
    public bool IsMsx2 => _msx2;

    public byte ReadMapper(int page) => _msx2 ? (byte)(_mapper[page & 3] | 0xE0) : (byte)0xFF;
    public void WriteMapper(int page, byte value)
    {
        if (_msx2) _mapper[page & 3] = (byte)(value & 31);
    }

    private void ResetMapper()
    {
        _mapper[0] = 3; _mapper[1] = 2; _mapper[2] = 1; _mapper[3] = 0;
    }

    /// <summary>Okno FDC w 3-1 (offset 0..7). Podpina krok 8.</summary>
    public Func<ushort, byte>? DiskRead { get; set; }

    public Action<ushort, byte>? DiskWrite { get; set; }

    public byte Read(ushort address) => SlotOf(address) switch
    {
        0 => address < _bios.Length ? _bios[address] : (byte)0xFF,
        1 => ReadCartridge(address),
        3 => ReadSlot3(address),
        _ => 0xFF,
    };

    public void Write(ushort address, byte value)
    {
        switch (SlotOf(address))
        {
            case 1:
                if (Cartridge is not null && IsCartridgeWindow(address))
                    Cartridge.Write(address, value);
                break;
            case 3:
                WriteSlot3(address, value);
                break;
        }
    }

    public void Insert(IMsxCartridge cartridge) => Cartridge = cartridge ?? throw new ArgumentNullException(nameof(cartridge));

    public void Eject() => Cartridge = null;

    /// <summary>Przycisk RESET: to samo co <see cref="Reset"/>.</summary>
    public void PressReset() => Reset();

    public void Reset()
    {
        Array.Clear(Ram);
        PrimarySlots = 0;
        _secondary = 0;
        ResetMapper();
        Cartridge?.Reset();
    }

    public MsxMemoryStateSnapshot CaptureState() => new(
        (byte[])Ram.Clone(),
        PrimarySlots,
        _secondary, _msx2 ? (byte[])_mapper.Clone() : null);

    public void RestoreState(MsxMemoryStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Ram is null || snapshot.Ram.Length != Ram.Length)
            throw new ArgumentException("MSX memory snapshot must contain 64 KiB of RAM.", nameof(snapshot));

        snapshot.Ram.CopyTo(Ram, 0);
        PrimarySlots = snapshot.PrimarySlots;
        _secondary = snapshot.SecondarySlots;
        if (_msx2)
        {
            if (snapshot.Mapper is not { Length: 4 } || snapshot.Mapper.Any(value => value > 31))
                throw new ArgumentException("MSX2 snapshot must contain four mapper registers.", nameof(snapshot));
            snapshot.Mapper.CopyTo(_mapper, 0);
        }
    }

    private byte SlotOf(ushort address) => (byte)((PrimarySlots >> ((address >> 14) * 2)) & 3);

    private byte SubslotOf(ushort address) => (byte)((_secondary >> ((address >> 14) * 2)) & 3);

    private static bool IsCartridgeWindow(ushort address) => address is >= 0x4000 and < 0xC000;

    private static bool IsFdcWindow(ushort address) => (address & 0x3FC7) is >= 0x3F80 and <= 0x3F87;

    private byte ReadCartridge(ushort address) =>
        Cartridge is not null && IsCartridgeWindow(address) ? Cartridge.Read(address) : (byte)0xFF;

    private byte ReadSlot3(ushort address)
    {
        if (Expanded)
        {
            if (address == 0xFFFF)
                return (byte)~_secondary;

            var sub = SubslotOf(address);
            if (_msx2)
            {
                if (sub == 0) return address < PageSize ? _subRom![address] : (byte)0xFF;
                if (sub == 2) return Ram[(_mapper[address >> 14] << 14) | (address & 0x3FFF)];
                return 0xFF;
            }
            if (sub == 1)
            {
                if (IsFdcWindow(address))
                    return DiskRead?.Invoke((ushort)(address & 7)) ?? 0xFF;
                return address is >= 0x4000 and < 0x8000 ? _diskRom![address - 0x4000] : (byte)0xFF;
            }

            if (sub != 0)
                return 0xFF;
        }

        return Ram[address];
    }

    private void WriteSlot3(ushort address, byte value)
    {
        if (Expanded)
        {
            if (address == 0xFFFF)
            {
                _secondary = value;
                return;
            }

            var sub = SubslotOf(address);
            if (_msx2)
            {
                if (sub == 2) Ram[(_mapper[address >> 14] << 14) | (address & 0x3FFF)] = value;
                return;
            }
            if (sub == 1)
            {
                if (IsFdcWindow(address))
                    DiskWrite?.Invoke((ushort)(address & 7), value);
                return;
            }

            if (sub != 0)
                return;
        }

        Ram[address] = value;
    }
}
