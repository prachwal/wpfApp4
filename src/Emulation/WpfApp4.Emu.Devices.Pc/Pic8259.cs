using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Pc;

public sealed class Pic8259 : IPortMapped
{
    private readonly byte _defaultVectorBase;
    private byte _request;
    private byte _inService;
    private byte _mask;
    private byte _vectorBase = 0x08;
    private bool _readInService;
    private int _initializationStep;
    private bool _singleMode;
    private bool _needsIcw4;
    private bool _autoEoi;
    private bool _rotateInAutoEoi;
    private bool _specialMaskMode;
    private bool _bufferedMode;
    private bool _isMaster = true;
    private byte _cascadeConfiguration;
    private int _priorityBase = 7;

    public Pic8259(byte vectorBase = 0x08)
    {
        _defaultVectorBase = (byte)(vectorBase & 0xF8);
        _vectorBase = _defaultVectorBase; // po zasileniu przed ICW2 (np. kaskadowy slave 70h), jak po resecie
    }

    public string Name => "Intel 8259 PIC";
    public byte VectorBase => _vectorBase;
    public byte CascadeConfiguration => _cascadeConfiguration;
    public bool IsMaster => _isMaster;

    /// <summary>Migawki rejestrów IRR/ISR/IMR bez skutków ubocznych (diagnostyka). Odczyt przez porty zmienia tryb OCW3.</summary>
    public byte RequestRegister => _request;
    public byte InServiceRegister => _inService;
    public byte MaskRegister => _mask;
    public bool InterruptPending
    {
        get
        {
            var irq = FindHighestPriority((byte)(_request & ~_mask));
            var currentInService = FindHighestPriority(_specialMaskMode ? (byte)(_inService & ~_mask) : _inService);
            return irq >= 0 && (currentInService < 0 || IsHigherPriority(irq, currentInService));
        }
    }

    public void RequestIrq(int irq)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(irq);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(irq, 8);
        _request |= (byte)(1 << irq);
    }

    public void SetIrqRequest(int irq, bool requested)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(irq);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(irq, 8);
        var bit = (byte)(1 << irq);
        _request = requested ? (byte)(_request | bit) : (byte)(_request & ~bit);
    }

    public bool TryAcknowledge(out byte vector)
    {
        var pending = (byte)(_request & ~_mask);
        var irq = FindHighestPriority(pending);
        if (irq < 0)
        {
            vector = 0;
            return false;
        }

        var currentInService = FindHighestPriority(_specialMaskMode ? (byte)(_inService & ~_mask) : _inService);
        if (currentInService >= 0 && !IsHigherPriority(irq, currentInService))
        {
            vector = 0;
            return false;
        }

        _request &= (byte)~(1 << irq);
        if (!_autoEoi) _inService |= (byte)(1 << irq);
        else if (_rotateInAutoEoi) _priorityBase = irq;
        vector = (byte)(_vectorBase + irq);
        return true;
    }

    public byte In(ushort port) => (port & 1) == 0
        ? _readInService ? _inService : _request
        : _mask;

    public void Out(ushort port, byte value)
    {
        if ((port & 1) != 0)
        {
            if (_initializationStep != 0)
            {
                switch (_initializationStep)
                {
                    case 1:
                        _vectorBase = (byte)(value & 0xF8);
                        _initializationStep = _singleMode ? (_needsIcw4 ? 3 : 0) : 2;
                        break;
                    case 2:
                        _cascadeConfiguration = value;
                        _initializationStep = _needsIcw4 ? 3 : 0;
                        break;
                    case 3:
                        _autoEoi = (value & 0x02) != 0;
                        _bufferedMode = (value & 0x08) != 0;
                        _isMaster = !_bufferedMode || (value & 0x04) != 0;
                        _initializationStep = 0;
                        break;
                }
            }
            else
            {
                _mask = value;
            }
            return;
        }

        if ((value & 0x10) != 0)
        {
            _request = _inService = _mask = 0;
            _initializationStep = 1;
            _singleMode = (value & 0x02) != 0;
            _needsIcw4 = (value & 0x01) != 0;
            _autoEoi = false;
            _rotateInAutoEoi = false;
            _bufferedMode = false;
            _isMaster = true;
            _priorityBase = 7;
            _specialMaskMode = false;
            _cascadeConfiguration = 0;
            _readInService = false;
        }
        else if ((value & 0x08) != 0)
        {
            if ((value & 0x40) != 0) _specialMaskMode = (value & 0x20) != 0;
            if ((value & 0x02) != 0)
                _readInService = (value & 0x01) != 0;
        }
        else if ((value & 0x18) == 0)
        {
            var rotate = (value & 0x80) != 0;
            var specific = (value & 0x40) != 0;
            var eoi = (value & 0x20) != 0;
            var level = value & 7;
            if (eoi)
            {
                var service = _specialMaskMode ? (byte)(_inService & ~_mask) : _inService;
                var irq = specific ? level : FindHighestPriority(service);
                if (irq >= 0)
                    _inService &= (byte)~(1 << irq);
                if (rotate && (specific || irq >= 0)) _priorityBase = specific ? level : irq;
            }
            else if (rotate && specific)
            {
                _priorityBase = level;
            }
            else if (rotate) _rotateInAutoEoi = true;
            else if (!specific) _rotateInAutoEoi = false;
        }
    }

    /// <summary>Migawka rejestrów IRR/ISR/IMR, wektora i sekwencji ICW/OCW do zapisu stanu.</summary>
    public Pic8259State CaptureState() => new(_request, _inService, _mask, _vectorBase, _readInService, _initializationStep,
        _singleMode, _needsIcw4, _autoEoi, _rotateInAutoEoi, _specialMaskMode, _bufferedMode, _isMaster, _cascadeConfiguration, _priorityBase);

    /// <summary>Przywraca stan z <see cref="CaptureState"/>. Nie zgłasza przerwań.</summary>
    public void RestoreState(Pic8259State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _request = state.Request;
        _inService = state.InService;
        _mask = state.Mask;
        _vectorBase = state.VectorBase;
        _readInService = state.ReadInService;
        _initializationStep = state.InitializationStep;
        _singleMode = state.SingleMode;
        _needsIcw4 = state.NeedsIcw4;
        _autoEoi = state.AutoEoi;
        _rotateInAutoEoi = state.RotateInAutoEoi;
        _specialMaskMode = state.SpecialMaskMode;
        _bufferedMode = state.BufferedMode;
        _isMaster = state.IsMaster;
        _cascadeConfiguration = state.CascadeConfiguration;
        _priorityBase = state.PriorityBase;
    }

    public void Reset()
    {
        _request = _inService = _mask = 0;
        _vectorBase = _defaultVectorBase;
        _readInService = false;
        _initializationStep = 0;
        _singleMode = _needsIcw4 = false;
        _autoEoi = false;
        _rotateInAutoEoi = false;
        _specialMaskMode = false;
        _bufferedMode = false;
        _isMaster = true;
        _cascadeConfiguration = 0;
        _priorityBase = 7;
    }

    public void Advance(long cycles) { }

    private int FindHighestPriority(byte requests)
    {
        for (var offset = 1; offset <= 8; offset++)
        {
            var irq = (_priorityBase + offset) & 7;
            if ((requests & (1 << irq)) != 0) return irq;
        }
        return -1;
    }

    private bool IsHigherPriority(int left, int right) => PriorityRank(left) < PriorityRank(right);

    private int PriorityRank(int irq) => (irq - ((_priorityBase + 1) & 7) + 8) & 7;
}
