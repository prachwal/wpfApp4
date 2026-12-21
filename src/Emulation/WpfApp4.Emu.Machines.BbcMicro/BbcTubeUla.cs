namespace WpfApp4.Emu.Machines.BbcMicro;

public sealed record BbcTubeState(byte[] HostStatus, byte[] ParasiteStatus, byte[] HostData,
    byte[] ParasiteData, byte[] Channel1, int Head, int Count, byte[] HostChannel3,
    byte[] ParasiteChannel3, int HostCount3, int ParasiteCount3, byte Control, byte HostLatch, byte ParasiteLatch);

// Tube ULA register protocol follows b-em src/tube.c. The parasite CPU is connected separately.
public sealed class BbcTubeUla
{
    private readonly byte[] _hostStatus = new byte[4], _parasiteStatus = new byte[4];
    private readonly byte[] _hostData = new byte[4], _parasiteData = new byte[4];
    private readonly byte[] _channel1 = new byte[24], _host3 = new byte[2], _parasite3 = new byte[2];
    private int _head, _count, _hostCount3, _parasiteCount3;
    private byte _control, _hostLatch, _parasiteLatch;

    public BbcTubeUla() => Reset();
    public bool HostIrq => (_control & 1) != 0 && (_hostStatus[3] & 0x80) != 0;
    public bool ParasiteIrq => ((_control & 2) != 0 && (_parasiteStatus[0] & 0x80) != 0)
        || ((_control & 4) != 0 && (_parasiteStatus[3] & 0x80) != 0);
    public bool ParasiteNmi => (_control & 8) != 0 && (_parasiteStatus[2] & 0x80) != 0;
    public bool ParasiteReset => (_control & 0x20) != 0;

    public void Reset()
    {
        _control = _hostLatch = _parasiteLatch = 0;
        Array.Clear(_hostData); Array.Clear(_parasiteData);
        Array.Clear(_channel1); Array.Clear(_host3); Array.Clear(_parasite3);
        ResetChannels();
    }

    private void ResetChannels()
    {
        _head = _count = _hostCount3 = 0;
        _parasiteCount3 = 1;
        _hostStatus[0] = _hostStatus[1] = _hostStatus[3] = 0x40;
        _hostStatus[2] = 0xC0;
        _parasiteStatus[0] = 0x40;
        _parasiteStatus[1] = _parasiteStatus[3] = 0x7F;
        _parasiteStatus[2] = 0x3F;
    }

    public byte HostRead(int address)
    {
        int reg = address & 7, channel = reg >> 1;
        if ((reg & 1) == 0) return (byte)(_hostStatus[channel] | (channel == 0 ? _control : 0));
        if (channel == 0)
        {
            if (_count == 0) return _parasiteLatch;
            byte value = _channel1[_head];
            _head = (_head + 1) % 24;
            if (--_count == 0) _hostStatus[0] &= 0x7F;
            _parasiteStatus[0] |= 0x40;
            return value;
        }
        if (channel == 2) return ReadThird(_parasite3, ref _parasiteCount3, _hostStatus, _parasiteStatus, _parasiteLatch);
        _hostStatus[channel] &= 0x7F;
        _parasiteStatus[channel] |= 0x40;
        return _parasiteData[channel];
    }

    public void HostWrite(int address, byte value)
    {
        _hostLatch = value;
        int reg = address & 7, channel = reg >> 1;
        if (reg == 0)
        {
            if ((value & 0x80) != 0)
            {
                if ((value & 0x40) != 0 && (_control & 0x40) == 0) ResetChannels();
                _control |= (byte)(value & 0x3F);
            }
            else _control &= (byte)~(value & 0x3F);
            return;
        }
        if ((reg & 1) == 0) return;
        if (channel == 2) WriteThird(_host3, ref _hostCount3, value, _hostStatus, _parasiteStatus);
        else
        {
            _hostData[channel] = value;
            _parasiteStatus[channel] |= 0x80;
            _hostStatus[channel] &= 0xBF;
        }
    }

    public byte ParasiteRead(int address)
    {
        int reg = address & 7, channel = reg >> 1;
        if ((reg & 1) == 0) return (byte)(_parasiteStatus[channel] | (channel == 0 ? _control : 0));
        if (channel == 2) return ReadThird(_host3, ref _hostCount3, _parasiteStatus, _hostStatus, _hostLatch);
        _parasiteStatus[channel] &= 0x7F;
        _hostStatus[channel] |= 0x40;
        return _hostData[channel];
    }

    public void ParasiteWrite(int address, byte value)
    {
        _parasiteLatch = value;
        int reg = address & 7, channel = reg >> 1;
        if ((reg & 1) == 0) return;
        if (channel == 0)
        {
            if (_count == 24) return;
            _channel1[(_head + _count++) % 24] = value;
            _hostStatus[0] |= 0x80;
            if (_count == 24) _parasiteStatus[0] &= 0xBF;
        }
        else if (channel == 2) WriteThird(_parasite3, ref _parasiteCount3, value, _parasiteStatus, _hostStatus);
        else
        {
            _parasiteData[channel] = value;
            _hostStatus[channel] |= 0x80;
            _parasiteStatus[channel] &= 0xBF;
        }
    }

    private static byte ReadThird(byte[] data, ref int count, byte[] reader, byte[] writer, byte latch)
    {
        if (count == 0) return latch;
        byte value = data[0];
        data[0] = data[1];
        if (--count == 0)
        {
            reader[2] &= 0x7F;
            writer[2] |= 0xC0;
        }
        return value;
    }

    private void WriteThird(byte[] data, ref int count, byte value, byte[] writer, byte[] reader)
    {
        if (count == 2) return;
        data[count++] = value;
        if (count >= ((_control & 0x10) != 0 ? 2 : 1))
        {
            reader[2] |= 0x80;
            writer[2] &= 0x3F;
        }
    }

    public BbcTubeState Capture() => new((byte[])_hostStatus.Clone(), (byte[])_parasiteStatus.Clone(),
        (byte[])_hostData.Clone(), (byte[])_parasiteData.Clone(), (byte[])_channel1.Clone(), _head, _count,
        (byte[])_host3.Clone(), (byte[])_parasite3.Clone(), _hostCount3, _parasiteCount3, _control, _hostLatch, _parasiteLatch);

    public void Restore(BbcTubeState state)
    {
        if (state.HostStatus.Length != 4 || state.ParasiteStatus.Length != 4 || state.HostData.Length != 4
            || state.ParasiteData.Length != 4 || state.Channel1.Length != 24 || state.HostChannel3.Length != 2
            || state.ParasiteChannel3.Length != 2 || state.Head is < 0 or >= 24 || state.Count is < 0 or > 24
            || state.HostCount3 is < 0 or > 2 || state.ParasiteCount3 is < 0 or > 2)
            throw new InvalidDataException("Invalid Tube ULA state.");
        state.HostStatus.CopyTo(_hostStatus, 0); state.ParasiteStatus.CopyTo(_parasiteStatus, 0);
        state.HostData.CopyTo(_hostData, 0); state.ParasiteData.CopyTo(_parasiteData, 0);
        state.Channel1.CopyTo(_channel1, 0); state.HostChannel3.CopyTo(_host3, 0);
        state.ParasiteChannel3.CopyTo(_parasite3, 0);
        _head = state.Head; _count = state.Count; _hostCount3 = state.HostCount3; _parasiteCount3 = state.ParasiteCount3;
        _control = state.Control; _hostLatch = state.HostLatch; _parasiteLatch = state.ParasiteLatch;
    }
}
