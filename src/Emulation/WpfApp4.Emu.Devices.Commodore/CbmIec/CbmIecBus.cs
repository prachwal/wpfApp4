using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Serial;

/// <summary>Wired-AND IEC lines and byte transfer between a Commodore KERNAL and attached devices.</summary>
public sealed class CbmIecBus : IDevice
{
    private readonly record struct LineState(bool AtNHigh, bool ClockReleased, bool DataReleased);

    private enum Transfer { Idle, Command, HostToDevice, DeviceToHost }

    private readonly List<ICbmIecDevice> _devices = [];
    private readonly List<CbmIecLineEndpoint> _lineEndpoints = [];
    private ICbmIecDevice? _listener;
    private ICbmIecDevice? _talker;
    private byte _listenSecondary, _talkSecondary;
    private bool _listenOpenCommand;
    private bool _hostAtnLow, _hostClockLow, _hostDataLow, _deviceClockLow, _deviceDataLow;
    private bool _lineLevelMode;
    private int _inputBits, _eoiProbe, _eoiPulse;
    private byte _incoming;
    private int _outputBit = -1, _outputPhase, _talkerAcknowledge, _finalClockPulse;
    private bool _awaitingOutputStart, _awaitingEoiAcknowledge, _incomingAckPending;
    private byte _outgoing;

    private const int BitPhaseCycles = 100;
    private const int HandshakeCycles = 100;
    private const int EoiProbeCycles = 200;

    public bool AtNHigh => !_hostAtnLow;
    public bool ClockReleased => !(_hostClockLow || _deviceClockLow) && _lineEndpoints.All(endpoint => endpoint.ClockReleased);
    public bool DataReleased => !(_hostDataLow || _deviceDataLow) && _lineEndpoints.All(endpoint => endpoint.DataReleased);
    public bool IsActive => _transfer != Transfer.Idle;
    public bool IsLineLevelMode => _lineLevelMode;
    private Transfer _transfer;
    public string Name => "CBM IEC bus";
    public event Action? LinesChanged;

    public void Advance(long cycles) => AdvanceBus(cycles);

    public void Reset()
    {
        var before = CaptureLines();
        EndTransfer();
        _listener = _talker = null;
        _hostAtnLow = _hostClockLow = _hostDataLow = false;
        _deviceClockLow = _deviceDataLow = false;
        foreach (var endpoint in _lineEndpoints) endpoint.Release();
        _transfer = Transfer.Idle;
        NotifyLinesChanged(before);
    }

    public void Attach(ICbmIecDevice device)
    {
        ArgumentNullException.ThrowIfNull(device);
        _devices.RemoveAll(existing => existing.PrimaryAddress == device.PrimaryAddress);
        _devices.Add(device);
    }

    public void Detach(int primaryAddress)
    {
        var before = CaptureLines();
        _devices.RemoveAll(device => device.PrimaryAddress == primaryAddress);
        if (_listener?.PrimaryAddress == primaryAddress) _listener = null;
        if (_talker?.PrimaryAddress == primaryAddress) _talker = null;
        _transfer = Transfer.Idle;
        _deviceClockLow = _deviceDataLow = false;
        NotifyLinesChanged(before);
    }

    /// <summary>Switches to physical host/drive line exchange, bypassing virtual byte devices.</summary>
    public void EnableLineLevelMode()
    {
        if (_lineLevelMode) return;
        var before = CaptureLines();
        EndTransfer();
        _listener = _talker = null;
        _hostAtnLow = _hostClockLow = _hostDataLow = false;
        _deviceClockLow = _deviceDataLow = false;
        _transfer = Transfer.Idle;
        _lineLevelMode = true;
        foreach (var endpoint in _lineEndpoints) endpoint.Release();
        NotifyLinesChanged(before);
    }

    /// <summary>Adds one physical IEC participant. Its outputs are combined with wired-AND resolution.</summary>
    public CbmIecLineEndpoint ConnectLineEndpoint()
    {
        if (!_lineLevelMode) throw new InvalidOperationException("Physical IEC endpoints require line-level IEC mode.");
        var endpoint = new CbmIecLineEndpoint(this);
        _lineEndpoints.Add(endpoint);
        return endpoint;
    }

    internal void SetEndpointLines(CbmIecLineEndpoint endpoint, bool clockReleased, bool dataReleased)
    {
        if (!_lineEndpoints.Contains(endpoint)) throw new InvalidOperationException("IEC endpoint is not connected to this bus.");
        var before = CaptureLines();
        endpoint.SetLevels(clockReleased, dataReleased);
        NotifyLinesChanged(before);
    }

    public void SetHostAtn(bool released)
    {
        if (AtNHigh == released) return;
        var before = CaptureLines();
        if (!_lineLevelMode) EndTransfer();
        _hostAtnLow = !released;
        if (_lineLevelMode)
        {
            NotifyLinesChanged(before);
            return;
        }
        _transfer = released ? SelectDataTransfer() : Transfer.Command;
        if ((!released && _devices.Count != 0) || (released && _transfer == Transfer.HostToDevice && _listener is not null))
            ArmIncomingAcknowledge();
        NotifyLinesChanged(before);
    }

    public void SetHostClock(bool released)
    {
        var before = CaptureLines();
        bool wasReleased = ClockReleased;
        _hostClockLow = !released;
        bool nowReleased = ClockReleased;
        if (_lineLevelMode)
        {
            NotifyLinesChanged(before);
            return;
        }
        if (_transfer is Transfer.Command or Transfer.HostToDevice)
        {
            if (!released) _eoiProbe = 0;
            else if (!wasReleased && nowReleased)
            {
                if (_incomingAckPending)
                {
                    _incomingAckPending = false;
                    _deviceDataLow = false;
                    _eoiProbe = EoiProbeCycles;
                }
                else ShiftIncomingBit();
            }
        }
        NotifyLinesChanged(before);
    }

    public void SetHostData(bool released)
    {
        var before = CaptureLines();
        _hostDataLow = !released;
        NotifyLinesChanged(before);
    }

    public void AdvanceBus(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        if (_lineLevelMode || _transfer == Transfer.Idle || cycles == 0) return;
        for (long cycle = 0; cycle < cycles; cycle++)
        {
            var before = CaptureLines();
            AdvanceCycle();
            NotifyLinesChanged(before);
        }
    }

    private LineState CaptureLines() => new(AtNHigh, ClockReleased, DataReleased);

    private void NotifyLinesChanged(LineState before)
    {
        if (before != CaptureLines()) LinesChanged?.Invoke();
    }

    private void AdvanceCycle()
    {
        if (_transfer == Transfer.HostToDevice)
        {
            if (_eoiPulse > 0 && --_eoiPulse == 0) _deviceDataLow = false;
            else if (_eoiProbe > 0 && --_eoiProbe == 0 && ClockReleased)
            {
                _deviceDataLow = true;
                _eoiPulse = HandshakeCycles;
            }
            return;
        }

        if (_transfer != Transfer.DeviceToHost || _talker is null) return;
        if (_talkerAcknowledge > 0)
        {
            if (--_talkerAcknowledge == 0) { _deviceClockLow = false; _awaitingOutputStart = true; }
            return;
        }
        if (_awaitingOutputStart)
        {
            if (!_hostDataLow && ClockReleased)
            {
                if (_outputBit < 0) BeginOutgoingByte();
                else StartOutgoingBits();
            }
            return;
        }
        if (_awaitingEoiAcknowledge)
        {
            if (_hostDataLow) { _awaitingEoiAcknowledge = false; _awaitingOutputStart = true; }
            return;
        }
        if (_outputPhase > 0 && --_outputPhase > 0) return;
        if (_finalClockPulse > 0)
        {
            if (--_finalClockPulse == 0) { _deviceClockLow = false; _awaitingOutputStart = true; }
            return;
        }
        if (_deviceClockLow)
        {
            _deviceClockLow = false;
            _outputPhase = BitPhaseCycles;
            return;
        }
        if (++_outputBit == 8)
        {
            _outputBit = -1;
            _deviceDataLow = false;
            _deviceClockLow = true;
            _finalClockPulse = HandshakeCycles;
            return;
        }
        DriveOutgoingBit();
        _deviceClockLow = true;
        _outputPhase = BitPhaseCycles;
    }

    private void ShiftIncomingBit()
    {
        if (DataReleased) _incoming |= (byte)(1 << _inputBits);
        if (++_inputBits != 8) return;
        byte value = _incoming;
        _incoming = 0;
        _inputBits = 0;
        if (_transfer == Transfer.Command) ProcessCommand(value);
        else _listener?.Write(value);
        if (_listener is not null || _talker is not null)
        {
            _incomingAckPending = true;
            _deviceDataLow = true;
        }
    }

    private void ArmIncomingAcknowledge()
    {
        _incomingAckPending = true;
        _deviceDataLow = true;
    }

    private void ProcessCommand(byte command)
    {
        if (command is >= 0x20 and <= 0x3E) _listener = Find(command & 0x1F);
        else if (command == 0x3F) { _listener?.CloseChannel(); _listener = null; }
        else if (command is >= 0x40 and <= 0x5E) _talker = Find(command & 0x1F);
        else if (command == 0x5F) { _talker?.CloseChannel(); _talker = null; }
        else if (command is >= 0x60 and <= 0x7F)
        {
            byte secondary = (byte)(command & 0x1F);
            if (_listener is not null) { _listenSecondary = secondary; _listenOpenCommand = false; }
            if (_talker is not null) _talkSecondary = secondary;
        }
		else if (command is >= 0xE0 and <= 0xEF)
		{
			if (_listener is not null) { _listener.CloseSecondary((byte)(command & 0x0F)); _listener = null; }
			else if (_talker is not null) { _talkSecondary = (byte)(command & 0x0F); _talker.CloseSecondary(_talkSecondary); }
        }
        else if (command is >= 0xF0 and <= 0xFF && _listener is not null)
        {
            _listenSecondary = (byte)(command & 0x0F);
            _listenOpenCommand = true;
        }
    }

    private Transfer SelectDataTransfer()
    {
        _deviceClockLow = _deviceDataLow = false;
        if (_listener is not null)
        {
            _listener.OpenForHostWrite(_listenSecondary, _listenOpenCommand);
            return Transfer.HostToDevice;
        }
        if (_talker is not null)
        {
            _talker.OpenForHostRead(_talkSecondary, false);
            _deviceClockLow = true;
            _talkerAcknowledge = HandshakeCycles;
            return Transfer.DeviceToHost;
        }
        return Transfer.Idle;
    }

    private void EndTransfer()
    {
        if (_transfer == Transfer.HostToDevice) _listener?.CloseChannel();
        if (_transfer == Transfer.DeviceToHost) _talker?.CloseChannel();
        _deviceClockLow = _deviceDataLow = false;
        _inputBits = 0;
        _incoming = 0;
        _outputBit = -1;
        _outputPhase = _talkerAcknowledge = _finalClockPulse = 0;
        _incomingAckPending = false;
        _awaitingOutputStart = _awaitingEoiAcknowledge = false;
    }

    private void BeginOutgoingByte()
    {
        if (!_talker!.TryRead(out _outgoing)) return;
        _awaitingOutputStart = false;
        _outputBit = 0;
        if (!_talker.DataAvailable) { _awaitingEoiAcknowledge = true; return; }
        StartOutgoingBits();
    }

    private void StartOutgoingBits()
    {
        _awaitingOutputStart = false;
        DriveOutgoingBit();
        _deviceClockLow = true;
        _outputPhase = BitPhaseCycles;
    }

    private void DriveOutgoingBit() => _deviceDataLow = (_outgoing & (1 << _outputBit)) == 0;

    private ICbmIecDevice? Find(int address) => _devices.FirstOrDefault(device => device.PrimaryAddress == address);
}

public sealed class CbmIecLineEndpoint
{
    private readonly CbmIecBus _bus;

    internal CbmIecLineEndpoint(CbmIecBus bus) => _bus = bus;

    public bool ClockReleased { get; private set; } = true;
    public bool DataReleased { get; private set; } = true;

    public void SetLines(bool clockReleased, bool dataReleased) => _bus.SetEndpointLines(this, clockReleased, dataReleased);

    internal void SetLevels(bool clockReleased, bool dataReleased)
    {
        ClockReleased = clockReleased;
        DataReleased = dataReleased;
    }

    internal void Release() => SetLevels(true, true);
}
