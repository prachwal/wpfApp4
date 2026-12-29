using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Village Tronic Picasso IV Zorro III RTG graphics card (Cirrus Logic GD5446 core + 4 MiB linear VRAM).
/// Exposes a single 32 MiB Zorro III Autoconfig function (Mfg $0877, Prod $18, er_Type $82, no ERTF_MEMLIST)
/// with 4 MiB VRAM at +$000000, control/MMIO at +$400000, and VGA/CRTC/RAMDAC registers at +$600000.
/// </summary>
public sealed class AmigaPicasso4Card
{
    public const ushort ManufacturerId = 0x0877; // Village Tronic
    public const byte ProductId = 0x18;          // Picasso IV (Zorro III)
    public const uint BoardSizeBytes = 32 * 1024 * 1024;
    public const int VramSizeBytes = 4 * 1024 * 1024;
    public const uint MmioOffset = 0x0040_0000u;
    public const uint RegisterOffset = 0x0060_0000u;
    public const uint RegisterSizeBytes = 64 * 1024;

    private readonly byte[] _vram = new byte[VramSizeBytes];
    private readonly uint[] _palette = new uint[256];
    private readonly byte[] _crtc = new byte[64];
    private readonly byte[] _seq = new byte[32];
    private readonly byte[] _gc = new byte[16];
    private byte _crtcIndex;
    private byte _seqIndex;
    private byte _gcIndex;
    private byte _dacWriteIndex;
    private byte _dacReadIndex;
    private int _dacComponent;
    private byte _dacR, _dacG;
    private bool _displayEnabled;
    private int _modeWidth = 800;
    private int _modeHeight = 600;
    private int _modeBpp = 16;

    private bool _configured;
    private bool _shutUp;
    private uint _baseAddress;
    private byte _lowBaseByte;

    public AmigaPicasso4Card() => Reset();

    public bool IsPresentInAutoconfigSpace => !_configured && !_shutUp;
    public bool Configured => _configured;
    public uint BaseAddress => _baseAddress;
    public byte[] Vram => _vram;
    public bool DisplayEnabled { get => _displayEnabled; set => _displayEnabled = value; }
    public int ModeWidth => _modeWidth;
    public int ModeHeight => _modeHeight;
    public int ModeBpp => _modeBpp;

    public bool ContainsConfiguredAddress(uint address) =>
        _configured && address >= _baseAddress && address - _baseAddress < BoardSizeBytes;

    public void ConfigureMode(int width, int height, int bpp)
    {
        _modeWidth = Math.Max(1, width);
        _modeHeight = Math.Max(1, height);
        _modeBpp = bpp is 8 or 16 or 24 or 32 ? bpp : 16;
        _displayEnabled = true;
    }

    public uint GetPaletteEntry(byte index) => _palette[index];

    public byte ReadAutoconfigByte(uint address)
    {
        if (!IsPresentInAutoconfigSpace) return 0xFF;
        uint offset = address & 0xFFFF;
        // Zorro III places high nibble at +$0000..+$00FF and low nibble at +$0100..+$01FF (even bytes).
        if ((offset & 1) != 0) return 0xFF;
        bool isLow = (offset & 0x100) != 0;
        uint reg = offset & 0xFE;

        byte value = reg switch
        {
            // er_Type: ERT_ZORROIII (0x80) | 32 MiB (0x02) -> 0x82 (no ERTF_MEMLIST, not inverted)
            0x00 => 0x82,
            // er_Product (inverted)
            0x04 => (byte)(~ProductId & 0xFF),
            // er_Flags (inverted): ERFF_EXTENDED (0x20) | ERFF_ZORRO_III (0x10) -> ~0x30 = 0xCF
            0x08 => (byte)(~0x30 & 0xFF),
            // er_Manufacturer (inverted 16-bit big-endian)
            0x10 => (byte)(~(ManufacturerId >> 8) & 0xFF),
            0x12 => (byte)(~(ManufacturerId & 0xFF) & 0xFF),
            _ => 0xFF
        };

        byte nibble = isLow ? (byte)(value & 0x0F) : (byte)(value >> 4);
        return (byte)((nibble << 4) | 0x0F);
    }

    public void WriteAutoconfigByte(uint address, byte value)
    {
        if (!IsPresentInAutoconfigSpace) return;
        uint offset = address & 0xFFFF;
        switch (offset)
        {
            case 0x46:
                _lowBaseByte = value;
                break;
            case 0x44:
                _baseAddress = ((uint)value << 24) | ((uint)_lowBaseByte << 16);
                _configured = true;
                break;
            case 0x4C:
                _shutUp = true;
                break;
        }
    }

    public byte ReadByte(uint address)
    {
        uint offset = address - _baseAddress;
        if (offset < VramSizeBytes)
            return _vram[(int)offset];
        if (offset >= RegisterOffset && offset < RegisterOffset + RegisterSizeBytes)
            return ReadRegByte(offset - RegisterOffset);
        return 0xFF;
    }

    public byte PeekByte(uint address) => ReadByte(address);

    public void WriteByte(uint address, byte value)
    {
        uint offset = address - _baseAddress;
        if (offset < VramSizeBytes)
        {
            _vram[(int)offset] = value;
            return;
        }
        if (offset >= RegisterOffset && offset < RegisterOffset + RegisterSizeBytes)
            WriteRegByte(offset - RegisterOffset, value);
    }

    public ushort ReadWordBigEndian(uint address)
    {
        uint offset = address - _baseAddress;
        if (offset + 1 < VramSizeBytes)
            return BinaryPrimitives.ReadUInt16BigEndian(_vram.AsSpan((int)offset, 2));
        return (ushort)((ReadByte(address) << 8) | ReadByte(address + 1));
    }

    public void WriteWordBigEndian(uint address, ushort value)
    {
        uint offset = address - _baseAddress;
        if (offset + 1 < VramSizeBytes)
        {
            BinaryPrimitives.WriteUInt16BigEndian(_vram.AsSpan((int)offset, 2), value);
            return;
        }
        WriteByte(address, (byte)(value >> 8));
        WriteByte(address + 1, (byte)value);
    }

    public uint ReadLongBigEndian(uint address)
    {
        uint offset = address - _baseAddress;
        if (offset + 3 < VramSizeBytes)
            return BinaryPrimitives.ReadUInt32BigEndian(_vram.AsSpan((int)offset, 4));
        return ((uint)ReadWordBigEndian(address) << 16) | ReadWordBigEndian(address + 2);
    }

    public void WriteLongBigEndian(uint address, uint value)
    {
        uint offset = address - _baseAddress;
        if (offset + 3 < VramSizeBytes)
        {
            BinaryPrimitives.WriteUInt32BigEndian(_vram.AsSpan((int)offset, 4), value);
            return;
        }
        WriteWordBigEndian(address, (ushort)(value >> 16));
        WriteWordBigEndian(address + 2, (ushort)value);
    }

    /// <summary>Renders the linear 4 MiB RTG framebuffer into an ARGB32 destination buffer.</summary>
    public void RenderFrame(Span<uint> dstArgb, int dstWidth, int dstHeight)
    {
        int copyW = Math.Min(_modeWidth, dstWidth);
        int copyH = Math.Min(_modeHeight, dstHeight);
        int bytesPerPixel = _modeBpp >> 3;
        int stride = _modeWidth * bytesPerPixel;

        for (int y = 0; y < copyH; y++)
        {
            int srcRow = y * stride;
            int dstRow = y * dstWidth;
            for (int x = 0; x < copyW; x++)
            {
                int src = srcRow + x * bytesPerPixel;
                if (src + bytesPerPixel > _vram.Length) break;

                dstArgb[dstRow + x] = _modeBpp switch
                {
                    8 => _palette[_vram[src]],
                    16 => Rgb565ToArgb(BinaryPrimitives.ReadUInt16BigEndian(_vram.AsSpan(src, 2))),
                    24 => 0xFF00_0000u | ((uint)_vram[src] << 16) | ((uint)_vram[src + 1] << 8) | _vram[src + 2],
                    32 => 0xFF00_0000u | BinaryPrimitives.ReadUInt32BigEndian(_vram.AsSpan(src, 4)),
                    _ => 0xFF00_0000u
                };
            }
        }
    }

    public void Reset()
    {
        Array.Clear(_vram);
        Array.Clear(_crtc);
        Array.Clear(_seq);
        Array.Clear(_gc);
        for (int i = 0; i < 256; i++)
            _palette[i] = 0xFF00_0000u | ((uint)i << 16) | ((uint)i << 8) | (uint)i;
        _crtcIndex = _seqIndex = _gcIndex = 0;
        _dacWriteIndex = _dacReadIndex = 0;
        _dacComponent = 0;
        _dacR = _dacG = 0;
        _displayEnabled = false;
        _modeWidth = 800;
        _modeHeight = 600;
        _modeBpp = 16;
        _configured = _shutUp = false;
        _baseAddress = 0;
        _lowBaseByte = 0;
    }

    private byte ReadRegByte(uint offset) => (offset & 0x0FFF) switch
    {
        0x03C4 => _seqIndex,
        0x03C5 => _seq[_seqIndex & 0x1F],
        0x03C7 => _dacReadIndex,
        0x03C8 => _dacWriteIndex,
        0x03C9 => ReadDacData(),
        0x03CE => _gcIndex,
        0x03CF => _gc[_gcIndex & 0x0F],
        0x03D4 => _crtcIndex,
        0x03D5 => _crtc[_crtcIndex & 0x3F],
        0x03DA => 0x09,
        _ => 0xFF
    };

    private void WriteRegByte(uint offset, byte value)
    {
        switch (offset & 0x0FFF)
        {
            case 0x03C4: _seqIndex = value; break;
            case 0x03C5: _seq[_seqIndex & 0x1F] = value; break;
            case 0x03C7: _dacReadIndex = value; _dacComponent = 0; break;
            case 0x03C8: _dacWriteIndex = value; _dacComponent = 0; break;
            case 0x03C9: WriteDacData(value); break;
            case 0x03CE: _gcIndex = value; break;
            case 0x03CF: _gc[_gcIndex & 0x0F] = value; break;
            case 0x03D4: _crtcIndex = value; break;
            case 0x03D5: _crtc[_crtcIndex & 0x3F] = value; break;
        }
    }

    private byte ReadDacData()
    {
        uint color = _palette[_dacReadIndex];
        byte value = _dacComponent switch
        {
            0 => (byte)(((color >> 16) & 0xFF) >> 2),
            1 => (byte)(((color >> 8) & 0xFF) >> 2),
            _ => (byte)((color & 0xFF) >> 2)
        };
        if (++_dacComponent >= 3) { _dacComponent = 0; _dacReadIndex++; }
        return value;
    }

    private void WriteDacData(byte value)
    {
        byte c8 = (byte)(((value & 0x3F) << 2) | ((value & 0x3F) >> 4));
        switch (_dacComponent)
        {
            case 0: _dacR = c8; _dacComponent = 1; break;
            case 1: _dacG = c8; _dacComponent = 2; break;
            default:
                _palette[_dacWriteIndex++] = 0xFF00_0000u | ((uint)_dacR << 16) | ((uint)_dacG << 8) | c8;
                _dacComponent = 0;
                break;
        }
    }

    private static uint Rgb565ToArgb(ushort rgb565)
    {
        uint r = (uint)((rgb565 >> 11) & 0x1F);
        uint g = (uint)((rgb565 >> 5) & 0x3F);
        uint b = (uint)(rgb565 & 0x1F);
        r = (r << 3) | (r >> 2);
        g = (g << 2) | (g >> 4);
        b = (b << 3) | (b >> 2);
        return 0xFF00_0000u | (r << 16) | (g << 8) | b;
    }
}
