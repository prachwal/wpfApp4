using System.Numerics;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086;

internal sealed class Cpu8086PortAdapter(IPortBus ports)
{
    public byte ReadByte(ushort port) => ports.In(port);
    public ushort ReadWord(ushort port) => (ushort)(ports.In(port) | (ports.In(unchecked((ushort)(port + 1))) << 8));
    public void WriteByte(ushort port, byte value) => ports.Out(port, value);
    public void WriteWord(ushort port, ushort value)
    {
        ports.Out(port, (byte)value);
        ports.Out(unchecked((ushort)(port + 1)), (byte)(value >> 8));
    }
}

internal sealed class OpcodeTable<TKey, TValue>
    where TKey : struct, IBinaryInteger<TKey>
{
    private readonly List<(TKey Mask, TKey Pattern, TValue Handler)> _entries = [];

    public void Register(TKey mask, TKey pattern, TValue handler)
    {
        _entries.RemoveAll(entry => entry.Mask == mask && entry.Pattern == pattern);
        _entries.Add((mask, pattern, handler));
    }

    public void Register(TKey opcode, TValue handler) => Register(TKey.AllBitsSet, opcode, handler);

    public bool TryResolve(TKey opcode, out TValue? handler)
    {
        for (var index = _entries.Count - 1; index >= 0; index--)
        {
            var entry = _entries[index];
            if ((opcode & entry.Mask) != entry.Pattern) continue;
            handler = entry.Handler;
            return true;
        }

        handler = default;
        return false;
    }
}
