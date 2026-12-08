using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaBusSnapshot(byte[] ChipRam, byte[] SlowRam, AmigaCia8520Snapshot CiaA,
    AmigaCia8520Snapshot CiaB, AmigaCustomSnapshot Custom);

/// <summary>Amiga 500 OCS PAL bus with Kickstart overlay; no direct RAM path while overlay or MMIO is active.</summary>
public sealed class AmigaBus : IM68kBus
{
    public const uint AddressMask = 0x00FF_FFFF;
    public const uint ChipRamStart = 0x000000;
    public const uint SlowRamStart = 0xC00000;
    public const uint CustomStart = 0xDFF000;
    public const uint CiaBStart = 0xBFD000;
    public const uint CiaAStart = 0xBFE000;
    private readonly byte[] _rom;
    private readonly byte[] _chipRam = new byte[AmigaProfile.ChipRamBytes];
    private readonly byte[] _slowRam;
    private bool _busError;

    public AmigaBus(byte[] rom, AmigaProfile profile, AmigaCustomChips custom, AmigaCia8520 ciaA, AmigaCia8520 ciaB)
    {
        ArgumentNullException.ThrowIfNull(rom); ArgumentNullException.ThrowIfNull(profile);
        Custom = custom ?? throw new ArgumentNullException(nameof(custom)); CiaA = ciaA ?? throw new ArgumentNullException(nameof(ciaA)); CiaB = ciaB ?? throw new ArgumentNullException(nameof(ciaB));
        if (rom.Length is not (256 * 1024 or 512 * 1024)) throw new ArgumentException("Kickstart ROM must be 256 or 512 KiB.", nameof(rom));
        if (profile.SlowRamBytes is not (0 or 512 * 1024)) throw new ArgumentOutOfRangeException(nameof(profile));
        _rom = rom.ToArray(); _slowRam = new byte[profile.SlowRamBytes];
        CiaA.IrqChanged = active => Custom.SetInterruptSource(3, active);
        CiaB.IrqChanged = active => Custom.SetInterruptSource(13, active);
        CiaA.SerialOutputEnded = Keyboard.Handshake;
        Reset();
    }

    public AmigaCustomChips Custom { get; }
    public AmigaKeyboard Keyboard { get; } = new();
    /// <summary>Left button on CIA-A PA6 (port 1 fire), right on POTGOR; both read low while pressed.</summary>
    public void SetMouseButtons(bool left, bool right) { CiaA.SetInputs(left ? (byte)0xBF : (byte)0xFF, 0xFF); Custom.RightMouseButton = right; }
    public AmigaCia8520 CiaA { get; }
    public AmigaCia8520 CiaB { get; }
    public byte[] ChipRam => _chipRam;
    public byte[] SlowRam => _slowRam;
    public bool OverlayEnabled => CiaA.OverlayEnabled;
    public int InterruptLevel => Custom.InterruptLevel;

    public byte Read(uint address) => ReadByte(address & AddressMask, M68kFunctionCode.SupervisorData);
    public void Write(uint address, byte value) => WriteByte(address & AddressMask, value, M68kFunctionCode.SupervisorData);
    public byte ReadByte(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address < AmigaProfile.ChipRamBytes) return OverlayEnabled ? _rom[(int)(address % (uint)_rom.Length)] : _chipRam[(int)address];
        if (address is >= SlowRamStart and < 0xC80000) return _slowRam.Length == 0 ? (byte)0xFF : _slowRam[(int)(address - SlowRamStart)];
        if (address is >= 0xF80000 and <= 0xFFFFFF) return _rom[(int)((address - 0xF80000) % (uint)_rom.Length)];
        if (TryCia(address, out AmigaCia8520? cia, out int register, out bool correctLane)) return correctLane ? cia.ReadRegister(register) : (byte)0xFF;
        if (address is >= CustomStart and < 0xDFF200)
        {
            ushort offset = (ushort)(address & 0x1FE);
            ushort value = Custom.ReadRegister(offset);
            return (address & 1) == 0 ? (byte)(value >> 8) : (byte)value;
        }
        return 0xFF;
    }
    public void WriteByte(uint address, byte value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if (address < AmigaProfile.ChipRamBytes) { if (!OverlayEnabled) _chipRam[(int)address] = value; return; }
        if (address is >= SlowRamStart and < 0xC80000) { if (_slowRam.Length != 0) _slowRam[(int)(address - SlowRamStart)] = value; return; }
        if (TryCia(address, out AmigaCia8520? cia, out int register, out bool correctLane)) { if (correctLane) cia.WriteRegister(register, value); return; }
        if (address is >= CustomStart and < 0xDFF200)
        {
            // The 68000 puts a byte on both halves of the data bus and the custom chips ignore the byte strobes.
            Custom.WriteRegister((ushort)(address & 0x1FE), (ushort)((value << 8) | value));
        }
    }
    public ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 1) != 0) { _busError = true; return 0xFFFF; }
        return (ushort)((ReadByte(address, functionCode) << 8) | ReadByte((address + 1) & AddressMask, functionCode));
    }
    public void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode)
    {
        address &= AddressMask;
        if ((address & 1) != 0) { _busError = true; return; }
        if (address is >= CustomStart and < 0xDFF200)
        { Custom.WriteRegister((ushort)(address & 0x1FE), value); return; }
        WriteByte(address, (byte)(value >> 8), functionCode); WriteByte((address + 1) & AddressMask, (byte)value, functionCode);
    }
    public bool ConsumeBusError() { bool pending = _busError; _busError = false; return pending; }
    public byte AcknowledgeInterrupt(int level) => 0xFF; // Custom interrupt sources remain asserted until guest clears INTREQ/CIA ICR.
    public AmigaBusSnapshot Capture() => new((byte[])_chipRam.Clone(), (byte[])_slowRam.Clone(), CiaA.Capture(), CiaB.Capture(), Custom.Capture());
    public void Restore(AmigaBusSnapshot s)
    {
        if (s.ChipRam.Length != _chipRam.Length || s.SlowRam.Length != _slowRam.Length) throw new ArgumentException("Invalid Amiga bus snapshot.", nameof(s));
        s.ChipRam.CopyTo(_chipRam, 0); s.SlowRam.CopyTo(_slowRam, 0); Custom.Restore(s.Custom); CiaA.Restore(s.CiaA); CiaB.Restore(s.CiaB); _busError = false;
    }
    public void Reset()
    {
        Array.Clear(_chipRam); Array.Clear(_slowRam); _busError = false; Custom.Reset(); Custom.Denise.Reset(); CiaA.Reset(); CiaB.Reset(); Keyboard.Reset();
    }
    public void ResetDevices()
    { _busError = false; Custom.Reset(); Custom.Denise.Reset(); CiaA.Reset(); CiaB.Reset(); Keyboard.Reset(); }
    private bool TryCia(uint address, out AmigaCia8520 cia, out int register, out bool correctLane)
    {
        if (address is >= CiaBStart and < 0xBFE000)
        { cia = CiaB; register = (int)(address >> 8) & 0xF; correctLane = (address & 1) == 0; return true; }
        if (address is >= CiaAStart and < 0xBFF000)
        { cia = CiaA; register = (int)(address >> 8) & 0xF; correctLane = (address & 1) != 0; return true; }
        cia = null!; register = 0; correctLane = false; return false;
    }
}
