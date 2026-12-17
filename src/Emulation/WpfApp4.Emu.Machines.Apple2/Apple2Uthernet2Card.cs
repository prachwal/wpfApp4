using WpfApp4.Emu.Devices.Network;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Uthernet II (WIZnet W5100) Ethernet interface card for Apple II slot 3, gated by HostNetworkGate.</summary>
public sealed class Apple2Uthernet2Card : IApple2ExpansionCard
{
    public const int Slot = 3;
    public const int AddressSpaceSize = 0x8000; // W5100 32 KiB register + TX/RX buffer space

    private readonly byte[] _memory = new byte[AddressSpaceSize];
    private readonly HostNetworkGate? _gate;
    private byte _modeRegister;
    private ushort _indirectAddress;

    public Apple2Uthernet2Card(HostNetworkGate? gate = null)
    {
        _gate = gate;
        Reset();
    }

    public string Name => "Uthernet II (W5100, slot 3)";
    public bool HasSlotRom => false;
    public bool HasExpansionRom => false;
    public bool NetworkConsentGranted => _gate?.Consent.Granted ?? false;
    public byte ModeRegister => _modeRegister;
    public ushort IndirectAddress => _indirectAddress;

    public byte ReadIo(uint offset)
    {
        switch (offset & 0x0F)
        {
            case 0x04: // MR (Mode Register)
                return _modeRegister;
            case 0x05: // IDM_AR0 (Address High)
                return (byte)(_indirectAddress >> 8);
            case 0x06: // IDM_AR1 (Address Low)
                return (byte)(_indirectAddress & 0xFF);
            case 0x07: // IDM_DR (Data Register)
            {
                byte value = ReadInternal(_indirectAddress);
                if ((_modeRegister & 0x02) != 0) _indirectAddress = (ushort)((_indirectAddress + 1) & 0x7FFF);
                return value;
            }
            default:
                return 0xFF;
        }
    }

    public void WriteIo(uint offset, byte value)
    {
        switch (offset & 0x0F)
        {
            case 0x04: // MR
                if ((value & 0x80) != 0)
                {
                    Reset();
                    return;
                }
                _modeRegister = (byte)(value & 0x7F);
                break;
            case 0x05: // IDM_AR0
                _indirectAddress = (ushort)((_indirectAddress & 0x00FF) | ((value & 0x7F) << 8));
                break;
            case 0x06: // IDM_AR1
                _indirectAddress = (ushort)((_indirectAddress & 0x7F00) | value);
                break;
            case 0x07: // IDM_DR
                WriteInternal(_indirectAddress, value);
                if ((_modeRegister & 0x02) != 0) _indirectAddress = (ushort)((_indirectAddress + 1) & 0x7FFF);
                break;
        }
    }

    public byte ReadRom(uint offset) => 0xFF;
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }

    public void Reset()
    {
        Array.Clear(_memory);
        _modeRegister = 0x03; // Indirect Bus I/F + Auto-Increment enabled
        _indirectAddress = 0;
        // Default W5100 RTR = 0x07D0 (2000 * 100us), RCR = 0x08
        _memory[0x0017] = 0x07;
        _memory[0x0018] = 0xD0;
        _memory[0x0019] = 0x08;
    }

    public void Advance(long cycles) { }

    private byte ReadInternal(ushort address)
    {
        int masked = address & 0x7FFF;
        // Socket n Status Register (Sn_SR at 0x0403, 0x0503, 0x0603, 0x0703): stays SOCK_CLOSED (0x00) without consent.
        if ((masked & 0xFCFF) == 0x0403 && !NetworkConsentGranted) return 0x00;
        return _memory[masked];
    }

    private void WriteInternal(ushort address, byte value)
    {
        int masked = address & 0x7FFF;
        // Socket Command Register (Sn_CR at 0x0401..0x0701): gated when HostNetworkGate has no consent.
        if ((masked & 0xFCFF) == 0x0401 && value != 0 && !NetworkConsentGranted)
        {
            _memory[masked] = 0x00;
            return;
        }
        _memory[masked] = value;
    }
}
