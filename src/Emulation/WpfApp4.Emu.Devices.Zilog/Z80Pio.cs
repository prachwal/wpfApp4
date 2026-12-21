using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Z80Pio;

/// <summary>Snapshot of Z80 PIO internal registers for save-state persistence.</summary>
public sealed record Z80PioStateSnapshot(
    int[] Modes,
    byte[] Inputs,
    byte[] InputLatches,
    byte[] Outputs,
    byte[] IoSelect,
    byte[] InterruptMask,
    byte[] InterruptVectors,
    bool[] Strobe,
    byte[] InterruptControl,
    bool[] InterruptPending,
    bool[] InterruptConditionActive,
    bool[] ExpectsMask,
    bool[] ExpectsInterruptMask,
    byte InterruptVector,
    bool[]? Ready = null);

/// <summary>
/// Zilog Z80 Parallel I/O (PIO) controller supporting modes 0 (output), 1 (input), 2 (bidirectional, port A only) and 3 (bit control).
/// Mode 2 is simplified: the handshake lines of port B are not modelled, a strobe on port A latches the input register.
/// </summary>
public sealed class Z80Pio : IPortMapped
{
    private enum PioMode
    {
        Output = 0,
        Input = 1,
        Bidirectional = 2,
        BitControl = 3
    }

    private readonly PioMode[] _modes = [PioMode.Input, PioMode.Input];
    private readonly byte[] _inputs = new byte[2];
    private readonly byte[] _inputLatches = new byte[2];
    private readonly byte[] _outputs = new byte[2];
    private readonly byte[] _ioSelect = [0xFF, 0xFF];
    private readonly byte[] _interruptMask = [0xFF, 0xFF];
    private readonly byte[] _interruptVectors = new byte[2];
    private readonly bool[] _strobe = new bool[2];
    private readonly bool[] _ready = new bool[2];
    private readonly byte[] _interruptControl = new byte[2];
    private readonly bool[] _interruptPending = new bool[2];
    private readonly bool[] _interruptConditionActive = new bool[2];
    private readonly bool[] _expectsMask = new bool[2];
    private readonly bool[] _expectsInterruptMask = new bool[2];

    public string Name => "Z80 PIO";

    public byte PortAInput
    {
        get => _inputs[0];
        set
        {
            _inputs[0] = value;
            EvaluateInterrupt(0);
        }
    }

    public byte PortBInput
    {
        get => _inputs[1];
        set
        {
            _inputs[1] = value;
            EvaluateInterrupt(1);
        }
    }

    public event Action<byte>? PortAOutput;

    public event Action<byte>? PortBOutput;

    public bool InterruptRequested =>
        (_interruptPending[0] && (_interruptControl[0] & 0x80) != 0)
        || (_interruptPending[1] && (_interruptControl[1] & 0x80) != 0);

    public byte InterruptVector { get; private set; }

    public byte? PendingInterruptVector =>
        _interruptPending[0] && (_interruptControl[0] & 0x80) != 0 ? _interruptVectors[0] :
        _interruptPending[1] && (_interruptControl[1] & 0x80) != 0 ? _interruptVectors[1] : null;

    public bool IsReady(int port)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)port, 1u);
        return _ready[port];
    }

    public byte OutputLatch(int port)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)port, 1u);
        return _outputs[port];
    }

    public byte OutputMask(int port)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)port, 1u);
        return _modes[port] switch { PioMode.Output or PioMode.Bidirectional => 0xff,
            PioMode.BitControl => (byte)~_ioSelect[port], _ => 0 };
    }

    public byte In(ushort port) => port switch
    {
        0 => ReadData(0),
        1 => ReadData(1),
        2 or 3 => 0xFF,
        _ => 0xFF
    };

    public void Out(ushort port, byte value)
    {
        switch (port)
        {
            case 0 or 1:
                WriteData(port, value);
                break;
            case 2 or 3:
                WriteControl(port - 2, value);
                break;
        }
    }

    public void SetStrobe(int port, bool asserted)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)port, 1u);

        bool releasedEdge = !asserted && _strobe[port];
        _strobe[port] = asserted;
        if (asserted && _modes[port] is PioMode.Input or PioMode.Bidirectional)
        {
            _inputLatches[port] = _inputs[port];
        }
        if (!releasedEdge || _modes[port] is not (PioMode.Input or PioMode.Output or PioMode.Bidirectional)
            || (_modes[port] == PioMode.Output && !_ready[port]))
        {
            return;
        }
        _ready[port] = false;
        EvaluateInterrupt(port, strobe: true);
    }

    public bool TryAcknowledgeInterrupt(out byte vector)
    {
        for (int port = 0; port < 2; port++)
        {
            if (!_interruptPending[port] || (_interruptControl[port] & 0x80) == 0)
            {
                continue;
            }

            _interruptPending[port] = false;
            vector = _interruptVectors[port];
            return true;
        }

        vector = 0;
        return false;
    }

    public void Reset()
    {
        bool portAOutputChanged = GetOutput(0) != 0;
        bool portBOutputChanged = GetOutput(1) != 0;

        Array.Fill(_modes, PioMode.Input);
        Array.Clear(_inputs);
        Array.Clear(_outputs);
        Array.Fill(_ioSelect, (byte)0xFF);
        Array.Fill(_interruptMask, (byte)0xFF);
        Array.Clear(_strobe);
        Array.Clear(_ready);
        Array.Clear(_interruptControl);
        Array.Clear(_interruptPending);
        Array.Clear(_interruptConditionActive);
        Array.Clear(_inputLatches);
        Array.Clear(_expectsMask);
        Array.Clear(_expectsInterruptMask);
        Array.Clear(_interruptVectors);
        InterruptVector = 0;

        if (portAOutputChanged)
        {
            PortAOutput?.Invoke(0);
        }

        if (portBOutputChanged)
        {
            PortBOutput?.Invoke(0);
        }
    }

    public void Advance(long cycles)
    {
    }

    public Z80PioStateSnapshot CaptureState() => new(
        [(int)_modes[0], (int)_modes[1]],
        (byte[])_inputs.Clone(),
        (byte[])_inputLatches.Clone(),
        (byte[])_outputs.Clone(),
        (byte[])_ioSelect.Clone(),
        (byte[])_interruptMask.Clone(),
        (byte[])_interruptVectors.Clone(),
        (bool[])_strobe.Clone(),
        (byte[])_interruptControl.Clone(),
        (bool[])_interruptPending.Clone(),
        (bool[])_interruptConditionActive.Clone(),
        (bool[])_expectsMask.Clone(),
        (bool[])_expectsInterruptMask.Clone(),
        InterruptVector,
        (bool[])_ready.Clone());

    public void RestoreState(Z80PioStateSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        for (int i = 0; i < 2; i++)
        {
            _modes[i] = Enum.IsDefined((PioMode)snapshot.Modes[i]) ? (PioMode)snapshot.Modes[i] : PioMode.Input;
            _inputs[i] = snapshot.Inputs[i];
            _inputLatches[i] = snapshot.InputLatches[i];
            _outputs[i] = snapshot.Outputs[i];
            _ioSelect[i] = snapshot.IoSelect[i];
            _interruptMask[i] = snapshot.InterruptMask[i];
            _interruptVectors[i] = snapshot.InterruptVectors[i];
            _strobe[i] = snapshot.Strobe[i];
            _ready[i] = snapshot.Ready?[i] ?? false;
            _interruptControl[i] = snapshot.InterruptControl[i];
            _interruptPending[i] = snapshot.InterruptPending[i];
            _interruptConditionActive[i] = snapshot.InterruptConditionActive[i];
            _expectsMask[i] = snapshot.ExpectsMask[i];
            _expectsInterruptMask[i] = snapshot.ExpectsInterruptMask[i];
        }

        InterruptVector = snapshot.InterruptVector;
    }

    private byte ReadData(int port)
    {
        if (_modes[port] == PioMode.Output) return _outputs[port];
        if (_modes[port] == PioMode.BitControl)
            return (byte)((_inputs[port] & _ioSelect[port]) | (_outputs[port] & ~_ioSelect[port]));
        if (!_strobe[port]) _inputLatches[port] = _inputs[port];
        _ready[port] = true;
        return _inputLatches[port];
    }

    private void WriteData(int port, byte value)
    {
        if (_modes[port] is not (PioMode.Output or PioMode.BitControl or PioMode.Bidirectional))
        {
            return;
        }

        _outputs[port] = value;
        if (_modes[port] == PioMode.Output) _ready[port] = true;
        EmitOutput(port);
        if (_modes[port] == PioMode.BitControl)
        {
            EvaluateInterrupt(port);
        }
    }

    private void EmitOutput(int port)
    {
        byte output = GetOutput(port);
        if (port == 0)
        {
            PortAOutput?.Invoke(output);
        }
        else
        {
            PortBOutput?.Invoke(output);
        }
    }

    private byte GetOutput(int port) => _modes[port] == PioMode.BitControl
        ? (byte)(_outputs[port] & ~_ioSelect[port])
        : _modes[port] is PioMode.Output or PioMode.Bidirectional ? _outputs[port] : (byte)0;

    private void WriteControl(int port, byte value)
    {
        if (_expectsMask[port])
        {
            _ioSelect[port] = value;
            _expectsMask[port] = false;
            EmitOutput(port);
            EvaluateInterrupt(port);
            return;
        }

        if (_expectsInterruptMask[port])
        {
            _interruptMask[port] = value;
            _expectsInterruptMask[port] = false;
            _interruptConditionActive[port] = false;
            EvaluateInterrupt(port);
            return;
        }

        if ((value & 1) == 0)
        {
            InterruptVector = _interruptVectors[port] = (byte)(value & 0xFE);
            return;
        }

        if ((value & 0x0F) == 0x0F)
        {
            PioMode mode = (PioMode)(value >> 6);
            if (mode == PioMode.Bidirectional && port != 0)
            {
                return; // UM0081: mode 2 exists only on port A
            }

            _modes[port] = mode;
            _ready[port] = false;
            _expectsMask[port] = mode == PioMode.BitControl;
            _interruptConditionActive[port] = false;
            if (mode is PioMode.Output or PioMode.Bidirectional)
            {
                EmitOutput(port);
            }

            return;
        }

        if ((value & 0x0F) == 0x07)
        {
            _interruptControl[port] = value;
            if ((value & 0x10) != 0)
            {
                _interruptPending[port] = false;
            }

            _expectsInterruptMask[port] = (value & 0x10) != 0;
            if (!_expectsInterruptMask[port])
            {
                _interruptConditionActive[port] = false;
                EvaluateInterrupt(port);
            }

            return;
        }

        if ((value & 0x0F) == 0x03)
        {
            // UM0081 "interrupt disable word": only D7 (enable) is taken, D6:D5 (AND/OR, polarity) stay as programmed.
            _interruptControl[port] = (byte)((_interruptControl[port] & 0x7F) | (value & 0x80));
            _interruptConditionActive[port] = false;
            EvaluateInterrupt(port);
        }
    }

    private void EvaluateInterrupt(int port, bool strobe = false)
    {
        if (_modes[port] is PioMode.Input or PioMode.Output or PioMode.Bidirectional)
        {
            if (strobe && (_interruptControl[port] & 0x80) != 0)
            {
                _interruptPending[port] = true;
            }

            return;
        }

        if (_modes[port] != PioMode.BitControl)
        {
            return;
        }

        byte monitoredBits = (byte)~_interruptMask[port];
        bool activeHigh = (_interruptControl[port] & 0x20) != 0;
        bool andMode = (_interruptControl[port] & 0x40) != 0;
        byte portData = (byte)((_inputs[port] & _ioSelect[port]) | (_outputs[port] & ~_ioSelect[port]));
        byte activeBits = activeHigh ? portData : (byte)~portData;
        bool matched = monitoredBits != 0 && (andMode
            ? (activeBits & monitoredBits) == monitoredBits
            : (activeBits & monitoredBits) != 0);
        if (matched && !_interruptConditionActive[port] && (_interruptControl[port] & 0x80) != 0)
        {
            _interruptPending[port] = true;
        }

        _interruptConditionActive[port] = matched;
    }
}
