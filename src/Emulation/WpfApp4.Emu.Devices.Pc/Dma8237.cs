using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>8237 address/count registers and verify transfers used for PC DRAM refresh.</summary>
public sealed class Dma8237 : IPortMapped
{
    private readonly ushort[] _address = new ushort[4], _count = new ushort[4];
    private readonly ushort[] _baseAddress = new ushort[4], _baseCount = new ushort[4];
    private readonly byte[] _mode = new byte[4];
    private readonly bool[] _blockTransferActive = new bool[4], _singleRequestConsumed = new bool[4], _serviceActive = new bool[4];
    private byte _command, _terminalCount, _request, _mask = 0x0F;
    private byte _dreq;
    private bool _highByte;
    private int _priorityBase = 3;

    public string Name => "Intel 8237 DMA";

    public byte In(ushort port)
    {
        if (port < 8)
        {
            var value = (port & 1) == 0 ? _address[port / 2] : _count[port / 2];
            var result = (byte)(value >> (_highByte ? 8 : 0));
            _highByte = !_highByte;
            return result;
        }
        if (port == 8)
        {
            var status = (byte)(_terminalCount | ((_request | _dreq) << 4));
            _terminalCount = 0;
            return status;
        }
        return port == 0x0D ? (byte)0 : (byte)0xFF;
    }

    public void Out(ushort port, byte value)
    {
        if (port < 8)
        {
            var channel = port / 2;
            var registers = (port & 1) == 0 ? _address : _count;
            var bases = (port & 1) == 0 ? _baseAddress : _baseCount;
            _blockTransferActive[channel] = false;
            _singleRequestConsumed[channel] = false;
            registers[channel] = _highByte
                ? (ushort)((registers[channel] & 0xFF) | (value << 8))
                : (ushort)((registers[channel] & 0xFF00) | value);
            bases[channel] = registers[channel];
            _highByte = !_highByte;
            return;
        }
        var bit = (byte)(1 << (value & 3));
        switch (port)
        {
            case 8: _command = value; break;
            case 9:
                var wasRequested = (_request & bit) != 0;
                _request = (value & 4) != 0 ? (byte)(_request | bit) : (byte)(_request & ~bit);
                if ((value & 4) == 0 || !wasRequested) _singleRequestConsumed[value & 3] = false;
                if ((value & 4) == 0 && (_dreq & bit) == 0 && ((_mode[value & 3] >> 6) & 3) == 0) EndService(value & 3);
                break;
            case 0x0A: _mask = (value & 4) != 0 ? (byte)(_mask | bit) : (byte)(_mask & ~bit); break;
            case 0x0B: _mode[value & 3] = value; break;
            case 0x0C: _highByte = false; break;
            case 0x0D: Reset(); break;
            case 0x0E: _mask = 0; break;
            case 0x0F: _mask = (byte)(value & 0x0F); break;
        }
    }

    public void RequestVerifyTransfer(int channel) => TryNextAddress(channel, out _, out _);

    public void SetDreq(int channel, bool asserted)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 3);
        var bit = (byte)(1 << channel);
        var wasAsserted = (_dreq & bit) != 0;
        _dreq = asserted ? (byte)(_dreq | bit) : (byte)(_dreq & ~bit);
        if (wasAsserted != asserted) _singleRequestConsumed[channel] = false;
        if (!asserted && (_request & bit) == 0 && ((_mode[channel] >> 6) & 3) == 0) EndService(channel);
    }

    /// <summary>Executes one transfer only when the programmed mode and DREQ/software request state allow it.</summary>
    public bool TryNextTransfer(int channel, out ushort address, out bool terminalCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 3);
        var mode = (_mode[channel] >> 6) & 3;
        var requested = ((_dreq | _request) & (1 << channel)) != 0;
        var activeBlock = mode == 2 && _blockTransferActive[channel];
        if (mode == 3 || (_command & 4) != 0 || (_mask & (1 << channel)) != 0 || (!requested && !activeBlock) || (mode == 1 && _singleRequestConsumed[channel]))
        {
            address = _address[channel];
            terminalCount = false;
            return false;
        }

        if (mode == 2 && requested) _blockTransferActive[channel] = true;
        var transferred = TryNextAddress(channel, out address, out terminalCount);
        if (transferred && mode == 1)
        {
            _singleRequestConsumed[channel] = true;
            _request &= (byte)~(1 << channel);
            if ((_command & 0x10) != 0) _priorityBase = channel;
        }
        if (transferred && mode != 1) _serviceActive[channel] = true;
        if (terminalCount)
        {
            _blockTransferActive[channel] = false;
            _singleRequestConsumed[channel] = false;
            EndService(channel);
        }
        return transferred;
    }

    public bool TryNextTransfer(out int channel, out ushort address, out bool terminalCount)
    {
        for (var offset = 1; offset <= 4; offset++)
        {
            var candidate = (_priorityBase + offset) & 3;
            if (!TryNextTransfer(candidate, out address, out terminalCount)) continue;
            channel = candidate;
            return true;
        }
        channel = -1;
        address = 0;
        terminalCount = false;
        return false;
    }

    /// <summary>Jeden bajt transferu kanału: zwraca bieżący adres (przed zmianą) i czy to był ostatni bajt (TC).</summary>
    public bool TryNextAddress(int channel, out ushort address, out bool terminalCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 3);
        address = _address[channel];
        terminalCount = false;
        if ((_command & 4) != 0 || (_mask & (1 << channel)) != 0) return false;
        _address[channel] = unchecked((ushort)(_address[channel] + ((_mode[channel] & 0x20) == 0 ? 1 : -1)));
        if (_count[channel]-- != 0) return true;
        terminalCount = true;
        _terminalCount |= (byte)(1 << channel);
        _request &= (byte)~(1 << channel);
        if ((_mode[channel] & 0x10) != 0)
        {
            _address[channel] = _baseAddress[channel];
            _count[channel] = _baseCount[channel];
        }
        else _mask |= (byte)(1 << channel);
        return true;
    }

    /// <summary>Migawka kanałów, rejestrów poleceń i żądań do zapisu stanu.</summary>
    public Dma8237State CaptureState() => new(
        (ushort[])_address.Clone(), (ushort[])_count.Clone(), (ushort[])_baseAddress.Clone(), (ushort[])_baseCount.Clone(),
        (byte[])_mode.Clone(), (bool[])_blockTransferActive.Clone(), (bool[])_singleRequestConsumed.Clone(), (bool[])_serviceActive.Clone(),
        _command, _terminalCount, _request, _mask, _dreq, _highByte, _priorityBase);

    /// <summary>Przywraca stan z <see cref="CaptureState"/>.</summary>
    public void RestoreState(Dma8237State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        PcChipStateArrays.Copy(state.Address, _address, nameof(state.Address));
        PcChipStateArrays.Copy(state.Count, _count, nameof(state.Count));
        PcChipStateArrays.Copy(state.BaseAddress, _baseAddress, nameof(state.BaseAddress));
        PcChipStateArrays.Copy(state.BaseCount, _baseCount, nameof(state.BaseCount));
        PcChipStateArrays.Copy(state.Mode, _mode, nameof(state.Mode));
        PcChipStateArrays.Copy(state.BlockTransferActive, _blockTransferActive, nameof(state.BlockTransferActive));
        PcChipStateArrays.Copy(state.SingleRequestConsumed, _singleRequestConsumed, nameof(state.SingleRequestConsumed));
        PcChipStateArrays.Copy(state.ServiceActive, _serviceActive, nameof(state.ServiceActive));
        _command = state.Command;
        _terminalCount = state.TerminalCount;
        _request = state.Request;
        _mask = state.Mask;
        _dreq = state.Dreq;
        _highByte = state.HighByte;
        _priorityBase = state.PriorityBase;
    }

    public void Reset()
    {
        _command = _terminalCount = _request = _dreq = 0;
        _mask = 0x0F;
        _highByte = false;
        Array.Clear(_blockTransferActive);
        Array.Clear(_singleRequestConsumed);
        Array.Clear(_serviceActive);
        _priorityBase = 3;
    }

    private void EndService(int channel)
    {
        if (_serviceActive[channel] && (_command & 0x10) != 0) _priorityBase = channel;
        _serviceActive[channel] = false;
    }

    public void Advance(long cycles) { }
}
