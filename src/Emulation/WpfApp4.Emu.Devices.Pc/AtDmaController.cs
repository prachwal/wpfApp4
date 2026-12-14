using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

// perf-reviewed 2026-12-03: TryNextAddress na gorÄ…cej Å›cieÅ¼ce DMA bez alokacji; strony z tablicy bajtÃ³w, bez zdarzeÅ„. Brak pomiaru przed/po (klasa nowa).
public sealed class AtDmaController : IPortMapped
{
    private readonly byte[] _pages = new byte[16];

    public string Name => "Dual Intel 8237 AT DMA";
    public Dma8237 Primary { get; } = new();
    public Dma8237 Secondary { get; } = new();
    public IReadOnlyList<PortRange> Ports { get; } = [new(0x00, 0x0F), new(0x80, 0x8F), new(0xC0, 0xDF)];
    public AtDmaControllerState CaptureState() => new(Primary.CaptureState(), Secondary.CaptureState(), (byte[])_pages.Clone());

    public static void ValidateState(AtDmaControllerState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(state.Primary);
        ArgumentNullException.ThrowIfNull(state.Secondary);
        ArgumentNullException.ThrowIfNull(state.Pages);
        if (state.Pages.Length != 16) throw new InvalidDataException($"AT DMA page-register array has {state.Pages.Length} entries; expected 16.");
        ValidateControllerState(state.Primary);
        ValidateControllerState(state.Secondary);
    }

    public void RestoreState(AtDmaControllerState state)
    {
        ValidateState(state);
        Primary.RestoreState(state.Primary);
        Secondary.RestoreState(state.Secondary);
        state.Pages.CopyTo(_pages, 0);
    }

    public byte In(ushort port)
    {
        if (port <= 0x0F) return Primary.In(port);
        if (port is >= 0xC0 and <= 0xDF) return Secondary.In((ushort)((port - 0xC0) >> 1));
        if (port is >= 0x80 and <= 0x8F) return _pages[port - 0x80];
        return 0xFF;
    }

    public void Out(ushort port, byte value)
    {
        if (port <= 0x0F) Primary.Out(port, value);
        else if (port is >= 0xC0 and <= 0xDF) Secondary.Out((ushort)((port - 0xC0) >> 1), value);
        else if (port is >= 0x80 and <= 0x8F) _pages[port - 0x80] = value;
    }

    public void SetDreq(int channel, bool asserted)
    {
        ValidateChannel(channel);
        if (channel < 4) Primary.SetDreq(channel, asserted);
        else if (channel > 4) Secondary.SetDreq(channel - 4, asserted);
    }

    public bool TryNextAddress(int channel, out uint address, out bool terminalCount)
    {
        ValidateChannel(channel);
        if (channel < 4)
        {
            if (!Primary.TryNextAddress(channel, out var offset, out terminalCount))
            {
                address = 0;
                return false;
            }
            address = ((uint)_pages[PageRegisterPort(channel) - 0x80] << 16) | offset;
            return true;
        }

        if (channel > 4 && Secondary.TryNextAddress(channel - 4, out var wordOffset, out terminalCount))
        {
            address = WordChannelAddress(channel, wordOffset);
            return true;
        }
        address = 0;
        terminalCount = false;
        return false;
    }

    public bool TryNextTransfer(int channel, out uint address, out bool terminalCount)
    {
        ValidateChannel(channel);
        if (channel < 4)
        {
            if (!Primary.TryNextTransfer(channel, out var offset, out terminalCount))
            {
                address = 0;
                return false;
            }
            address = ((uint)_pages[PageRegisterPort(channel) - 0x80] << 16) | offset;
            return true;
        }

        if (channel > 4 && Secondary.TryNextTransfer(channel - 4, out var wordOffset, out terminalCount))
        {
            address = WordChannelAddress(channel, wordOffset);
            return true;
        }
        address = 0;
        terminalCount = false;
        return false;
    }

    public void Reset()
    {
        Array.Clear(_pages);
        Primary.Reset();
        Secondary.Reset();
    }

    public void Advance(long cycles)
    {
        Primary.Advance(cycles);
        Secondary.Advance(cycles);
    }

    /// <summary>Kana³y 5–7 (s³owa): A1–A16 z 8237, A17–A23 z rejestru stron; bit 0 rejestru jest ignorowany (IBM PC AT Technical Reference, DMA page registers).</summary>
    private uint WordChannelAddress(int channel, ushort wordOffset) =>
        (((uint)(_pages[PageRegisterPort(channel) - 0x80] & 0xFE) << 16) | ((uint)wordOffset << 1)) & 0x00FF_FFFF;

    private static int PageRegisterPort(int channel) => channel switch
    {
        0 => 0x87,
        1 => 0x83,
        2 => 0x81,
        3 => 0x82,
        5 => 0x8B,
        6 => 0x89,
        7 => 0x8A,
        _ => throw new ArgumentOutOfRangeException(nameof(channel))
    };

    private static void ValidateChannel(int channel)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(channel);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(channel, 7);
    }
    private static void ValidateControllerState(Dma8237State state)
    {
        if (state.Address is not { Length: 4 } || state.Count is not { Length: 4 }
            || state.BaseAddress is not { Length: 4 } || state.BaseCount is not { Length: 4 }
            || state.Mode is not { Length: 4 } || state.BlockTransferActive is not { Length: 4 }
            || state.SingleRequestConsumed is not { Length: 4 } || state.ServiceActive is not { Length: 4 }
            || state.PriorityBase is < 0 or > 3 || (state.TerminalCount & 0xF0) != 0
            || (state.Request & 0xF0) != 0 || (state.Mask & 0xF0) != 0 || (state.Dreq & 0xF0) != 0)
            throw new InvalidDataException("AT DMA controller state is invalid.");
    }
}
