using System.Numerics;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

internal sealed class Cpu80286PortAdapter(IPortBus ports)
{
    private readonly IWordPortBus? _wordPorts = ports as IWordPortBus;
    public byte ReadByte(ushort port) => ports.In(port);
    public ushort ReadWord(ushort port) => _wordPorts?.InWord(port) ?? (ushort)(ports.In(port) | (ports.In(unchecked((ushort)(port + 1))) << 8));
    public void WriteByte(ushort port, byte value) => ports.Out(port, value);
    public void WriteWord(ushort port, ushort value)
    {
        if (_wordPorts is not null) { _wordPorts.OutWord(port, value); return; }
        ports.Out(port, (byte)value);
        ports.Out(unchecked((ushort)(port + 1)), (byte)(value >> 8));
    }
}

internal sealed class OpcodeTable<TKey, TValue>
    where TKey : struct, IBinaryInteger<TKey>
{
    private readonly List<(TKey Mask, TKey Pattern, TValue Handler)> _entries = [];

    // Wynik dopasowania dla kodów 0–255 liczony raz (skan listy przy każdej instrukcji był wąskim gardłem CPU).
    // Stan: 0 = nieznany, 1 = znaleziony, 2 = brak. Czyszczony przy każdej rejestracji.
    private readonly byte[] _cacheState = new byte[256];
    private readonly TValue?[] _cacheHandler = new TValue?[256];

    public void Register(TKey mask, TKey pattern, TValue handler)
    {
        _entries.RemoveAll(entry => entry.Mask == mask && entry.Pattern == pattern);
        _entries.Add((mask, pattern, handler));
        Array.Clear(_cacheState);
        Array.Clear(_cacheHandler);
    }

    public void Register(TKey opcode, TValue handler) => Register(TKey.AllBitsSet, opcode, handler);

    public bool TryResolve(TKey opcode, out TValue? handler)
    {
        var index = int.CreateTruncating(opcode);
        if ((uint)index >= 256) return Scan(opcode, out handler);
        switch (_cacheState[index])
        {
            case 1:
                handler = _cacheHandler[index];
                return true;
            case 2:
                handler = default;
                return false;
        }

        var found = Scan(opcode, out handler);
        _cacheHandler[index] = handler;
        _cacheState[index] = (byte)(found ? 1 : 2);
        return found;
    }

    private bool Scan(TKey opcode, out TValue? handler)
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
