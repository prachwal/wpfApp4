using System.Buffers.Binary;

namespace WpfApp4.Emu.Machines.Amiga;

/// <summary>
/// Village Tronic Picasso II Zorro II RTG graphics card (Cirrus Logic GD5426/5428 core + 2 MiB linear VRAM).
/// Exposes the two standard Zorro II Autoconfig functions: 2 MiB framebuffer memory (Prod $0B) and
/// 64 KiB register/DAC bank (Prod $0C), plus direct ARGB32 rendering for 8/16/24/32 bpp modes.
/// </summary>
public sealed class AmigaPicasso2Card
{
    public const ushort ManufacturerId = 0x0877; // Village Tronic
    public const byte MemoryProductId = 0x0B;    // Picasso II 2 MiB VRAM
    public const byte RegisterProductId = 0x0C;  // Picasso II Registers
    public const int VramSizeBytes = 2 * 1024 * 1024;
    public const uint RegisterBoardSizeBytes = 64 * 1024;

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
    private int _modeWidth = 640;
    private int _modeHeight = 480;
    private int _modeBpp = 8;

    private bool _memConfigured, _memShutUp;
    private uint _memBase;
    private bool _regConfigured, _regShutUp;
    private uint _regBase;
    private byte _regLowBaseNibble;

    public AmigaPicasso2Card()
    {
        MemoryBoard = new MemoryAutoconfig(this);
        RegisterBoard = new RegisterAutoconfig(this);
        Reset();
    }

    public MemoryAutoconfig MemoryBoard { get; }
    public RegisterAutoconfig RegisterBoard { get; }
    public byte[] Vram => _vram;
    public bool DisplayEnabled { get => _displayEnabled; set => _displayEnabled = value; }
    public int ModeWidth => _modeWidth;
    public int ModeHeight => _modeHeight;
    public int ModeBpp => _modeBpp;

    public void ConfigureMode(int width, int height, int bpp)
    {
        _modeWidth = Math.Max(1, width);
        _modeHeight = Math.Max(1, height);
        _modeBpp = bpp is 8 or 16 or 24 or 32 ? bpp : 8;
        _displayEnabled = true;
    }

    public void SetPaletteEntry(byte index, byte r, byte g, byte b) =>
        _palette[index] = 0xFF00_0000u | ((uint)r << 16) | ((uint)g << 8) | b;

    public uint GetPaletteEntry(byte index) => _palette[index];

    /// <summary>Renders the linear RTG framebuffer into an ARGB32 destination buffer.</summary>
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
        _modeWidth = 640;
        _modeHeight = 480;
        _modeBpp = 8;
        _memConfigured = _memShutUp = false;
        _memBase = 0;
        _regConfigured = _regShutUp = false;
        _regBase = 0;
        _regLowBaseNibble = 0;
    }

    private byte ReadRegByte(uint offset)
    {
        return (offset & 0x0FFF) switch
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
            0x03DA => 0x09, // Always vertical retrace + display enable pulse
            _ => 0xFF
        };
    }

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

    public sealed class MemoryAutoconfig(AmigaPicasso2Card owner)
    {
        public bool IsPresentInAutoconfigSpace => !owner._memConfigured && !owner._memShutUp;
        public bool Configured => owner._memConfigured;
        public uint BaseAddress => owner._memBase;

        public bool ContainsConfiguredAddress(uint address) =>
            owner._memConfigured && address >= owner._memBase && address - owner._memBase < VramSizeBytes;

        public byte ReadAutoconfigByte(uint address)
        {
            if (!IsPresentInAutoconfigSpace) return 0xFF;
            uint offset = address & 0xFFFF;
            if ((offset & 1) != 0) return 0xFF;
            byte nibble = offset switch
            {
                // er_Type: ERT_ZORROII (0xC0) | 2 MiB (0x06) -> 0xC6 (no ERTF_MEMLIST so Exec never allocates VRAM as Fast RAM)
                0x00 => 0x0C,
                0x02 => 0x06,
                0x04 => (byte)(~(MemoryProductId >> 4) & 0x0F),
                0x06 => (byte)(~MemoryProductId & 0x0F),
                0x08 or 0x0A => 0x0F,
                0x10 => (byte)(~(ManufacturerId >> 12) & 0x0F),
                0x12 => (byte)(~(ManufacturerId >> 8) & 0x0F),
                0x14 => (byte)(~(ManufacturerId >> 4) & 0x0F),
                0x16 => (byte)(~ManufacturerId & 0x0F),
                _ => 0x0F
            };
            return (byte)((nibble << 4) | 0x0F);
        }

        public void WriteAutoconfigByte(uint address, byte value)
        {
            if (!IsPresentInAutoconfigSpace) return;
            uint offset = address & 0xFFFF;
            byte highNibble = (byte)((value >> 4) & 0x0F);
            switch (offset)
            {
                case 0x48:
                    owner._memBase = (uint)(highNibble << 20);
                    owner._memConfigured = true;
                    break;
                case 0x4C: owner._memShutUp = true; break;
            }
        }

        public byte ReadByte(uint address) => owner._vram[(int)(address - owner._memBase)];
        public void WriteByte(uint address, byte value) => owner._vram[(int)(address - owner._memBase)] = value;
        public ushort ReadWordBigEndian(uint address) => BinaryPrimitives.ReadUInt16BigEndian(owner._vram.AsSpan((int)(address - owner._memBase), 2));
        public void WriteWordBigEndian(uint address, ushort value) => BinaryPrimitives.WriteUInt16BigEndian(owner._vram.AsSpan((int)(address - owner._memBase), 2), value);
        public uint ReadLongBigEndian(uint address) => BinaryPrimitives.ReadUInt32BigEndian(owner._vram.AsSpan((int)(address - owner._memBase), 4));
        public void WriteLongBigEndian(uint address, uint value) => BinaryPrimitives.WriteUInt32BigEndian(owner._vram.AsSpan((int)(address - owner._memBase), 4), value);
    }

    public sealed class RegisterAutoconfig(AmigaPicasso2Card owner)
    {
        public bool IsPresentInAutoconfigSpace => !owner._regConfigured && !owner._regShutUp;
        public bool Configured => owner._regConfigured;
        public uint BaseAddress => owner._regBase;

        public bool ContainsConfiguredAddress(uint address) =>
            owner._regConfigured && address >= owner._regBase && address - owner._regBase < RegisterBoardSizeBytes;

        public byte ReadAutoconfigByte(uint address)
        {
            if (!IsPresentInAutoconfigSpace) return 0xFF;
            uint offset = address & 0xFFFF;
            if ((offset & 1) != 0) return 0xFF;
            byte nibble = offset switch
            {
                // er_Type: ERT_ZORROII (0xC0) | 64 KiB (0x01) -> 0xC1 (not inverted)
                0x00 => 0x0C,
                0x02 => 0x01,
                0x04 => (byte)(~(RegisterProductId >> 4) & 0x0F),
                0x06 => (byte)(~RegisterProductId & 0x0F),
                0x08 or 0x0A => 0x0F,
                0x10 => (byte)(~(ManufacturerId >> 12) & 0x0F),
                0x12 => (byte)(~(ManufacturerId >> 8) & 0x0F),
                0x14 => (byte)(~(ManufacturerId >> 4) & 0x0F),
                0x16 => (byte)(~ManufacturerId & 0x0F),
                _ => 0x0F
            };
            return (byte)((nibble << 4) | 0x0F);
        }

        public void WriteAutoconfigByte(uint address, byte value)
        {
            if (!IsPresentInAutoconfigSpace) return;
            uint offset = address & 0xFFFF;
            byte highNibble = (byte)((value >> 4) & 0x0F);
            switch (offset)
            {
                case 0x4A: owner._regLowBaseNibble = highNibble; break;
                case 0x48:
                    owner._regBase = (uint)((highNibble << 20) | (owner._regLowBaseNibble << 16));
                    owner._regConfigured = true;
                    break;
                case 0x4C: owner._regShutUp = true; break;
            }
        }

        public byte ReadByte(uint address) => owner.ReadRegByte(address - owner._regBase);
        public void WriteByte(uint address, byte value) => owner.WriteRegByte(address - owner._regBase, value);
    }
}
