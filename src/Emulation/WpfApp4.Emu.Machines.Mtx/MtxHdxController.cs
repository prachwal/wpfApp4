namespace WpfApp4.Emu.Machines.Mtx;

// Host ports and selection sequence from Memotech FORMAT.COM, FDX54SYS.
// READ(6)/WRITE(6) follow the Xebec S1410 SASI manual. The attached image
// uses 256-byte linear blocks as a local convention, independent of HDX geometry.
// FORMAT DRIVE and FORMAT TRACK return check condition because their geometry is unknown.
internal sealed class MtxHdxController
{
    private const int BlockSize = 256;
    private enum Phase : byte
    {
        Idle = 0,
        Command = 0xb0,
        DataOut = 0x90,
        DataIn = 0x98,
        Status = 0xb8,
        Message = 0xf8,
    }

    private readonly byte[] _image;
    private readonly bool _writable;
    private readonly byte[] _command = new byte[6];
    private Phase _phase;
    private byte _selection;
    private byte _status;
    private int _position;
    private int _offset;
    private int _end;
    private byte[]? _writeBuffer;

    public MtxHdxController(byte[] image, bool writable)
    {
        if (image.Length == 0 || image.Length % BlockSize != 0)
            throw new ArgumentException("Expected a non-empty image with 256-byte blocks.", nameof(image));
        _image = image;
        _writable = writable;
    }

    public void Reset()
    {
        _phase = Phase.Idle;
        _selection = 0;
        _writeBuffer = null;
    }

    public byte ReadStatus() => (byte)_phase;

    public byte ReadData()
    {
        switch (_phase)
        {
            case Phase.DataIn:
                byte data = _image[_position++];
                if (_position == _end) Complete(0);
                return data;
            case Phase.Status:
                _phase = Phase.Message;
                return _status;
            case Phase.Message:
                Reset();
                return 0;
            default:
                return 0xff;
        }
    }

    public void WriteControl(byte value)
    {
        if (_phase == Phase.Idle && (value & 0x40) != 0 && _selection == 1)
        {
            _position = 0;
            _phase = Phase.Command;
        }
    }

    public void WriteData(byte value)
    {
        switch (_phase)
        {
            case Phase.Idle:
                _selection = value;
                break;
            case Phase.Command:
                _command[_position++] = value;
                if (_position == _command.Length) Execute();
                break;
            case Phase.DataOut:
                _writeBuffer![_position++] = value;
                if (_position == _writeBuffer.Length)
                {
                    _writeBuffer.CopyTo(_image, _offset);
                    Complete(0);
                }
                break;
        }
    }

    private void Execute()
    {
        int block = ((_command[1] & 0x1f) << 16) | (_command[2] << 8) | _command[3];
        int count = _command[4] == 0 ? 256 : _command[4];
        if ((_command[1] & 0xe0) != 0)
        {
            Complete(2);
            return;
        }
        switch (_command[0])
        {
            case 0:
                Complete(0); // TEST UNIT READY.
                break;
            case 0x08 or 0x0a when block + count <= _image.Length / BlockSize
                && (_command[0] == 0x08 || _writable):
                _offset = block * BlockSize;
                int length = count * BlockSize;
                if (_command[0] == 0x08)
                {
                    _position = _offset;
                    _end = _offset + length;
                    _phase = Phase.DataIn;
                }
                else
                {
                    _writeBuffer = new byte[length];
                    _position = 0;
                    _phase = Phase.DataOut;
                }
                break;
            default:
                Complete(2);
                break;
        }
    }

    private void Complete(byte status)
    {
        _status = status;
        _writeBuffer = null;
        _phase = Phase.Status;
    }
}
