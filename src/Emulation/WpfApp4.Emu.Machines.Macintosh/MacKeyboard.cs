using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Via6522;

namespace WpfApp4.Emu.Machines.Macintosh;

/// <summary>Classic Macintosh keyboard protocol endpoint on VIA CB1/CB2.</summary>
public sealed class MacKeyboard(Via6522 via, byte modelNumber) : IDevice
{
    private const int ClockHz = MacintoshProfile.CpuClockHz;
    private const long HostBitCycles = ClockHz * 400L / 1_000_000;
    private const long ReplyBitCycles = ClockHz * 330L / 1_000_000;
    private const long InquiryTimeoutCycles = ClockHz / 4;
    private readonly Queue<byte> _keyTransitions = new();
    private long _remaining;
    private byte _command;
    private byte _reply;
    private int _bit;
    private Phase _phase;

    private enum Phase : byte { Idle, HostCommand, WaitForInput, ReplyDelay, Reply }

    public string Name => "Macintosh keyboard";

    /// <summary>Queues one raw M0110/M0110A key transition using Apple drawing 062-0161-B, Appendix 5.1.2.</summary>
    public void SendKey(byte keyCode, bool pressed)
    {
        if (keyCode is 0 or > 0x75 || (keyCode & 1) == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(keyCode));
        }

        _keyTransitions.Enqueue(pressed ? keyCode : (byte)(keyCode | 0x80));
    }

    /// <summary>Queues an ASCII string as key-down/key-up transitions.</summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (char character in text)
            if (!TryMap(character, out _)) return false;
        foreach (char character in text)
        {
            bool shifted = char.IsAsciiLetterUpper(character);
            _ = TryMap(character, out byte code);
            if (shifted) SendKey(0x71, true);
            SendKey(code, true);
            SendKey(code, false);
            if (shifted) SendKey(0x71, false);
        }
        return true;
    }

    /// <summary>Called when the host writes the VIA shift register.</summary>
    internal void HostWroteShiftRegister(byte value)
    {
        if ((via.Peek(11) & 0x1C) != 0x1C) return;
        _command = value;
        _bit = 0;
        _remaining = HostBitCycles;
        _phase = Phase.HostCommand;
    }

    // perf-reviewed 2026-12-09: idle keyboard returns before phase/timing work; 1M Mac cycles Release best of 5: 27.849 -> 27.686 ms, 0 B both runs (within run variance).
    public void Advance(long cycles)
    {
        if (_phase == Phase.Idle) return;
        while (_phase != Phase.Idle && cycles > 0)
        {
            if (_phase == Phase.WaitForInput && (via.Peek(11) & 0x1C) == 0x0C)
            {
                if (!TryGetReply(out _reply)) { _phase = Phase.Idle; return; }
                if (_command == 0x10 && _reply == 0x7B) { _phase = Phase.ReplyDelay; _remaining = InquiryTimeoutCycles; }
                else StartReply();
                continue;
            }
            long elapsed = Math.Min(cycles, _remaining);
            _remaining -= elapsed;
            cycles -= elapsed;
            if (_remaining > 0) return;
            switch (_phase)
            {
                case Phase.HostCommand:
                    PulseClock();
                    if (++_bit == 8) { _bit = 0; _phase = Phase.WaitForInput; }
                    _remaining = HostBitCycles;
                    break;
                case Phase.WaitForInput:
                    _remaining = HostBitCycles;
                    break;
                case Phase.ReplyDelay:
                    StartReply();
                    break;
                case Phase.Reply:
                    via.SetCb2(((_reply >> (7 - _bit)) & 1) != 0);
                    PulseClock();
                    if (++_bit == 8) _phase = Phase.Idle;
                    _remaining = ReplyBitCycles;
                    break;
            }
        }
    }

    private void StartReply()
    {
        via.Write(10, 0);
        _phase = Phase.Reply;
        _bit = 0;
        _remaining = ReplyBitCycles;
    }

    public void Reset() { _remaining = 0; _command = _reply = 0; _bit = 0; _phase = Phase.Idle; _keyTransitions.Clear(); via.SetCb1(false); via.SetCb2(true); }

    public MacKeyboardSnapshot Capture() => new(_remaining, _command, _reply, _bit, (byte)_phase, [.. _keyTransitions]);

    public void Restore(MacKeyboardSnapshot snapshot)
    {
        _remaining = snapshot.Remaining;
        _command = snapshot.Command;
        _reply = snapshot.Reply;
        _bit = snapshot.Bit;
        _phase = (Phase)snapshot.Phase;
        _keyTransitions.Clear();
        foreach (byte value in snapshot.KeyTransitions) _keyTransitions.Enqueue(value);
    }

    private void PulseClock() { via.SetCb1(false); via.SetCb1(true); via.SetCb1(false); }

    private bool TryGetReply(out byte reply)
    {
        switch (_command)
        {
            case 0x10:
            case 0x14:
                if (_keyTransitions.TryDequeue(out reply)) return true;
                reply = 0x7B; return true;
            case 0x16: reply = modelNumber; return true;
            case 0x36: reply = 0x7D; return true;
            default: reply = 0x7B; return false;
        }
    }

    private static bool TryMap(char character, out byte code)
    {
        const string keys = "asdfghjklqwertyuiopzxcvbnm0123456789 -=;,.\\/\t\r\b'";
        ReadOnlySpan<byte> codes = [0x01,0x03,0x05,0x07,0x0B,0x09,0x4D,0x51,0x4B,0x19,0x1B,0x1D,0x1F,0x23,0x21,0x41,0x45,0x3F,0x47,0x0D,0x0F,0x11,0x13,0x17,0x5B,0x5D,0x25,0x27,0x29,0x2B,0x2F,0x2D,0x35,0x39,0x33,0x3B,0x63,0x37,0x31,0x53,0x57,0x5F,0x55,0x59,0x61,0x49,0x67,0x4F];
        if (char.IsAscii(character) && char.IsUpper(character)) character = char.ToLowerInvariant(character);
        int index = keys.IndexOf(character);
        if (index >= 0 && index < codes.Length) { code = codes[index]; return true; }
        code = 0; return false;
    }
}

public sealed record MacKeyboardSnapshot(long Remaining, byte Command, byte Reply, int Bit, byte Phase, byte[] KeyTransitions);
