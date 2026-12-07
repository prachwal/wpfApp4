namespace WpfApp4.Emu.Abstractions;

/// <summary>Motorola 68000 function codes FC0-FC2.</summary>
public enum M68kFunctionCode : byte
{
    UserData = 1,
    UserProgram = 2,
    SupervisorData = 5,
    SupervisorProgram = 6,
    CpuSpace = 7
}

/// <summary>Optional 16-bit, big-endian bus used by Motorola 68000 cores.</summary>
public interface IM68kBus : IBus
{
    ushort ReadWordBigEndian(uint address, M68kFunctionCode functionCode);
    void WriteWordBigEndian(uint address, ushort value, M68kFunctionCode functionCode);
    byte ReadByte(uint address, M68kFunctionCode functionCode) => Read(address);
    void WriteByte(uint address, byte value, M68kFunctionCode functionCode) => Write(address, value);
    byte AcknowledgeInterrupt(int level) => 0xFF;
    void OnResetInstruction() { }
    bool ConsumeBusError() => false;
}

/// <summary>Optional direct access to ordinary, contiguous big-endian RAM.</summary>
public interface IDirectBigEndianRamBus : IM68kBus
{
    byte[] DirectRam { get; }
    uint DirectRamEnd { get; }
}
