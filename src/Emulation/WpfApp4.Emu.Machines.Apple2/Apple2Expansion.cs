using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>A card installed in one of the Apple II's eight expansion slots.</summary>
public interface IApple2ExpansionCard : IDevice
{
    byte ReadIo(uint offset);
    void WriteIo(uint offset, byte value);
    byte ReadRom(uint offset);
    byte ReadExpansionRom(uint offset);
    bool HasSlotRom { get; }
    void WriteExpansion(uint offset, byte value);
    bool HasExpansionRom { get; }
}

/// <summary>Optional interface for slot cards that assert the Apple II IRQ line.</summary>
public interface IApple2InterruptCard : IApple2ExpansionCard
{
    bool InterruptPending { get; }
}

/// <summary>Optional interface for slot cards that map I/O into their $Cn00-$CnFF slot space.</summary>
public interface IApple2SlotSpaceCard : IApple2ExpansionCard
{
    bool HasSlotSpaceIo { get; }
    byte ReadSlotSpace(uint offset);
    void WriteSlotSpace(uint offset, byte value);
}

/// <summary>Optional interface for slot 0 banked RAM cards ($D000-$FFFF).</summary>
public interface IApple2BankedRamCard : IApple2ExpansionCard
{
    bool ReadsMemory { get; }
    byte ReadMemory(uint address);
    void WriteMemory(uint address, byte value);
}

/// <summary>Apple II slot bus and the card currently selected for the shared $C800 window.</summary>
public sealed class Apple2ExpansionBus : IDevice
{
    public const int SlotCount = 8;
    private readonly IApple2ExpansionCard?[] _cards = new IApple2ExpansionCard[SlotCount];
    private int _selectedSlot = -1;
    private Action<bool>? _irqSink;

    public int SelectedSlot => _selectedSlot;
    public string Name => $"Apple II expansion slots ({_cards.Count(card => card is not null)} cards)";

    public IApple2ExpansionCard? GetCard(int slot) => _cards[ValidateSlot(slot)];

    public int FindSlot<TCard>() where TCard : class, IApple2ExpansionCard
    {
        for (int i = 0; i < _cards.Length; i++)
        {
            if (_cards[i] is TCard) return i;
        }
        return -1;
    }

    public TCard? FindCard<TCard>() where TCard : class, IApple2ExpansionCard
    {
        for (int i = 0; i < _cards.Length; i++)
        {
            if (_cards[i] is TCard card) return card;
        }
        return null;
    }

    public bool InterruptPending
    {
        get
        {
            for (int i = 0; i < _cards.Length; i++)
            {
                if (_cards[i] is IApple2InterruptCard { InterruptPending: true }) return true;
                if (_cards[i] is Apple2SuperSerialCard { Acia.Irq: true }) return true;
            }
            return false;
        }
    }

    public void SetIrqSink(Action<bool> irqSink)
    {
        ArgumentNullException.ThrowIfNull(irqSink);
        _irqSink = irqSink;
        SynchronizeIrq();
    }

    public void Insert(int slot, IApple2ExpansionCard card)
    {
        ArgumentNullException.ThrowIfNull(card);
        slot = ValidateSlot(slot);
        if (_cards[slot] is not null)
        {
            throw new InvalidOperationException($"Apple II slot {slot} is occupied.");
        }

        _cards[slot] = card;
        SynchronizeIrq();
    }

    public IApple2ExpansionCard? Remove(int slot)
    {
        slot = ValidateSlot(slot);
        if (_selectedSlot == slot) _selectedSlot = -1;
        IApple2ExpansionCard? card = _cards[slot];
        _cards[slot] = null;
        SynchronizeIrq();
        return card;
    }

    public byte Read(uint address)
    {
        if (address is >= 0xC080 and <= 0xC0FF)
        {
            int slot = (int)((address - 0xC080) >> 4);
            byte value = _cards[slot]?.ReadIo(address & 0x0F) ?? 0xFF;
            SynchronizeIrq();
            return value;
        }

        if (address is >= 0xC100 and <= 0xC7FF)
        {
            int slot = (int)((address >> 8) & 7);
            if (slot == 0) return 0xFF;
            IApple2ExpansionCard? card = _cards[slot];
            if (card is IApple2SlotSpaceCard { HasSlotSpaceIo: true } slotSpace)
            {
                byte value = slotSpace.ReadSlotSpace(address & 0xFF);
                SynchronizeIrq();
                return value;
            }
            if (card is not { HasSlotRom: true }) return 0xFF;
            _selectedSlot = slot;
            return card.ReadRom(address & 0xFF);
        }

        if (address is >= 0xC800 and <= 0xCFFE && _selectedSlot >= 0)
        {
            IApple2ExpansionCard? card = _cards[_selectedSlot];
            if (card is not { HasExpansionRom: true }) card = FindCard<Apple2EightyColumnCard>();
            return card is { HasExpansionRom: true } ? card.ReadExpansionRom(address - 0xC800) : (byte)0xFF;
        }

        if (address == 0xCFFF)
        {
            int slot = _selectedSlot;
            _selectedSlot = -1;
            IApple2ExpansionCard? card = slot >= 0 ? _cards[slot] : null;
            return card is { HasExpansionRom: true } ? card.ReadExpansionRom(0x7FF) : (byte)0xFF;
        }

        return 0xFF;
    }

    public void Write(uint address, byte value)
    {
        if (address is >= 0xC080 and <= 0xC0FF)
        {
            int slot = (int)((address - 0xC080) >> 4);
            _cards[slot]?.WriteIo(address & 0x0F, value);
            SynchronizeIrq();
        }
        else if (address is >= 0xC100 and <= 0xC7FF)
        {
            int slot = (int)((address >> 8) & 7);
            if (slot != 0)
            {
                IApple2ExpansionCard? card = _cards[slot];
                if (card is IApple2SlotSpaceCard { HasSlotSpaceIo: true } slotSpace)
                {
                    slotSpace.WriteSlotSpace(address & 0xFF, value);
                    SynchronizeIrq();
                }
                if (card is { HasExpansionRom: true }) _selectedSlot = slot;
            }
        }
        else if (address is >= 0xC800 and <= 0xCFFF)
        {
            IApple2ExpansionCard? card = _selectedSlot >= 0 ? _cards[_selectedSlot] : null;
            if (card is not { HasExpansionRom: true }) card = FindCard<Apple2EightyColumnCard>();
            card?.WriteExpansion(address - 0xC800, value);
            if (address == 0xCFFF) _selectedSlot = -1;
        }
    }

    public void Reset()
    {
        _selectedSlot = -1;
        foreach (IApple2ExpansionCard? card in _cards) card?.Reset();
        SynchronizeIrq();
    }

    public void Advance(long cycles)
    {
        foreach (IApple2ExpansionCard? card in _cards) card?.Advance(cycles);
        SynchronizeIrq();
    }

    private void SynchronizeIrq() => _irqSink?.Invoke(InterruptPending);

    private static int ValidateSlot(int slot)
    {
        if ((uint)slot >= SlotCount) throw new ArgumentOutOfRangeException(nameof(slot));
        return slot;
    }
}
