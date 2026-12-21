using WpfApp4.Emu.Devices.Crtc;

namespace WpfApp4.Emu.Machines.Svi;

public sealed record Svi80ColumnState(byte[] Font, byte[] Ram, byte Bank, bool Display, Crtc6545State Crtc);

public sealed partial class SviBus
{
    public const int Column80FrameWidth = 600;
    public const int Column80FrameHeight = 240;
    private byte[]? _column80Font;
    private readonly byte[] _column80Ram = new byte[0x800];
    private readonly uint[] _column80Frame = new uint[Column80FrameWidth * Column80FrameHeight];
    private readonly Crtc6545 _column80Crtc = new();
    private byte _column80Bank;
    private bool _column80Display;

    public bool Is80ColumnEnabled => _column80Font is not null;
    public byte[]? Get80ColumnRom() => _column80Font is null ? null : (byte[])_column80Font.Clone();

    public bool Use80ColumnDisplay
    {
        get => Is80ColumnEnabled && _column80Display;
        set
        {
            _column80Display = value && Is80ColumnEnabled;
            PublishFrame();
        }
    }

    // blueMSX romMapperSvi80Col.c: 4K character ROM, 2K VRAM, ports 50/51/58.
    public void Set80ColumnRom(byte[]? font)
    {
        if (font is not null && font.Length != 0x1000)
            throw new ArgumentException("SVI-806 character ROM must be 4096 bytes.", nameof(font));
        _column80Font = font is null ? null : (byte[])font.Clone();
        _column80Bank = 0;
        _column80Display = font is not null;
        Array.Fill(_column80Ram, (byte)0xff);
        _column80Crtc.Reset();
        PublishFrame();
    }

    private bool Column80Mapped(ushort address) =>
        _column80Font is not null && (_column80Bank & 1) != 0 && address is >= 0xf000 and <= 0xf7ff;

    private Svi80ColumnState? Capture80Column() => _column80Font is null ? null :
        new((byte[])_column80Font.Clone(), (byte[])_column80Ram.Clone(), _column80Bank,
            _column80Display, _column80Crtc.CaptureState());

    private void Restore80Column(Svi80ColumnState? state)
    {
        if (state is null) { _column80Font = null; _column80Display = false; return; }
        if (state.Font.Length != 0x1000 || state.Ram.Length != 0x800)
            throw new InvalidDataException("Invalid SVI-806 state.");
        _column80Font = (byte[])state.Font.Clone();
        state.Ram.CopyTo(_column80Ram, 0);
        _column80Bank = (byte)(state.Bank & 1);
        _column80Display = state.Display;
        _column80Crtc.RestoreState(state.Crtc);
        if (_column80Display) Publish80ColumnFrame();
    }

    // blueMSX CRTC6845.c uses seven pixels per character and a two-row offset.
    private void Publish80ColumnFrame()
    {
        byte[] regs = _column80Crtc.RegisterValues;
        int width = Math.Min(82, (int)regs[1]);
        int height = regs[6];
        int rasterHeight = regs[9] + 1;
        int start = _column80Crtc.StartAddress;
        int cursor = _column80Crtc.CursorAddress;
        int cursorMode = (regs[10] >> 5) & 3;
        bool cursorOn = cursorMode == 0 || (cursorMode >= 2 && (_column80Crtc.FrameCount & (cursorMode == 2 ? 8 : 16)) == 0);
        lock (_frameLock)
        {
            Array.Fill(_column80Frame, 0xff000000u);
            if (_column80Font is { } font)
            for (int y = 0; y < Column80FrameHeight; y++)
            {
                int row = y / rasterHeight - 2;
                int raster = y % rasterHeight;
                if (row < 0 || row >= height || raster >= 16) continue;
                for (int col = 0; col < Math.Min(width, 82); col++)
                {
                    int address = (start + row * width + col) & 0x7ff;
                    byte pattern = font[16 * _column80Ram[address] + raster];
                    if (cursorOn && address == (cursor & 0x7ff) &&
                        raster >= (regs[10] & 31) && raster <= (regs[11] & 31)) pattern ^= 0xff;
                    int x = (col + 2) * 7;
                    for (int bit = 0; bit < 7; bit++)
                        if ((pattern & (0x80 >> bit)) != 0) _column80Frame[y * Column80FrameWidth + x + bit] = 0xffffffffu;
                }
            }
            _frameVersion++;
        }
    }
}
