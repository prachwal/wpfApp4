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
    bool ExternalTransitionParity,
    byte[]? ReceiveFifo = null,
    bool ReceiveFirstArmed = false,
    bool SpecialInterruptPending = false,
    bool TransmitShifting = false,
    byte TransmitShiftData = 0,
    double TransmitCyclesLeft = 0);

public sealed record Scc8530Snapshot(Scc8530ChannelSnapshot ChannelA, Scc8530ChannelSnapshot ChannelB, byte MasterControl);

/// <summary>
/// Two-channel Zilog Z8530 SCC, asynchronous mode: three-character receive FIFO with the three receive interrupt modes and overrun,
/// transmit buffer plus shift register (paced by the baud rate generator once <see cref="SetClocks"/> is given), local loopback and
/// auto echo, external/status interrupts, WR0 commands, WR9 resets and the full RR0-RR15 map of the NMOS part.
/// Not modelled: synchronous modes/SDLC, CRC, break/abort, parity and framing errors (the host cable carries bytes), the DPLL and
/// the interrupt-under-service daisy chain (the Macintosh uses autovectors, so no acknowledge cycle reaches the chip), and the
/// auto enables of WR3 (the host cables drive no DCD/CTS). Sources: Zilog Z8530 SCC technical manual; MAME z80scc.cpp for the
/// register images (RR4-RR7, RR9, RR11, RR14 on the NMOS part) and the WR0/WR9 commands (secondary, no measurement on a chip).
/// </summary>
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
    private const byte TransmitUnderrunStatus = 0x40; // RR0 D6 is set after reset and stays set in asynchronous mode
    private const byte ErrorBits = 0x70; // RR1 parity, overrun, framing
    private const byte OverrunError = 0x20;
    private const int FifoDepth = 3;
    private readonly Channel[] _channels = [new(), new()];
    private byte _masterControl;
    private double _cpuCyclesPerSccClock; // 0 = the transmitter is not paced (a character leaves at once)
    private bool _shifting; // any channel is shifting a character: Advance has work

    public string Name => "Zilog Z8530 SCC";
    public event Action<int, byte>? Transmitted;
    public bool Irq => (_masterControl & MasterInterruptEnable) != 0 &&
        (HasEnabledInterrupt(_channels[0]) || HasEnabledInterrupt(_channels[1]));

    /// <summary>
    /// Gives the chip its clock (PCLK/RTxC, 3.672 MHz on a Macintosh) and the CPU clock that <see cref="Advance"/> counts in.
    /// With both set a character takes start + data + parity + stop bits at the rate of the baud rate generator (WR12/13,
    /// WR14 D0, WR4 clock mode, WR11 transmit clock = BRG); with a different clock source or the generator off it still leaves at once.
    /// </summary>
    public void SetClocks(long cpuClockHz, long sccClockHz)
    {
        _cpuCyclesPerSccClock = cpuClockHz > 0 && sccClockHz > 0 ? (double)cpuClockHz / sccClockHz : 0;
    }

    public byte ReadControl(int channel)
    {
        Channel state = GetChannel(channel);
        if (!state.RegisterPointerPending) return ReadRegister(channel, state, 0);
        int register = state.RegisterPointer;
        state.RegisterPointerPending = false;
        return ReadRegister(channel, state, register);
    }

    public void WriteControl(int channel, byte value)
    {
        Channel state = GetChannel(channel);
        if (state.RegisterPointerPending)
        {
            int register = state.RegisterPointer;
            state.RegisterPointerPending = false;
            WriteRegister(channel, state, register, value);
            return;
        }

        // WR0: D2-D0 register pointer, D5-D3 command (001 = point high: registers 8-15), D7-D6 CRC reset code (not modelled).
        int command = (value >> 3) & 7;
        int selectedRegister = (value & 7) | (command == 1 ? 8 : 0);
        if (command != 1) ExecuteCommand(state, command);
        if (selectedRegister != 0)
        {
            state.RegisterPointer = (byte)selectedRegister;
            state.RegisterPointerPending = true;
        }
    }

    public byte ReadData(int channel) => ReadDataCore(GetChannel(channel));

    private static byte ReadDataCore(Channel state)
    {
        if (state.FifoCount == 0) return state.ReceiveData;
        byte result = state.Pop();
        state.ReceiveData = result;
        if (state.FifoCount == 0 || ((state.WriteRegisters[1] >> 3) & 3) != 2) state.ReceiveInterruptPending = false;
        return result;
    }

    public void WriteData(int channel, byte value)
    {
        Channel state = GetChannel(channel);
        state.TransmitData = value;
        state.TransmitBufferFull = true;
        TransmitBuffered(channel, state);
    }

    public bool CanReceive(int channel)
    {
        Channel state = GetChannel(channel);
        return (state.WriteRegisters[3] & ReceiverEnable) != 0 && state.FifoCount < FifoDepth;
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
        ReceiveCharacter(channel, state, value);
    }

    private void ReceiveCharacter(int channel, Channel state, byte value)
    {
        int mode = (state.WriteRegisters[1] >> 3) & 3; // 0 off, 1 first character, 2 every character, 3 special conditions only
        if (state.FifoCount == FifoDepth)
        {
            state.ReceiveStatus |= OverrunError; // the character in the shift register replaces the last one in the FIFO
            state.ReplaceLast(value);
            if (mode != 0) state.SpecialInterruptPending = true;
            return;
        }

        state.Push(value);
        if (mode == 2 || (mode == 1 && state.ReceiveFirstArmed)) state.ReceiveInterruptPending = true;
        if (mode == 1) state.ReceiveFirstArmed = false;
        if ((state.WriteRegisters[14] & 0x18) == 0x08) Transmitted?.Invoke(channel, value); // auto echo: straight to TxD, not through the buffer
    }

    public Scc8530Snapshot Capture() => new(Capture(_channels[0]), Capture(_channels[1]), _masterControl);

    public void Restore(Scc8530Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Restore(_channels[0], snapshot.ChannelA);
        Restore(_channels[1], snapshot.ChannelB);
        _masterControl = snapshot.MasterControl;
        _shifting = _channels[0].TransmitShifting || _channels[1].TransmitShifting;
    }

    public void Reset()
    {
        foreach (Channel channel in _channels) channel.Reset();
        _masterControl = 0;
        _shifting = false;
    }

    // perf-reviewed 2026-12-11: called once per CPU instruction slice; returns at once while no character is being shifted out.
    public void Advance(long cycles)
    {
        if (!_shifting) return;
        for (int index = 0; index < 2; index++)
        {
            Channel channel = _channels[index];
            if (!channel.TransmitShifting) continue;
            channel.TransmitCyclesLeft -= cycles;
            if (channel.TransmitCyclesLeft > 0) continue;
            FinishCharacter(index, channel);
            TransmitBuffered(index, channel);
        }
        _shifting = _channels[0].TransmitShifting || _channels[1].TransmitShifting;
    }

    private static Scc8530ChannelSnapshot Capture(Channel channel) => new(
        (byte[])channel.WriteRegisters.Clone(), channel.RegisterPointer, channel.RegisterPointerPending,
        channel.ReceiveData, channel.ReceiveStatus, channel.FifoCount > 0, channel.ReceiveInterruptPending,
        channel.TransmitInterruptPending, channel.TransmitData, channel.TransmitBufferFull, channel.Dcd, channel.Cts,
        channel.LatchedModemStatus, channel.ExternalLatchClosed, channel.ExternalInterruptPending,
        channel.ExternalTransitionParity, channel.FifoContents(), channel.ReceiveFirstArmed, channel.SpecialInterruptPending,
        channel.TransmitShifting, channel.TransmitShiftData, channel.TransmitCyclesLeft);

    private static void Restore(Channel channel, Scc8530ChannelSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.WriteRegisters is not { Length: 16 } || snapshot.RegisterPointer > 15 || snapshot.ReceiveFifo is { Length: > FifoDepth })
            throw new ArgumentException("Invalid SCC channel snapshot.", nameof(snapshot));
        snapshot.WriteRegisters.CopyTo(channel.WriteRegisters, 0);
        channel.RegisterPointer = snapshot.RegisterPointer;
        channel.RegisterPointerPending = snapshot.RegisterPointerPending;
        channel.ReceiveData = snapshot.ReceiveData;
        channel.ReceiveStatus = snapshot.ReceiveStatus;
        channel.SetFifo(snapshot.ReceiveFifo ?? (snapshot.ReceiveFull ? [snapshot.ReceiveData] : []));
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
        channel.ReceiveFirstArmed = snapshot.ReceiveFirstArmed;
        channel.SpecialInterruptPending = snapshot.SpecialInterruptPending;
        channel.TransmitShifting = snapshot.TransmitShifting;
        channel.TransmitShiftData = snapshot.TransmitShiftData;
        channel.TransmitCyclesLeft = Math.Max(0, snapshot.TransmitCyclesLeft);
    }

    private static bool HasEnabledInterrupt(Channel channel)
    {
        byte control = channel.WriteRegisters[1];
        return ((control & ExternalInterruptEnable) != 0 && channel.ExternalInterruptPending) ||
            ((control & TransmitInterruptEnable) != 0 && channel.TransmitInterruptPending) ||
            ((control & 0x18) != 0 && (channel.ReceiveInterruptPending || channel.SpecialInterruptPending));
    }

    private byte ReadRegister(int index, Channel channel, int register) => register switch
    {
        0 or 4 => ReadStatus(channel),
        1 or 5 => ReadReceiveStatus(channel),
        2 or 6 => ReadVector(channel),
        3 or 7 => index == 0 ? ReadInterruptPending() : (byte)0, // RR3 exists on channel A only
        8 => ReadDataCore(channel),
        9 or 13 => channel.WriteRegisters[13],
        10 or 14 => 0, // miscellaneous (SDLC) status
        11 or 15 => (byte)(channel.WriteRegisters[15] & 0xFA),
        12 => channel.WriteRegisters[12],
        _ => 0,
    };

    private static byte ReadReceiveStatus(Channel channel) =>
        (byte)((channel.ReceiveStatus & ErrorBits) | (channel.TransmitShifting || channel.TransmitBufferFull ? 0 : 0x01)); // D0 = all sent

    private static byte ReadStatus(Channel channel)
    {
        byte status = (byte)((channel.FifoCount > 0 ? ReceiveAvailable : 0) | (channel.TransmitBufferFull ? 0 : TransmitBufferEmpty) | TransmitUnderrunStatus);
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
    /// A receive special condition (overrun) reads as 011 plus the channel offset, so on channel B it equals "none".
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
            if ((control & 0x18) != 0 && source.SpecialInterruptPending && !source.ReceiveInterruptPending) { status = offset | 3; break; }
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
        if ((control & 0x18) != 0 && (channel.ReceiveInterruptPending || channel.SpecialInterruptPending))
            pending |= (byte)(1 << (index == 0 ? 5 : 2));
    }

    private void WriteRegister(int index, Channel channel, int register, byte value)
    {
        switch (register)
        {
            case 1:
                if (((value >> 3) & 3) == 1 && ((channel.WriteRegisters[1] >> 3) & 3) != 1) channel.ReceiveFirstArmed = true;
                channel.WriteRegisters[register] = value;
                break;
            case 2:
                _channels[0].WriteRegisters[2] = value; // one WR2 for the chip, whichever channel writes it
                break;
            case 3:
                channel.WriteRegisters[register] = value;
                if ((value & ReceiverEnable) == 0)
                {
                    channel.ClearFifo();
                    channel.ReceiveInterruptPending = false;
                }
                break;
            case 5:
                bool wasEnabled = (channel.WriteRegisters[register] & TransmitterEnable) != 0;
                channel.WriteRegisters[register] = value;
                if (!wasEnabled && (value & TransmitterEnable) != 0) TransmitBuffered(index, channel);
                break;
            case 8:
                WriteData(index, value); // WR8 is the transmit buffer
                break;
            case 9:
                WriteMasterControl(value);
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

    /// <summary>WR9: D7-D6 reset (01 channel B, 10 channel A, 11 hardware); the rest is stored and keeps only MIE, status high and DLC through a hardware reset.</summary>
    private void WriteMasterControl(byte value)
    {
        switch (value & 0xC0)
        {
            case 0x40: _channels[1].Reset(); break;
            case 0x80: _channels[0].Reset(); break;
            case 0xC0:
                foreach (Channel channel in _channels) channel.Reset();
                break;
        }
        _masterControl = (byte)(value & 0x3F);
        _shifting = _channels[0].TransmitShifting || _channels[1].TransmitShifting;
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
            case 4: // Enable interrupt on next received character (mode 01).
                channel.ReceiveFirstArmed = true;
                break;
            case 5: // Reset Transmit Interrupt Pending.
                channel.TransmitInterruptPending = false;
                break;
            case 6: // Error Reset.
                channel.ReceiveStatus &= unchecked((byte)~ErrorBits);
                channel.SpecialInterruptPending = false;
                break;
            // 0 null, 3 send abort and 7 reset highest IUS need SDLC or an acknowledge cycle: nothing to do here.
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

    /// <summary>Moves the character in the transmit buffer to the shift register when the transmitter is on and idle; the buffer is then empty again and Tx interrupt pending.</summary>
    private void TransmitBuffered(int channelIndex, Channel channel)
    {
        if (!channel.TransmitBufferFull || channel.TransmitShifting || (channel.WriteRegisters[5] & TransmitterEnable) == 0) return;
        channel.TransmitShiftData = channel.TransmitData;
        channel.TransmitBufferFull = false;
        channel.TransmitInterruptPending = true;
        double cycles = CyclesPerCharacter(channel);
        if (cycles <= 0) { FinishCharacter(channelIndex, channel); return; }
        channel.TransmitShifting = true;
        channel.TransmitCyclesLeft = cycles;
        _shifting = true;
    }

    private void FinishCharacter(int channelIndex, Channel channel)
    {
        channel.TransmitShifting = false;
        channel.TransmitCyclesLeft = 0;
        byte value = channel.TransmitShiftData;
        if ((channel.WriteRegisters[14] & 0x10) != 0)
        {
            if ((channel.WriteRegisters[3] & ReceiverEnable) != 0) ReceiveCharacter(channelIndex, channel, value); // local loopback: TxD stays marking
            return;
        }
        Transmitted?.Invoke(channelIndex, value);
    }

    /// <summary>CPU cycles one character takes, or 0 when the chip is not given clocks or the transmit clock is not the baud rate generator.</summary>
    private double CyclesPerCharacter(Channel channel)
    {
        if (_cpuCyclesPerSccClock <= 0) return 0;
        byte[] wr = channel.WriteRegisters;
        if ((wr[14] & 0x01) == 0 || ((wr[11] >> 3) & 3) != 2) return 0; // generator off, or the transmit clock is a pin
        int divisor = (wr[4] >> 6) switch { 0 => 1, 1 => 16, 2 => 32, _ => 64 };
        int dataBits = ((wr[5] >> 5) & 3) switch { 0 => 5, 1 => 7, 2 => 6, _ => 8 };
        double stopBits = ((wr[4] >> 2) & 3) switch { 2 => 1.5, 3 => 2, _ => 1 };
        double bits = 1 + dataBits + ((wr[4] & 1) != 0 ? 1 : 0) + stopBits;
        int timeConstant = wr[12] | (wr[13] << 8);
        return bits * divisor * 2 * (timeConstant + 2) * _cpuCyclesPerSccClock;
    }

    private Channel GetChannel(int channel) => channel is 0 or 1
        ? _channels[channel]
        : throw new ArgumentOutOfRangeException(nameof(channel));

    private sealed class Channel
    {
        public readonly byte[] WriteRegisters = new byte[16];
        private readonly byte[] _fifo = new byte[FifoDepth];
        private int _head;
        public int FifoCount { get; private set; }
        public byte RegisterPointer;
        public bool RegisterPointerPending;
        public byte ReceiveData; // the last character read, returned again by a read of an empty FIFO
        public byte ReceiveStatus;
        public bool ReceiveInterruptPending;
        public bool ReceiveFirstArmed;
        public bool SpecialInterruptPending;
        public bool TransmitInterruptPending;
        public byte TransmitData;
        public bool TransmitBufferFull;
        public bool TransmitShifting;
        public byte TransmitShiftData;
        public double TransmitCyclesLeft;
        public bool Dcd;
        public bool Cts;
        public byte LatchedModemStatus;
        public bool ExternalLatchClosed;
        public bool ExternalInterruptPending;
        public bool ExternalTransitionParity;

        public void Push(byte value) { _fifo[(_head + FifoCount) % FifoDepth] = value; FifoCount++; }
        public byte Pop() { byte value = _fifo[_head]; _head = (_head + 1) % FifoDepth; FifoCount--; return value; }
        public void ReplaceLast(byte value) => _fifo[(_head + FifoCount - 1) % FifoDepth] = value;
        public void ClearFifo() { _head = 0; FifoCount = 0; }
        public byte[] FifoContents()
        {
            byte[] result = new byte[FifoCount];
            for (int i = 0; i < FifoCount; i++) result[i] = _fifo[(_head + i) % FifoDepth];
            return result;
        }
        public void SetFifo(byte[] contents) { ClearFifo(); foreach (byte value in contents) Push(value); }

        public void Reset()
        {
            Array.Clear(WriteRegisters);
            ClearFifo();
            RegisterPointer = 0;
            RegisterPointerPending = false;
            ReceiveData = ReceiveStatus = 0;
            ReceiveInterruptPending = ReceiveFirstArmed = SpecialInterruptPending = TransmitInterruptPending = TransmitBufferFull = false;
            TransmitData = TransmitShiftData = 0;
            TransmitShifting = false;
            TransmitCyclesLeft = 0;
            Dcd = Cts = false;
            LatchedModemStatus = 0;
            ExternalLatchClosed = ExternalInterruptPending = ExternalTransitionParity = false;
        }
    }
}
