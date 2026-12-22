using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

// perf-reviewed 2026-12-03: dwa Pic8259 w polach, bez alokacji; Advance/TryAcknowledge wołane raz na krok maszyny, bez LINQ. Brak pomiaru przed/po (klasa nowa).
public sealed class CascadedPic8259 : IPortMapped
{
    private readonly Pic8259 _master = new();
    private readonly Pic8259 _slave = new(0x70);
    private bool _cascadeAsserted;

    public string Name => "Dual Intel 8259A PIC";
    public bool InterruptPending
    {
        get
        {
            SynchronizeCascadeRequest();
            return _master.InterruptPending;
        }
    }

    /// <summary>Tani test (bez priorytetów): jakiekolwiek niezamaskowane żądanie na master (w tym kaskada z slave). Może być fałszywie dodatnie.</summary>
    public bool UnmaskedRequestPending => (_master.RequestRegister & ~_master.MaskRegister) != 0;

    public Pic8259 Master => _master;
    public Pic8259 Slave => _slave;
    public IReadOnlyList<PortRange> Ports { get; } = [new(0x20, 0x21), new(0xA0, 0xA1)];
    public CascadedPic8259State CaptureState()
    {
        SynchronizeCascadeRequest();
        return new CascadedPic8259State(_master.CaptureState(), _slave.CaptureState());
    }

    public static void ValidateState(CascadedPic8259State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidatePicState(state.Master);
        ValidatePicState(state.Slave);
    }

    public void RestoreState(CascadedPic8259State state)
    {
        ValidateState(state);
        _master.RestoreState(state.Master);
        _slave.RestoreState(state.Slave);
        _cascadeAsserted = _slave.InterruptPending;
    }

    public void RequestIrq(int irq)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(irq);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(irq, 16);
        if (irq < 8) _master.RequestIrq(irq);
        else _slave.RequestIrq(irq - 8);
        SynchronizeCascadeRequest();
    }

    /// <summary>Zdejmuje żądanie IRQ (linia poziomowa, np. bufor 8042 już odczytany).</summary>
    public void ClearIrq(int irq)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(irq);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(irq, 16);
        if (irq < 8) _master.SetIrqRequest(irq, false);
        else _slave.SetIrqRequest(irq - 8, false);
        SynchronizeCascadeRequest();
    }

    public bool TryAcknowledge(out byte vector)
    {
        SynchronizeCascadeRequest();
        if (!_master.TryAcknowledge(out vector)) return false;
        if (vector == _master.VectorBase + 2)
        {
            _cascadeAsserted = false;
            if (_slave.TryAcknowledge(out var slaveVector)) vector = slaveVector;
        }
        SynchronizeCascadeRequest();
        return true;
    }

    public byte In(ushort port)
    {
        SynchronizeCascadeRequest();
        return port switch
        {
            0x20 or 0x21 => _master.In(port),
            0xA0 or 0xA1 => _slave.In(port),
            _ => 0xFF
        };
    }

    public void Out(ushort port, byte value)
    {
        switch (port)
        {
            case 0x20 or 0x21: _master.Out(port, value); break;
            case 0xA0 or 0xA1: _slave.Out(port, value); break;
        }
        SynchronizeCascadeRequest();
    }

    public void Reset()
    {
        _master.Reset();
        _slave.Reset();
        _cascadeAsserted = false;
    }

    public void Advance(long cycles)
    {
        _master.Advance(cycles);
        _slave.Advance(cycles);
    }

    private void SynchronizeCascadeRequest()
    {
        var asserted = _slave.InterruptPending;
        if (asserted == _cascadeAsserted) return;
        _cascadeAsserted = asserted;
        _master.SetIrqRequest(2, asserted);
    }
    private static void ValidatePicState(Pic8259State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if ((state.VectorBase & 7) != 0 || state.InitializationStep is < 0 or > 3 || state.PriorityBase is < 0 or > 7)
            throw new InvalidDataException("Cascaded PIC state is invalid.");
    }
}
