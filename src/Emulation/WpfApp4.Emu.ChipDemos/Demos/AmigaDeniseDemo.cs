using WpfApp4.Emu.Machines.Amiga;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Prezentuje tryby graficzne OCS układu Denise (LoRes, HiRes, EHB, HAM6, Dual Playfield, przeplot LACE oraz sprite'y i kolizje CLXDAT).</summary>
public sealed class AmigaDeniseDemo : ChipDemo
{
    private const int PlaneStrideLores = 40;
    private const int PlaneStrideHires = 80;
    private const ushort DefaultDiwStrt = 0x2C81;
    private const ushort DefaultDiwStop = 0x2CC1;

    private static readonly DemoParameter ModeParameter = new("mode", "Tryb graficzny", DemoParameterKind.Choice, 0, 0, 5, Choices:
    [
        new DemoChoice(0, "LoRes 320×256 (32 kolory)"),
        new DemoChoice(1, "HiRes 640×256 (16 kolorów)"),
        new DemoChoice(2, "EHB 320×256 (64 kolory)"),
        new DemoChoice(3, "HAM6 320×256 (4096 kolorów)"),
        new DemoChoice(4, "Dual Playfield (PF1/PF2 + PF2PRI)"),
        new DemoChoice(5, "Sprite'y i kolizje (CLXDAT)"),
    ]);

    private static readonly DemoParameter LaceParameter = new("lace", "Przeplot LACE (512 linii)", DemoParameterKind.Toggle, 0);

    private readonly AmigaDenise _denise = new();
    private readonly byte[] _chipRam = new byte[AmigaProfile.ChipRamBytes];
    private long _version;
    private long _frameCycleRemainder;
    private int _spriteShift;
    private ushort _bplcon0, _bplcon1, _bplcon2, _diwStrt, _ddfStrt, _clxdat;

    public override string Id => "amiga.denise";
    public override string Chip => "Denise";
    public override string Group => "Amiga";
    public override string Title => "Amiga — Denise: tryby graficzne OCS i sprite'y";
    public override string Description => "Prezentuje tryby graficzne OCS układu Denise: LoRes (32 kolory), HiRes (16 kolorów), EHB (64 kolory), HAM6 (4096 kolorów), Dual Playfield, przeplot LACE oraz sprite'y i kolizje CLXDAT.";
    public override long ClockHz => AmigaProfile.All[0].CpuClockHz;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Frame;
    public override IReadOnlyList<DemoParameter> Parameters => [ModeParameter, LaceParameter];

    protected override void OnReset()
    {
        _frameCycleRemainder = 0;
        _spriteShift = 0;
        RenderCurrentFrame(recordEvent: true);
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key is "mode" or "lace")
        {
            _spriteShift = 0;
            RenderCurrentFrame(recordEvent: true);
        }
    }

    protected override void OnStep(long cycles)
    {
        _frameCycleRemainder += cycles;
        while (_frameCycleRemainder >= AmigaProfile.FrameCycles)
        {
            _frameCycleRemainder -= AmigaProfile.FrameCycles;
            if ((int)Values["mode"] == 5)
            {
                _spriteShift = (_spriteShift + 1) & 0x1F;
            }
            RenderCurrentFrame(recordEvent: false);
        }
    }

    protected override DemoFrame? ReadFrame()
    {
        var pixels = new uint[AmigaProfile.Width * AmigaProfile.Height];
        _denise.Frame.CopyTo(pixels);
        var hires = (int)Values["mode"] == 1;
        var lace = Values["lace"] != 0;
        return new DemoFrame(
            AmigaProfile.Width,
            AmigaProfile.Height,
            pixels,
            _version,
            (4.0 / 3.0) / ((double)AmigaProfile.Width / AmigaProfile.Height),
            (hires ? 640 : 320, lace ? 512 : 256));
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("BPLCON0", 0x100, (byte)(_bplcon0 & 0xFF), $"0x{_bplcon0:X4}"),
        new("BPLCON1", 0x102, (byte)(_bplcon1 & 0xFF), $"0x{_bplcon1:X4}"),
        new("BPLCON2", 0x104, (byte)(_bplcon2 & 0xFF), $"0x{_bplcon2:X4}"),
        new("DIWSTRT", 0x08E, (byte)(_diwStrt & 0xFF), $"0x{_diwStrt:X4}"),
        new("DDFSTRT", 0x092, (byte)(_ddfStrt & 0xFF), $"0x{_ddfStrt:X4}"),
        new("CLXDAT", 0x00E, (byte)(_clxdat & 0xFF), $"0x{_clxdat:X4}"),
    ];

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken)
    {
        var chip = new byte[AmigaProfile.ChipRamBytes];

        // 1. LoRes 32 kolory
        cancellationToken.ThrowIfCancellationRequested();
        var lores = new AmigaDenise();
        WriteTiming(lores, DefaultDiwStrt, DefaultDiwStop, 0x0038, 0x00D0);
        lores.WriteRegister(0x100, 0x5200);
        for (var i = 0; i < 32; i++) WriteColor(lores, i, DistinctOcsColor(i));
        for (var x = 0; x < 32; x++) WriteLoResPixel(chip, 0x1000, 5, 40, x, 0, x);
        SetBitplanePointers(lores, 0x1000, 5, 40);
        lores.RenderScanline(chip, 0);
        var loresColors = new HashSet<uint>();
        var loresDotPairOk = true;
        for (var x = 0; x < 32; x++)
        {
            var left = lores.Frame[x * 2];
            var right = lores.Frame[x * 2 + 1];
            if (left != right) loresDotPairOk = false;
            loresColors.Add(left);
        }
        yield return DemoCheck.True("LoRes: 32 kolory na 5 bitplanach (piksel = 2 punkty)", loresColors.Count == 32 && loresDotPairOk,
            "32 kolory, 2 punkty/piksel", $"{loresColors.Count} kolorów, pary={loresDotPairOk}");

        // 2. HiRes 640 px
        cancellationToken.ThrowIfCancellationRequested();
        Array.Clear(chip, 0, 0x4000);
        var hires = new AmigaDenise();
        WriteTiming(hires, DefaultDiwStrt, DefaultDiwStop, 0x003C, 0x00D4);
        hires.WriteRegister(0x100, 0xC200);
        WriteColor(hires, 0, 0x000);
        WriteColor(hires, 1, 0xFFF);
        for (var b = 0; b < PlaneStrideHires; b++) chip[0x1000 + b] = 0xAA; // 10101010 w każdym bajcie
        SetBitplanePointers(hires, 0x1000, 4, PlaneStrideHires);
        hires.RenderScanline(chip, 0);
        var hiresAlternates = hires.Frame[0] == 0xFFFFFFFFu && hires.Frame[1] == 0xFF000000u && hires.Frame[638] == 0xFFFFFFFFu && hires.Frame[639] == 0xFF000000u;
        yield return DemoCheck.True("HiRes: rozdzielczość pozioma 640 pojedynczych punktów", hiresAlternates,
            "naprzemienne punkty 0..639", $"dot0=0x{hires.Frame[0]:X8}, dot1=0x{hires.Frame[1]:X8}, dot639=0x{hires.Frame[639]:X8}");

        // 3. EHB half-brightness (indeks 33 = połowa jasności COLOR01)
        cancellationToken.ThrowIfCancellationRequested();
        Array.Clear(chip, 0, 0x4000);
        var ehb = new AmigaDenise();
        WriteTiming(ehb, DefaultDiwStrt, DefaultDiwStop, 0x0038, 0x00D0);
        ehb.WriteRegister(0x100, 0x6200);
        WriteColor(ehb, 1, 0x0ACE);
        WriteLoResPixel(chip, 0x1000, 6, 40, 0, 0, 1);
        WriteLoResPixel(chip, 0x1000, 6, 40, 1, 0, 33);
        SetBitplanePointers(ehb, 0x1000, 6, 40);
        ehb.RenderScanline(chip, 0);
        yield return DemoCheck.True("EHB: indeks 33 ma połowę jasności COLOR01", ehb.Frame[0] == 0xFFAACCEEu && ehb.Frame[2] == 0xFF556677u,
            "COLOR01=0xFFAACCEE, EHB33=0xFF556677", $"COLOR01=0x{ehb.Frame[0]:X8}, EHB33=0x{ehb.Frame[2]:X8}");

        // 4. HAM6 hold-and-modify
        cancellationToken.ThrowIfCancellationRequested();
        Array.Clear(chip, 0, 0x4000);
        var ham = new AmigaDenise();
        WriteTiming(ham, DefaultDiwStrt, DefaultDiwStop, 0x0038, 0x00D0);
        ham.WriteRegister(0x100, 0x6A00);
        WriteColor(ham, 0, 0x0F00); // start od czerwieni
        WriteLoResPixel(chip, 0x1000, 6, 40, 0, 0, 0x1A); // modyfikuj B -> 10 (0xAA)
        WriteLoResPixel(chip, 0x1000, 6, 40, 1, 0, 0x25); // modyfikuj R -> 5 (0x55)
        WriteLoResPixel(chip, 0x1000, 6, 40, 2, 0, 0x38); // modyfikuj G -> 8 (0x88)
        SetBitplanePointers(ham, 0x1000, 6, 40);
        ham.RenderScanline(chip, 0);
        var hamOk = ham.Frame[0] == 0xFFFF00AAu && ham.Frame[2] == 0xFF5500AAu && ham.Frame[4] == 0xFF5588AAu;
        yield return DemoCheck.True("HAM6: hold-and-modify zmienia po jednej składowej RGB", hamOk,
            "0xFFFF00AA -> 0xFF5500AA -> 0xFF5588AA", $"0x{ham.Frame[0]:X8} -> 0x{ham.Frame[2]:X8} -> 0x{ham.Frame[4]:X8}");

        // 5. Dual Playfield i PF2PRI
        cancellationToken.ThrowIfCancellationRequested();
        Array.Clear(chip, 0, 0x4000);
        var dual = new AmigaDenise();
        WriteTiming(dual, DefaultDiwStrt, DefaultDiwStop, 0x0038, 0x00D0);
        dual.WriteRegister(0x100, 0x6600);
        WriteColor(dual, 1, 0x00F0); // PF1 = zielony
        WriteColor(dual, 9, 0x0F00); // PF2 = czerwony
        chip[0x1000] = 0x80; // płaszczyzna 0 (PF1): piksel 0 = 1
        chip[0x1100] = 0x80; // płaszczyzna 1 (PF2): piksel 0 = 1
        dual.WriteRegister(0x0E0, 0); dual.WriteRegister(0x0E2, 0x1000);
        dual.WriteRegister(0x0E4, 0); dual.WriteRegister(0x0E6, 0x1100);
        dual.RenderScanline(chip, 0);
        var pf1Front = dual.Frame[0];

        dual.WriteRegister(0x104, 0x0040); // PF2PRI
        dual.WriteRegister(0x0E0, 0); dual.WriteRegister(0x0E2, 0x1000);
        dual.WriteRegister(0x0E4, 0); dual.WriteRegister(0x0E6, 0x1100);
        dual.RenderScanline(chip, 1);
        var pf2Front = dual.Frame[2 * AmigaProfile.Width];
        yield return DemoCheck.True("Dual Playfield: PF2PRI zamienia priorytet PF1/PF2", pf1Front == 0xFF00FF00u && pf2Front == 0xFFFF0000u,
            "PF1=0xFF00FF00, PF2PRI=0xFFFF0000", $"PF1=0x{pf1Front:X8}, PF2PRI=0x{pf2Front:X8}");

        // 6. Kolizja sprite-playfield w CLXDAT (bit 1) i kasowanie przy odczycie
        cancellationToken.ThrowIfCancellationRequested();
        Array.Clear(chip, 0, 0x4000);
        var spriteDenise = new AmigaDenise();
        WriteTiming(spriteDenise, DefaultDiwStrt, DefaultDiwStop, 0x0038, 0x00D0);
        spriteDenise.WriteRegister(0x100, 0x1200);
        spriteDenise.WriteRegister(0x098, 0x0041); // CLXCON: włącz płaszczyznę 1, wartość 1
        chip[0x1000] = 0x80;
        spriteDenise.WriteRegister(0x0E0, 0); spriteDenise.WriteRegister(0x0E2, 0x1000);
        spriteDenise.WriteRegister(0x140, 0x2C80 >> 1 | (0x2C << 8)); // HSTART = 0x80 (piksel 0)
        spriteDenise.WriteRegister(0x142, 0x4000);
        spriteDenise.WriteRegister(0x146, 0x0000);
        spriteDenise.WriteRegister(0x144, 0x8000); // DATA zbroi sprite 0
        spriteDenise.RenderScanline(chip, 0, bitplaneDma: true, longField: true, spriteDma: true);
        var clxFirst = spriteDenise.ReadClxdat();
        var clxSecond = spriteDenise.ReadClxdat();
        yield return DemoCheck.True("Sprite-playfield: CLXDAT wykrywa kolizję i kasuje się przy odczycie",
            (clxFirst & 0x0002) != 0 && (clxSecond & 0x0002) == 0,
            "bit 1 = 1, potem 0", $"1.=0x{clxFirst:X4}, 2.=0x{clxSecond:X4}");
    }

    private void RenderCurrentFrame(bool recordEvent)
    {
        var mode = (int)Values["mode"];
        var lace = Values["lace"] != 0;
        var hires = mode == 1;
        var stride = hires ? PlaneStrideHires : PlaneStrideLores;
        var lines = lace ? AmigaProfile.Height : AmigaProfile.PictureLines;

        _denise.Reset();
        Array.Clear(_chipRam);

        _diwStrt = DefaultDiwStrt;
        _ddfStrt = (ushort)(hires ? 0x003C : 0x0038);
        ushort ddfStop = (ushort)(hires ? 0x00D4 : 0x00D0);
        _bplcon1 = 0;
        _bplcon2 = 0;

        WriteTiming(_denise, _diwStrt, DefaultDiwStop, _ddfStrt, ddfStop);
        _denise.WriteRegister(0x102, _bplcon1);
        _denise.WriteRegister(0x104, _bplcon2);

        const uint baseAddress = 0x10000;
        int planes;
        switch (mode)
        {
            case 0: // LoRes 32 kolory
                planes = 5;
                _bplcon0 = (ushort)(0x5200 | (lace ? 0x0004 : 0));
                for (var i = 0; i < 32; i++) WriteColor(_denise, i, DistinctOcsColor(i));
                DrawLoResBars(baseAddress, planes, stride, lines);
                break;
            case 1: // HiRes 16 kolorów
                planes = 4;
                _bplcon0 = (ushort)(0xC200 | (lace ? 0x0004 : 0));
                for (var i = 0; i < 16; i++) WriteColor(_denise, i, DistinctOcsColor(i * 2));
                DrawHiResPattern(baseAddress, planes, stride, lines);
                break;
            case 2: // EHB 64 kolory
                planes = 6;
                _bplcon0 = (ushort)(0x6200 | (lace ? 0x0004 : 0));
                for (var i = 0; i < 32; i++) WriteColor(_denise, i, DistinctOcsColor(i));
                DrawEhbBands(baseAddress, planes, stride, lines);
                break;
            case 3: // HAM6
                planes = 6;
                _bplcon0 = (ushort)(0x6A00 | (lace ? 0x0004 : 0));
                WriteColor(_denise, 0, 0x000);
                for (var i = 1; i < 16; i++) WriteColor(_denise, i, (ushort)((i << 8) | (i << 4) | i));
                DrawHam6Gradient(baseAddress, planes, stride, lines);
                break;
            case 4: // Dual Playfield
                planes = 6;
                _bplcon0 = (ushort)(0x6600 | (lace ? 0x0004 : 0));
                WriteColor(_denise, 0, 0x013);
                for (var i = 1; i <= 7; i++) WriteColor(_denise, i, DistinctOcsColor(i * 2));
                for (var i = 1; i <= 7; i++) WriteColor(_denise, 8 + i, DistinctOcsColor(16 + i * 2));
                DrawDualPlayfield(baseAddress, stride, lines);
                break;
            default: // Sprite'y i kolizje
                planes = 2;
                _bplcon0 = (ushort)(0x2200 | (lace ? 0x0004 : 0));
                _bplcon2 = 0x0024; // PF2P = 4 (pary 0 i 1 przed playfieldem)
                _denise.WriteRegister(0x104, _bplcon2);
                WriteColor(_denise, 0, 0x012);
                WriteColor(_denise, 1, 0x36A);
                WriteColor(_denise, 2, 0x48D);
                WriteColor(_denise, 3, 0x6AF);
                WriteColor(_denise, 17, 0xF32); WriteColor(_denise, 18, 0xFC2); WriteColor(_denise, 19, 0xFFF);
                WriteColor(_denise, 21, 0x2E5); WriteColor(_denise, 22, 0x8F8); WriteColor(_denise, 23, 0xFFF);
                DrawSpritePlayfieldBackdrop(baseAddress, stride, lines);
                _denise.WriteRegister(0x098, 0x0041); // CLXCON: płaszczyzna 1, wartość 1
                SetupSpriteLists();
                break;
        }

        _denise.WriteRegister(0x100, _bplcon0);

        var fields = lace ? 2 : 1;
        ushort modulo = (ushort)(lace ? stride : 0);
        _denise.WriteRegister(0x108, modulo);
        _denise.WriteRegister(0x10A, modulo);

        for (var field = 0; field < fields; field++)
        {
            var longField = field == 0;
            var fieldOffset = (uint)(field * stride);
            var planeStrideBytes = stride * lines;
            if (mode == 4)
            {
                // W Dual Playfield PF1 = płaszczyzny 0,2,4 i PF2 = 1,3,5 mają osobne regiony
                SetDualPlayfieldPointers(_denise, baseAddress + fieldOffset, planeStrideBytes);
            }
            else
            {
                SetBitplanePointers(_denise, baseAddress + fieldOffset, planes, planeStrideBytes);
            }

            if (mode == 5)
            {
                _denise.WriteRegister(0x120, 0);
                _denise.WriteRegister(0x122, 0x2000);
                _denise.WriteRegister(0x128, 0);
                _denise.WriteRegister(0x12A, 0x2200);
            }

            for (var line = 0; line < AmigaProfile.LinesPerFrame; line++)
            {
                var row = line - AmigaProfile.FirstVisibleLine;
                if (mode == 4)
                {
                    var pf2Pri = row >= 128 ? (ushort)0x0040 : (ushort)0x0000;
                    if (pf2Pri != _bplcon2)
                    {
                        _bplcon2 = pf2Pri;
                        _denise.WriteRegister(0x104, _bplcon2);
                    }
                }
                _denise.RenderScanline(_chipRam, row, bitplaneDma: true, longField: longField, spriteDma: mode == 5);
            }
        }

        _clxdat = _denise.ReadClxdat();
        _version++;
        if (recordEvent)
        {
            var label = ModeParameter.Choices![mode].Label;
            Record("denise", lace ? $"{label} [LACE]" : label);
        }
    }

    private void DrawLoResBars(uint baseAddress, int planes, int stride, int lines)
    {
        var planeSize = stride * lines;
        for (var y = 0; y < lines; y++)
        {
            var band = y * 4 / lines;
            for (var x = 0; x < 320; x++)
            {
                var color = ((x / 10) + band * 8) & 31;
                WriteLoResPixel(_chipRam, baseAddress, planes, planeSize, x, y, color, stride);
            }
        }
    }

    private void DrawHiResPattern(uint baseAddress, int planes, int stride, int lines)
    {
        var planeSize = stride * lines;
        for (var y = 0; y < lines; y++)
        {
            for (var x = 0; x < 640; x++)
            {
                var color = ((x / 40) + (((x ^ y) & 1) == 0 ? 0 : 1)) & 15;
                WritePixel(_chipRam, baseAddress, planes, planeSize, stride, x, y, color);
            }
        }
    }

    private void DrawEhbBands(uint baseAddress, int planes, int stride, int lines)
    {
        var planeSize = stride * lines;
        var half = lines / 2;
        for (var y = 0; y < lines; y++)
        {
            var ehb = y >= half ? 32 : 0;
            for (var x = 0; x < 320; x++)
            {
                var color = (x / 10) % 32 + ehb;
                WriteLoResPixel(_chipRam, baseAddress, planes, planeSize, x, y, color, stride);
            }
        }
    }

    private void DrawHam6Gradient(uint baseAddress, int planes, int stride, int lines)
    {
        var planeSize = stride * lines;
        for (var y = 0; y < lines; y++)
        {
            var r = (y * 15) / Math.Max(1, lines - 1);
            // Piksel 0: ustaw paletę 0 (czarny), piksel 1: ustaw R, potem zmieniaj G i B wzdłuż linii
            WriteLoResPixel(_chipRam, baseAddress, planes, planeSize, 0, y, 0, stride);
            WriteLoResPixel(_chipRam, baseAddress, planes, planeSize, 1, y, 0x20 | r, stride);
            for (var x = 2; x < 320; x++)
            {
                int value;
                if ((x & 1) == 0)
                {
                    var g = ((x - 2) * 15) / 318;
                    value = 0x30 | (g & 0xF);
                }
                else
                {
                    var b = (((x + y) * 15) / 319) & 0xF;
                    value = 0x10 | b;
                }
                WriteLoResPixel(_chipRam, baseAddress, planes, planeSize, x, y, value, stride);
            }
        }
    }

    private void DrawDualPlayfield(uint baseAddress, int stride, int lines)
    {
        var planeSize = stride * lines;
        for (var y = 0; y < lines; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                // PF1: ukośne pasy (kolory 1..7 z przerwami przezroczystymi 0)
                var pf1 = ((x + y) / 16) % 4 == 0 ? 0 : (((x + y) / 16) % 7) + 1;
                // PF2: szachownica w tle (kolory 9..15, wartość 1..7 w płaszczyznach 1,3,5)
                var pf2 = ((x / 24) + (y / 24)) % 2 == 0 ? (((x / 24) % 7) + 1) : 0;

                for (var bit = 0; bit < 3; bit++)
                {
                    if (((pf1 >> bit) & 1) != 0) SetBit(_chipRam, baseAddress + (uint)((bit * 2) * planeSize), stride, x, y);
                    if (((pf2 >> bit) & 1) != 0) SetBit(_chipRam, baseAddress + (uint)((bit * 2 + 1) * planeSize), stride, x, y);
                }
            }
        }
    }

    private void DrawSpritePlayfieldBackdrop(uint baseAddress, int stride, int lines)
    {
        var planeSize = stride * lines;
        for (var y = 0; y < lines; y++)
        {
            for (var x = 0; x < 320; x++)
            {
                var value = (x is >= 96 and < 224 && y * 256 / lines is >= 80 and < 180)
                    ? ((x / 16 + y / 16) % 3 + 1)
                    : 0;
                if (value != 0) WriteLoResPixel(_chipRam, baseAddress, 2, planeSize, x, y, value, stride);
            }
        }
    }

    private void SetupSpriteLists()
    {
        // Sprite 0: rusza się w poziomie wokół X=130 (HSTART = 0x80 + 130 + _spriteShift)
        var h0 = 0x80 + 120 + _spriteShift;
        WriteSpriteList(0x2000, vstart: 0x68, vstop: 0x88, hstart: h0, dataA: 0x7FFE, dataB: 0xFFFF);
        // Sprite 2: statyczny w środku tak, żeby nakładać się z playfieldem i ze sprite'em 0
        WriteSpriteList(0x2200, vstart: 0x70, vstop: 0x90, hstart: 0x80 + 140, dataA: 0xFFFF, dataB: 0x3C3C);
    }

    private void WriteSpriteList(uint address, int vstart, int vstop, int hstart, ushort dataA, ushort dataB)
    {
        var pos = (ushort)(((vstart & 0xFF) << 8) | ((hstart >> 1) & 0xFF));
        var ctl = (ushort)(((vstop & 0xFF) << 8) | (((vstart >> 8) & 1) << 2) | (((vstop >> 8) & 1) << 1) | (hstart & 1));
        PutWord(_chipRam, address, pos);
        PutWord(_chipRam, address + 2, ctl);
        var ptr = address + 4;
        for (var line = vstart; line < vstop; line++)
        {
            PutWord(_chipRam, ptr, dataA);
            PutWord(_chipRam, ptr + 2, dataB);
            ptr += 4;
        }
        PutWord(_chipRam, ptr, 0);
        PutWord(_chipRam, ptr + 2, 0);
    }

    private static void WriteTiming(AmigaDenise denise, ushort diwStrt, ushort diwStop, ushort ddfStrt, ushort ddfStop)
    {
        denise.WriteRegister(0x08E, diwStrt);
        denise.WriteRegister(0x090, diwStop);
        denise.WriteRegister(0x092, ddfStrt);
        denise.WriteRegister(0x094, ddfStop);
    }

    private static void WriteColor(AmigaDenise denise, int index, ushort rgb12) =>
        denise.WriteRegister((ushort)(0x180 + index * 2), rgb12);

    private static void SetBitplanePointers(AmigaDenise denise, uint baseAddress, int planes, int planeSize)
    {
        for (var plane = 0; plane < planes; plane++)
        {
            var ptr = baseAddress + (uint)(plane * planeSize);
            denise.WriteRegister((ushort)(0x0E0 + plane * 4), (ushort)(ptr >> 16));
            denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)ptr);
        }
    }

    private static void SetDualPlayfieldPointers(AmigaDenise denise, uint baseAddress, int planeSize)
    {
        for (var plane = 0; plane < 6; plane++)
        {
            var ptr = baseAddress + (uint)(plane * planeSize);
            denise.WriteRegister((ushort)(0x0E0 + plane * 4), (ushort)(ptr >> 16));
            denise.WriteRegister((ushort)(0x0E2 + plane * 4), (ushort)ptr);
        }
    }

    private static void WriteLoResPixel(byte[] chipRam, uint baseAddress, int planes, int planeSize, int x, int y, int value, int stride = PlaneStrideLores) =>
        WritePixel(chipRam, baseAddress, planes, planeSize, stride, x, y, value);

    private static void WritePixel(byte[] chipRam, uint baseAddress, int planes, int planeSize, int stride, int x, int y, int value)
    {
        for (var plane = 0; plane < planes; plane++)
        {
            if (((value >> plane) & 1) != 0)
                SetBit(chipRam, baseAddress + (uint)(plane * planeSize), stride, x, y);
        }
    }

    private static void SetBit(byte[] chipRam, uint planeAddress, int stride, int x, int y)
    {
        var at = planeAddress + (uint)(y * stride + (x >> 3));
        chipRam[at] |= (byte)(0x80 >> (x & 7));
    }

    private static void PutWord(byte[] chipRam, uint address, ushort value)
    {
        chipRam[address] = (byte)(value >> 8);
        chipRam[address + 1] = (byte)value;
    }

    private static ushort DistinctOcsColor(int index)
    {
        var r = (index & 3) * 5;
        var g = ((index >> 2) & 3) * 5;
        var b = (((index >> 4) & 1) * 10) + ((index & 1) * 5);
        return (ushort)((r << 8) | (g << 4) | b);
    }
}
