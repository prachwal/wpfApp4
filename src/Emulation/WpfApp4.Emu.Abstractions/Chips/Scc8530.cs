using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Abstractions.Chips;

public sealed record Scc8530ChannelSnapshot(
    byte[] WriteRegisters,
    byte RegisterPointer,
    bool RegisterPointerPending,
    byte ReceiveData,
    byte ReceiveStatus,
    bool ReceiveFull,
    bool ReceiveInterruptPending,
    bool TransmitInterruptPending,
    byte TransmitData,
    bool TransmitBufferFull,
    bool Dcd,
    bool Cts,
    byte LatchedModemStatus,
    bool ExternalLatchClosed,
    bool ExternalInterruptPending,
    bool ExternalTransitionParity);

public sealed record Scc8530Snapshot(Scc8530ChannelSnapshot ChannelA, Scc8530ChannelSnapshot ChannelB, byte MasterControl);

/// <summary>Two-channel Zilog Z8530 SCC, asynchronous mode and external/status interrupts.</summary>
public sealed class Scc8530 : IDevice
{
    private const byte ReceiverEnable = 0x01;
    private const byte ExternalInterruptEnable = 0x01;
    private const byte TransmitInterruptEnable = 0x02;
    private const byte MasterInterruptEnable = 0x08;
    private const byte DcdEnable = 0x08;
    private const byte CtsEnable = 0x20;
    private const byte TransmitterEnable = 0x08;
    private const byte ReceiveAvailable = 0x01;
    private const byte TransmitBufferEmpty = 0x04;
    private const byte DcdStatus = 0x08;
    private const byte CtsStatus = 0x20;
    private readonly Channel[] _channels = [new(), new()];
    private byte _masterControl;

    public string Name => "Zilog Z8530 SCC";
    public event Action<int, byte>? Transmitted;
    public bool Irq => (_masterControl & MasterInterruptEnable) != 0 &&
        (HasEnabledInterrupt(_channels[0]) || HasEnabledInterrupt(_channels[1]));

    public byte ReadControl(int channel)
    {
        Channel state = GetChannel(channel);
        if (!state.RegisterPointerPending) return ReadRegister(state, 0);
        int register = state.RegisterPointer;
        state.RegisterPointerPending = false;
        return ReadRegister(state, register);
    }

    public void WriteControl(int channel, byte value)
    {
        Channel state = GetChannel(channel);
        if (state.RegisterPointerPending)
        {
            int register = state.RegisterPointer;
            state.RegisterPointerPending = false;
            WriteRegister(state, register, value);
            return;
        }

        int selectedRegister = value & 0x0F;
        if (selectedRegister == 0)
        {
            ExecuteCommand(state, (value >> 3) & 7);
            return;
        }

        state.RegisterPointer = (byte)selectedRegister;
        state.RegisterPointerPending = true;
    }

    public byte ReadData(int channel)
    {
        Channel state = GetChannel(channel);
        if (!state.ReceiveFull) return state.ReceiveData;
        byte result = state.ReceiveData;
        state.ReceiveFull = false;
        state.ReceiveInterruptPending = false;
        return result;
    }

    public void WriteData(int channel, byte value)
    {
        Channel state = GetChannel(channel);
        state.TransmitData = value;
        state.TransmitBufferFull = true;
        if ((state.WriteRegisters[5] & TransmitterEnable) != 0) TransmitBuffered(channel, state);
    }

    public bool CanReceive(int channel)
    {
        Channel state = GetChannel(channel);
        return (state.WriteRegisters[3] & ReceiverEnable) != 0 && !state.ReceiveFull;
    }

    /// <summary>Sets the sampled DCD input level. A change may latch external/status interrupt state.</summary>
    public void SetDcd(int channel, bool level)
    {
        Channel state = GetChannel(channel);
        if (state.Dcd == level) return;
        state.Dcd = level;
        LatchExternalStatus(state, DcdEnable);
    }

    /// <summary>Sets the sampled CTS input level. A change may latch external/status interrupt state.</summary>
    public void SetCts(int channel, bool level)
    {
        Channel state = GetChannel(channel);
        if (state.Cts == level) return;
        state.Cts = level;
        LatchExternalStatus(state, CtsEnable);
    }

    /// <summary>Offers one received asynchronous character when the receiver is enabled.</summary>
    public void Receive(int channel, byte value)
    {
        Channel state = GetChannel(channel);
        if ((state.WriteRegisters[3] & ReceiverEnable) == 0) return;
        if (state.ReceiveFull)
        {
            state.ReceiveStatus |= 0x20; // RR1 overrun error.
            if ((state.WriteRegisters[1] & 0x18) == 0x18) state.ReceiveInterruptPending = true;
            return;
        }

        state.ReceiveData = value;
        state.ReceiveFull = true;
        int mode = (state.WriteRegisters[1] >> 3) & 3;
        if (mode is 1 or 2) state.ReceiveInterruptPending = true;
    }

    public Scc8530Snapshot Capture() => new(Capture(_channels[0]), Capture(_channels[1]), _masterControl);

    public void Restore(Scc8530Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Restore(_channels[0], snapshot.ChannelA);
        Restore(_channels[1], snapshot.ChannelB);
        _masterControl = snapshot.MasterControl;
    }

    public void Reset()
    {
        foreach (Channel channel in _channels) channel.Reset();
        _masterControl = 0;
    }

    public void Advance(long cycles)
    {
        _ = cycles;
    }

    private static Scc8530ChannelSnapshot Capture(Channel channel) => new(
        (byte[])channel.WriteRegisters.Clone(), channel.RegisterPointer, channel.RegisterPointerPending,
        channel.ReceiveData, channel.ReceiveStatus, channel.ReceiveFull, channel.ReceiveInterruptPending,
        channel.TransmitInterruptPending, channel.TransmitData, channel.TransmitBufferFull, channel.Dcd, channel.Cts,
        channel.LatchedModemStatus, channel.ExternalLatchClosed, channel.ExternalInterruptPending,
        channel.ExternalTransitionParity);

    private static void Restore(Channel channel, Scc8530ChannelSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.WriteRegisters is not { Length: 16 } || snapshot.RegisterPointer > 15)
            throw new ArgumentException("Invalid SCC channel snapshot.", nameof(snapshot));
        snapshot.WriteRegisters.CopyTo(channel.WriteRegisters, 0);
        channel.RegisterPointer = snapshot.RegisterPointer;
        channel.RegisterPointerPending = snapshot.RegisterPointerPending;
        channel.ReceiveData = snapshot.ReceiveData;
        channel.ReceiveStatus = snapshot.ReceiveStatus;
        channel.ReceiveFull = snapshot.ReceiveFull;
        channel.ReceiveInterruptPending = snapshot.ReceiveInterruptPending;
        channel.TransmitInterruptPending = snapshot.TransmitInterruptPending;
        channel.TransmitData = snapshot.TransmitData;
        channel.TransmitBufferFull = snapshot.TransmitBufferFull;
        channel.Dcd = snapshot.Dcd;
        channel.Cts = snapshot.Cts;
        channel.LatchedModemStatus = snapshot.LatchedModemStatus;
        channel.ExternalLatchClosed = snapshot.ExternalLatchClosed;
        channel.ExternalInterruptPending = snapshot.ExternalInterruptPending;
        channel.ExternalTransitionParity = snapshot.ExternalTransitionParity;
    }

    private static bool HasEnabledInterrupt(Channel channel)
    {
        byte control = channel.WriteRegisters[1];
        return ((control & ExternalInterruptEnable) != 0 && channel.ExternalInterruptPending) ||
            ((control & TransmitInterruptEnable) != 0 && channel.TransmitInterruptPending) ||
            ((control & 0x18) != 0 && channel.ReceiveInterruptPending);
    }

    private byte ReadRegister(Channel channel, int register) => register switch
    {
        0 => ReadStatus(channel),
        1 => channel.ReceiveStatus,
        2 => ReadVector(channel),
        3 => ReadInterruptPending(),
        15 => ReadExternalStatus(channel),
        _ => channel.WriteRegisters[register],
    };

    private static byte ReadStatus(Channel channel)
    {
        byte status = (byte)((channel.ReceiveFull ? ReceiveAvailable : 0) | TransmitBufferEmpty);
        byte currentModem = (byte)((channel.Dcd ? DcdStatus : 0) | (channel.Cts ? CtsStatus : 0));
        byte modemEnable = (byte)(channel.WriteRegisters[15] & (DcdEnable | CtsEnable));
        byte modemStatus = channel.ExternalLatchClosed
            ? (byte)((currentModem & ~modemEnable) | (channel.LatchedModemStatus & modemEnable))
            : currentModem;
        return (byte)(status | modemStatus);
    }

    /// <summary>
    /// RR2: channel A returns WR2 as written; channel B returns WR2 with the interrupt source of the highest priority (Rx A, Tx A,
    /// ext A, Rx B, Tx B, ext B) in vector bits 3-1 (status low) or 6-4 (status high, WR9 bit 4); with none pending that is 011.
    /// The Macintosh ROM picks its interrupt handler from this value (a table of eight vectors), so without it an interrupt is
    /// never recognised and never cleared. Zilog Z8530 manual, RR2 and the interrupt vector table.
    /// </summary>
    private byte ReadVector(Channel channel)
    {
        byte vector = _channels[0].WriteRegisters[2];
        if (!ReferenceEquals(channel, _channels[1])) return vector;
        int status = 3;
        for (int index = 0; index < 2; index++)
        {
            Channel source = _channels[index];
            byte control = source.WriteRegisters[1];
            int offset = index == 0 ? 4 : 0;
            if ((control & 0x18) != 0 && source.ReceiveInterruptPending) { status = offset | 2; break; }
            if ((control & TransmitInterruptEnable) != 0 && source.TransmitInterruptPending) { status = offset; break; }
            if ((control & ExternalInterruptEnable) != 0 && source.ExternalInterruptPending) { status = offset | 1; break; }
        }
        return (_masterControl & 0x10) == 0
            ? (byte)((vector & 0xF1) | (status << 1))
            : (byte)((vector & 0x8F) | ((status & 1) << 6) | ((status & 2) << 4) | ((status & 4) << 2));
    }

    private byte ReadInterruptPending()
    {
        byte pending = 0;
        AddPendingBits(_channels[0], 0, ref pending);
        AddPendingBits(_channels[1], 1, ref pending);
        return pending;
    }

    private static void AddPendingBits(Channel channel, int index, ref byte pending)
    {
        byte control = channel.WriteRegisters[1];
        if ((control & ExternalInterruptEnable) != 0 && channel.ExternalInterruptPending)
            pending |= (byte)(1 << (index == 0 ? 3 : 0));
        if ((control & TransmitInterruptEnable) != 0 && channel.TransmitInterruptPending)
            pending |= (byte)(1 << (index == 0 ? 4 : 1));
        if ((control & 0x18) != 0 && channel.ReceiveInterruptPending)
            pending |= (byte)(1 << (index == 0 ? 5 : 2));
    }

    private static byte ReadExternalStatus(Channel channel) => (byte)(
        ((channel.WriteRegisters[15] & DcdEnable) != 0 && channel.Dcd ? DcdStatus : 0) |
        ((channel.WriteRegisters[15] & CtsEnable) != 0 && channel.Cts ? CtsStatus : 0));

    private void WriteRegister(Channel channel, int register, byte value)
    {
        switch (register)
        {
            case 1:
                channel.WriteRegisters[register] = value;
                break;
            case 3:
                channel.WriteRegisters[register] = value;
                if ((value & ReceiverEnable) == 0)
                {
                    channel.ReceiveFull = false;
                    channel.ReceiveInterruptPending = false;
                }
                break;
            case 5:
                bool wasEnabled = (channel.WriteRegisters[register] & TransmitterEnable) != 0;
                channel.WriteRegisters[register] = value;
                if (!wasEnabled && (value & TransmitterEnable) != 0)
                    TransmitBuffered(Array.IndexOf(_channels, channel), channel);
                break;
            case 9:
                _masterControl = value;
                break;
            case 15:
                channel.WriteRegisters[register] = value;
                if ((value & (DcdEnable | CtsEnable)) == 0)
                {
                    channel.ExternalLatchClosed = false;
                    channel.ExternalInterruptPending = false;
                    channel.ExternalTransitionParity = false;
                    channel.LatchedModemStatus = CurrentModemStatus(channel);
                }
                break;
            default:
                channel.WriteRegisters[register] = value;
                break;
        }
    }

    private static void ExecuteCommand(Channel channel, int command)
    {
        switch (command)
        {
            case 2: // Reset External/Status Interrupts.
                if (channel.ExternalTransitionParity)
                {
                    channel.LatchedModemStatus = CurrentModemStatus(channel);
                    channel.ExternalTransitionParity = false;
                    channel.ExternalInterruptPending = true;
                    channel.ExternalLatchClosed = true;
                }
                else
                {
                    channel.LatchedModemStatus = CurrentModemStatus(channel);
                    channel.ExternalInterruptPending = false;
                    channel.ExternalLatchClosed = false;
                }
                break;
            case 5: // Reset Transmit Interrupt Pending.
                channel.TransmitInterruptPending = false;
                break;
            case 6: // Error Reset.
                channel.ReceiveStatus = 0;
                break;
        }
    }

    private static void LatchExternalStatus(Channel channel, byte sourceEnable)
    {
        if ((channel.WriteRegisters[15] & sourceEnable) == 0) return;
        if (channel.ExternalLatchClosed)
        {
            channel.ExternalTransitionParity = !channel.ExternalTransitionParity;
        }
        else
        {
            channel.LatchedModemStatus = CurrentModemStatus(channel);
            channel.ExternalLatchClosed = true;
        }
        channel.ExternalInterruptPending = true;
    }

    private static byte CurrentModemStatus(Channel channel) => (byte)(
        (channel.Dcd ? DcdStatus : 0) | (channel.Cts ? CtsStatus : 0));

    private void TransmitBuffered(int channelIndex, Channel channel)
    {
        if (!channel.TransmitBufferFull || (channel.WriteRegisters[5] & TransmitterEnable) == 0) return;
        byte value = channel.TransmitData;
        channel.TransmitBufferFull = false;
        channel.TransmitInterruptPending = true;
        Transmitted?.Invoke(channelIndex, value);
    }

    private Channel GetChannel(int channel) => channel is 0 or 1
        ? _channels[channel]
        : throw new ArgumentOutOfRangeException(nameof(channel));

    private sealed class Channel
    {
        public readonly byte[] WriteRegisters = new byte[16];
        public byte RegisterPointer;
        public bool RegisterPointerPending;
        public byte ReceiveData;
        public byte ReceiveStatus;
        public bool ReceiveFull;
        public bool ReceiveInterruptPending;
        public bool TransmitInterruptPending;
        public byte TransmitData;
        public bool TransmitBufferFull;
        public bool Dcd;
        public bool Cts;
        public byte LatchedModemStatus;
        public bool ExternalLatchClosed;
        public bool ExternalInterruptPending;
        public bool ExternalTransitionParity;

        public void Reset()
        {
            Array.Clear(WriteRegisters);
            RegisterPointer = 0;
            RegisterPointerPending = false;
            ReceiveData = ReceiveStatus = 0;
            ReceiveFull = ReceiveInterruptPending = TransmitInterruptPending = TransmitBufferFull = false;
            TransmitData = 0;
            Dcd = Cts = false;
            LatchedModemStatus = 0;
            ExternalLatchClosed = ExternalInterruptPending = ExternalTransitionParity = false;
        }
    }
}
