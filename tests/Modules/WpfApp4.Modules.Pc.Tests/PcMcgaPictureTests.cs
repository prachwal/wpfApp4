using System.IO;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>
/// The picture of the MCGA in the session: mode 11h is 640x480 lines 1:1, mode 13h and the CGA modes are 400 lines (200 doubled), all from
/// IBM PS/2 Model 25 Technical Reference (June 1987): Figure 1-22 (mode summary, p. 1-39), Figures 1-49 and 1-50 (initialization tables, p. 1-62, 1-63),
/// "Display Support" (400 or 480 lines by the polarity of vertical sync, p. 1-38). A tiny 8086 program sets the mode through the ports and draws marker pixels.
/// </summary>
public sealed class PcMcgaPictureTests : IDisposable
{
    private const uint White = 0xFFFFFFFF;
    private const uint Black = 0xFF000000;
    private readonly string _folder = Directory.CreateTempSubdirectory("pc-mcga-picture").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions) session.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    // mov dx, port ; mov al, value ; out dx, al
    private static byte[] Out(int port, int value) => [0xBA, (byte)port, (byte)(port >> 8), 0xB0, (byte)value, 0xEE];

    // mov ax, segment ; mov es, ax ; mov byte ptr es:[offset], value
    private static byte[] Poke(int segment, int offset, int value) => [0xB8, (byte)segment, (byte)(segment >> 8), 0x8E, 0xC0, 0x26, 0xC6, 0x06, (byte)offset, (byte)(offset >> 8), (byte)value];

    private static byte[] Program(params byte[][] parts) => [.. parts.SelectMany(part => part), 0xF4];

    private static byte[] Crtc(int index, int value) => [.. Out(0x3D4, index), .. Out(0x3D5, value)];

    private PcEmulatorSession Run(byte[] program, string? optionRom = null)
    {
        string bios = Path.Combine(_folder, PcEmulatorSession.BiosFile);
        File.WriteAllBytes(bios, PcEmulatorSessionTests.TestBios(program));
        PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? bios : name == PcEmulatorSession.McgaOptionRomFile ? optionRom : null);
        _sessions.Add(session);
        Assert.True(session.SetConfiguration(PcPresets.All.Single(item => item.Id == "ibm-ps2-30")));
        for (int frame = 0; frame < 3; frame++) _ = session.StepFrame();
        Assert.Null(session.ConfigurationRefusal);
        return session;
    }

    private static uint[] Picture(PcEmulatorSession session)
    {
        uint[] pixels = new uint[session.FrameWidth * session.FrameHeight];
        long version = -1;
        Assert.True(session.TryRender(ref version, pixels));
        return pixels;
    }

    [Fact]
    public void TextMode_IsA640x400Picture()
    {
        PcEmulatorSession session = Run(PcEmulatorSessionTests.WriteHello);

        Assert.Equal(640, session.FrameWidth);
        Assert.Equal(400, session.FrameHeight);   // Figure 1-22: 640 by 400 for the 80-column text mode
        _ = Picture(session);
    }

    [Fact]
    public void Mode11_IsA640x480Picture_WithMarkersOnTheFirstAndLastLinesAndColumns()
    {
        // Figure 1-49/1-50 mode 11: index 10h = 1Ah, 3D8h = 18h, 3D9h = 3Fh (foreground = palette address 0Fh), vertical total FFh, adjust 0Ah, displayed DFh,
        // sync E9h, index 12h = 04h (negative vertical sync: 480 lines, p. 1-38). Pixels: 38400 bytes at A0000h, 80 per line, the most significant bit is the left PEL.
        byte[] program = Program(
            Crtc(0x04, 0xFF), Crtc(0x05, 0x0A), Crtc(0x06, 0xDF), Crtc(0x07, 0xE9), Crtc(0x12, 0x04), Crtc(0x10, 0x1A),
            Out(0x3D8, 0x18), Out(0x3D9, 0x3F),
            Poke(0xA000, 0, 0x80),                    // line 0, column 0
            Poke(0xA000, 80 * 239, 0x80),             // line 239, column 0
            Poke(0xA000, 80 * 479, 0x80),             // line 479, column 0
            Poke(0xA000, 79, 0x01),                   // line 0, column 639
            Poke(0xA000, 80 * 239 + 79, 0x01),        // line 239, column 639
            Poke(0xA000, 80 * 479 + 79, 0x01));       // line 479, column 639
        PcEmulatorSession session = Run(program);

        Assert.Equal(640, session.FrameWidth);
        Assert.Equal(480, session.FrameHeight);
        uint[] picture = Picture(session);
        Assert.Equal(640 * 480, picture.Length);
        foreach (int line in new[] { 0, 239, 479 })
        {
            Assert.Equal(White, picture[line * 640]);
            Assert.Equal(White, picture[line * 640 + 639]);
            Assert.Equal(Black, picture[line * 640 + 1]);
            Assert.Equal(Black, picture[line * 640 + 638]);
        }

        Assert.Equal(Black, picture[1 * 640]);       // lines 1 and 478 carry nothing: 1:1, no vertical doubling or squeezing
        Assert.Equal(Black, picture[478 * 640 + 639]);
        // Not counted: the 64 KiB memory is shared, and the text window left by reset (B8000h = A8000h in this memory) is part of the 38400 bytes of mode 11 (Figure 1-52).
    }

    [Fact]
    public void Mode11_WithOnlyIndex10hSet_StillGets480Lines_BecauseCgaTimingValuesAreOutOfRange()
    {
        // A CGA BIOS leaves its 6845 values (113 + 2 characters per line, 13.7 kHz) in the registers: the monitor cannot lock, the mode's standard timing is used.
        byte[] program = Program(Crtc(0x00, 0x71), Crtc(0x04, 0x1F), Crtc(0x06, 0x19), Crtc(0x10, 0x1A), Out(0x3D8, 0x18), Out(0x3D9, 0x3F), Poke(0xA000, 80 * 479, 0x80));
        PcEmulatorSession session = Run(program);

        Assert.Equal(480, session.FrameHeight);
        Assert.Equal(White, Picture(session)[479 * 640]);
    }

    [Fact]
    public void Mode13_IsA400LinePicture_With200LinesDoubled()
    {
        // Figure 1-49/1-50 mode 13: index 10h = 19h, 3D8h = 08h, 3D9h = 30h, 3DDh = 04h; vertical registers of the 400-line tables stay (reset state of modes 2,3).
        // Palette address 255 set to white. Pixels: one byte each, 320 per line, from A0000h.
        byte[] program = Program(
            Out(0x3C8, 255), Out(0x3C9, 0x3F), Out(0x3C9, 0x3F), Out(0x3C9, 0x3F),
            Crtc(0x10, 0x19), Out(0x3DD, 0x04), Out(0x3D8, 0x08), Out(0x3D9, 0x30),
            Poke(0xA000, 0, 0xFF),                    // line 0, column 0
            Poke(0xA000, 100 * 320 + 160, 0xFF),      // line 100, column 160
            Poke(0xA000, 199 * 320 + 319, 0xFF));     // line 199, column 319
        PcEmulatorSession session = Run(program);

        Assert.Equal(640, session.FrameWidth);
        Assert.Equal(400, session.FrameHeight);
        uint[] picture = Picture(session);
        Assert.Equal(640 * 400, picture.Length);
        // Every PEL is two dots wide and every line is shown twice (double-scanned, "8-by-8 character box, double-scanned", Figure 1-22).
        foreach ((int x, int y) in new[] { (0, 0), (0, 1), (1, 0), (1, 1), (320, 200), (321, 201), (638, 398), (639, 399) })
        {
            Assert.Equal(White, picture[y * 640 + x]);
        }

        Assert.Equal(Black, picture[2]);
        Assert.Equal(Black, picture[2 * 640]);
        Assert.Equal(Black, picture[397 * 640 + 639]);
        Assert.Equal(12, picture.Count(pixel => pixel == White));
    }

    [Fact]
    public void Cga640x200Mode_IsA400LinePicture_With200LinesDoubled()
    {
        // Mode 6 (Figure 1-49/1-50: 3D8h = 18h, 3D9h = 3Fh, index 10h = 18h): even lines at B8000h, odd lines at BA000h.
        byte[] program = Program(Crtc(0x10, 0x18), Out(0x3D8, 0x18), Out(0x3D9, 0x3F), Poke(0xB800, 0, 0x80), Poke(0xB800 + 0x200, 0, 0x01));   // B800:0000 and BA00:0000 (segment B800 + 200h)
        PcEmulatorSession session = Run(program);

        Assert.Equal(400, session.FrameHeight);
        uint[] picture = Picture(session);
        Assert.Equal(White, picture[0]);                  // line 0 of 200 -> lines 0 and 1
        Assert.Equal(White, picture[640]);
        Assert.Equal(Black, picture[2 * 640]);
        Assert.Equal(White, picture[2 * 640 + 7]);        // odd line 1 of 200 (BA000h) -> lines 2 and 3
        Assert.Equal(White, picture[3 * 640 + 7]);
    }

    [Fact]
    public void ABufferOfAnotherSize_IsNotFilled_AndTheNextCallWithTheRightSizeIs()
    {
        PcEmulatorSession session = Run(Program(
            Crtc(0x04, 0xFF), Crtc(0x05, 0x0A), Crtc(0x06, 0xDF), Crtc(0x07, 0xE9), Crtc(0x12, 0x04), Crtc(0x10, 0x1A), Out(0x3D8, 0x18), Out(0x3D9, 0x3F)));
        long version = -1;

        Assert.False(session.TryRender(ref version, new uint[640 * 400]));   // cut for the old size: the frame is delivered on the next call
        Assert.Equal(-1, version);
        Assert.True(session.TryRender(ref version, new uint[640 * 480]));
    }

    // ---- vertical retrace interrupt through the CPU (TR 1-51, 1-71): IRQ2 = INT 0Ah ----

    private const int CounterAddress = 0x0500;

    /// <summary>
    /// 8086 program: PIC (base vector 08h, IRQ2 unmasked), INT 0Ah vector at F000:handler, memory controller index 11h per TR 1-71 (clear bit 4, clear bit 5, set bit 4),
    /// then an idle loop. The handler counts in 0000:0500, acknowledges the PIC and re-arms the latch (clear bit 4, set bit 4); with <paramref name="stopAfter"/> &gt; 0 it writes
    /// 30h (bit 5 = 1: IRQ2 disabled) instead of re-arming once the count reaches it.
    /// </summary>
    private static byte[] RetraceCounterProgram(int stopAfter)
    {
        byte[] handler =
        [
            0x50, 0x52,                                   // push ax ; push dx
            0xFF, 0x06, CounterAddress & 0xFF, CounterAddress >> 8,   // inc word ptr [counter]  (DS = 0 from the main program)
            .. stopAfter > 0 ? StopOrRearm(stopAfter) : Rearm(),
            .. Out(0x20, 0x20),                           // EOI
            0x5A, 0x58, 0xCF,                             // pop dx ; pop ax ; iret
        ];
        byte[] Setup(int handlerOffset) =>
        [
            0xFA, 0x31, 0xC0, 0x8E, 0xD8, 0x8E, 0xD0, 0xBC, 0x00, 0x70,                         // cli ; xor ax,ax ; mov ds,ax ; mov ss,ax ; mov sp,7000h
            0xC7, 0x06, 0x28, 0x00, (byte)handlerOffset, (byte)(handlerOffset >> 8),            // mov word ptr [0028h], handler  (INT 0Ah)
            0xC7, 0x06, 0x2A, 0x00, 0x00, 0xF0,                                                  // mov word ptr [002Ah], F000h
            .. Out(0x20, 0x13), .. Out(0x21, 0x08), .. Out(0x21, 0x09), .. Out(0x21, 0xFB),     // 8259: ICW1 (edge, single, ICW4), ICW2 = 08h, ICW4 = 09h, IMR: IRQ2 open
            .. Crtc(0x11, 0x00), .. Crtc(0x11, 0x10),                                             // TR 1-71: clear bits 4 and 5 (latch cleared, IRQ2 enabled), set bit 4
            0xFB, 0xEB, 0xFE,                                                                   // sti ; jmp $
        ];
        int length = Setup(0).Length;
        return [.. Setup(0xE000 + length), .. handler];

        static byte[] Rearm() => [.. Out(0x3D4, 0x11), .. Out(0x3D5, 0x00), .. Out(0x3D5, 0x10)];
        static byte[] StopOrRearm(int count)
        {
            byte[] rearm = Rearm();
            byte[] stop = [.. Out(0x3D4, 0x11), .. Out(0x3D5, 0x30)];
            return
            [
                0x83, 0x3E, CounterAddress & 0xFF, CounterAddress >> 8, (byte)count,   // cmp word ptr [counter], count
                0x75, (byte)(stop.Length + 2),                                                // jne rearm
                .. stop, 0xEB, (byte)rearm.Length,                                            // disable ; jmp done
                .. rearm,
            ];
        }
    }

    private static int Interrupts(PcEmulatorSession session)
    {
        byte[] bytes = session.ReadMemory(CounterAddress, 2);
        return bytes[0] | bytes[1] << 8;
    }

    [Fact]
    public void RetraceInterrupt_ReachesTheCpuOncePerFrame_At70Hz()
    {
        // 400-line tables of reset: 449 lines of 800 dot clocks at 25.175 MHz = 70.08 Hz (TR 1-38, 1-47). The handler re-arms the latch each time (TR 1-71).
        PcEmulatorSession session = Run(RetraceCounterProgram(stopAfter: 0));   // 3 frames of 1/60 s
        for (int frame = 0; frame < 57; frame++) _ = session.StepFrame();       // 60 in all: one second

        int count = Interrupts(session);
        Assert.InRange(count, 69, 71);   // 70.08 per second, minus the start of the program
    }

    [Fact]
    public void RetraceInterrupt_DoesNotArrive_AfterIrq2IsDisabledInIndex11h()
    {
        PcEmulatorSession session = Run(RetraceCounterProgram(stopAfter: 20));
        for (int frame = 0; frame < 57; frame++) _ = session.StepFrame();

        Assert.Equal(20, Interrupts(session));   // the handler wrote 30h (bit 5 = 1) at the 20th and no further interrupt came in the remaining 40 or more
    }

    // ---- the option ROM (tools/mcgabios, built locally into roms/ibm-mcga; the tests do nothing when the file is missing) ----

    private static string? FindOptionRom()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", PcEmulatorSession.McgaRomFolder, PcEmulatorSession.McgaOptionRomFile);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    /// <summary>The mode set clears 64 KiB with REP STOSW on the 8086 (hundreds of thousands of cycles), so the program gets more frames than <see cref="Run"/> gives.</summary>
    private PcEmulatorSession RunRom(byte[] program, string rom)
    {
        PcEmulatorSession session = Run(program, rom);
        for (int frame = 0; frame < 30; frame++) _ = session.StepFrame();
        return session;
    }

    private const int Int10Seen = 0x0600;      // the stand-in for the BIOS INT 10h stores AX here and returns
    private const int ModeResult = 0x0602;     // AX of AH=0Fh
    private const int PixelResult = 0x0604;    // AX of the last AH=0Dh
    private const int PixelResult2 = 0x0606;

    private static byte[] Int10(int ax) => [0xB8, (byte)ax, (byte)(ax >> 8), 0xCD, 0x10];

    private static byte[] Pixel(int ah, int al, int x, int y) => [0xB9, (byte)x, (byte)(x >> 8), 0xBA, (byte)y, (byte)(y >> 8), .. Int10(ah << 8 | al)];

    private static byte[] Store(int address) => [0xA3, (byte)address, (byte)(address >> 8)];   // mov [address], ax

    /// <summary>Test BIOS: stand-in INT 10h (stores AX at 0000:0600), the option ROM init as the BIOS scan calls it (C000:0003), then <paramref name="body"/>.</summary>
    private static byte[] WithOptionRom(params byte[][] body)
    {
        byte[] Main(int stub) =>
        [
            0xFA, 0x31, 0xC0, 0x8E, 0xD8, 0x8E, 0xD0, 0xBC, 0x00, 0x70,                         // cli ; xor ax,ax ; mov ds,ax ; mov ss,ax ; mov sp,7000h
            0xC7, 0x06, 0x40, 0x00, (byte)stub, (byte)(stub >> 8), 0xC7, 0x06, 0x42, 0x00, 0x00, 0xF0,   // INT 10h -> F000:stub
            0x9A, 0x03, 0x00, 0x00, 0xC0,                                                        // call far C000:0003 (the option ROM hooks INT 10h)
            .. body.SelectMany(part => part),
            0xF4,
        ];
        int stubOffset = 0xE000 + Main(0).Length;
        return [.. Main(stubOffset), .. Store(Int10Seen), 0xCF];                                 // stub: mov [0600h], ax ; iret
    }

    [Fact]
    public void OptionRom_HasTheHeaderAndChecksum_OfAnOptionRom()
    {
        if (FindOptionRom() is not { } rom) return;
        byte[] image = File.ReadAllBytes(rom);

        Assert.Equal(0x55, image[0]);
        Assert.Equal(0xAA, image[1]);
        Assert.Equal(image.Length / 512, image[2]);
        Assert.Equal(0, image.Length % 2048);
        Assert.Equal(0, image.Sum(value => value) % 256);
    }

    [Fact]
    public void OptionRom_Mode13_Is400LinesWithPixelsFromInt10_AndTheModeIsReported()
    {
        if (FindOptionRom() is not { } rom) return;
        byte[] program = WithOptionRom(
            Poke(0xA000, 0, 0x0F),                    // left over in the memory: the mode set clears it
            Int10(0x0013),
            Pixel(0x0C, 0x0F, 10, 20),                // white, palette address 15 (TR Figure 1-51)
            Pixel(0x0C, 0x04, 319, 199),              // red = 2Ah,00h,00h
            Pixel(0x0C, 0x0F, 320, 0),                // outside: ignored
            Pixel(0x0D, 0x00, 10, 20), Store(PixelResult),
            Pixel(0x0D, 0x00, 11, 20), Store(PixelResult2),
            Int10(0x0F00), Store(ModeResult));
        PcEmulatorSession session = RunRom(program, rom);

        Assert.Equal(640, session.FrameWidth);
        Assert.Equal(400, session.FrameHeight);
        uint[] picture = Picture(session);
        Assert.Equal(White, picture[40 * 640 + 20]);     // PEL (10,20) is 2x2 dots
        Assert.Equal(White, picture[41 * 640 + 21]);
        Assert.Equal(0xFFAA0000u, picture[398 * 640 + 638]);
        Assert.Equal(Black, picture[0]);                  // cleared by the mode set
        Assert.Equal(4 + 4, picture.Count(pixel => pixel != Black));   // the two PELs only
        Assert.Equal(0x0F, session.ReadMemory(PixelResult, 1)[0]);
        Assert.Equal(0x00, session.ReadMemory(PixelResult2, 1)[0]);
        Assert.Equal([0x13, 40], session.ReadMemory(ModeResult, 2));   // AL = mode, AH = columns
        Assert.Equal([0x13], session.ReadMemory(0x449, 1));            // BDA mode 0040:0049
    }

    [Fact]
    public void OptionRom_Mode11_Is480LinesWithPixelsFromInt10()
    {
        if (FindOptionRom() is not { } rom) return;
        byte[] program = WithOptionRom(
            Int10(0x0011),
            Pixel(0x0C, 0x01, 0, 0),
            Pixel(0x0C, 0x01, 639, 479),
            Pixel(0x0C, 0x01, 8, 100), Pixel(0x0C, 0x00, 8, 100),    // set, then cleared
            Pixel(0x0D, 0x00, 639, 479), Store(PixelResult),
            Pixel(0x0D, 0x00, 638, 479), Store(PixelResult2),
            Int10(0x0F00), Store(ModeResult));
        PcEmulatorSession session = RunRom(program, rom);

        Assert.Equal(480, session.FrameHeight);
        uint[] picture = Picture(session);
        Assert.Equal(White, picture[0]);
        Assert.Equal(White, picture[479 * 640 + 639]);
        Assert.Equal(Black, picture[1]);
        Assert.Equal(Black, picture[100 * 640 + 8]);
        Assert.Equal(2, picture.Count(pixel => pixel != Black));
        Assert.Equal(0x01, session.ReadMemory(PixelResult, 1)[0]);
        Assert.Equal(0x00, session.ReadMemory(PixelResult2, 1)[0]);
        Assert.Equal([0x11, 80], session.ReadMemory(ModeResult, 2));
    }

    [Fact]
    public void OptionRom_PassesOtherModesAndCalls_OnToThePreviousInt10_AndPutsTheTextRegistersBack()
    {
        if (FindOptionRom() is not { } rom) return;
        byte[] program = WithOptionRom(
            Int10(0x0013),
            Int10(0x0003),                            // the BIOS gets it; before that the ROM clears 3DDh and index 10h (else 13h would stay)
            Store(PixelResult),                       // AX on return: the stand-in left it alone
            Poke(0xB800, 0, 'A'), Poke(0xB800, 1, 0x07),
            Int10(0x1234));                           // an AH the ROM does not know goes on as well
        PcEmulatorSession session = RunRom(program, rom);

        Assert.Equal(0x1234, session.ReadMemory(Int10Seen, 2) is [var low, var high] ? low | high << 8 : -1);
        Assert.Equal(400, session.FrameHeight);
        Assert.StartsWith("A", session.ReadScreenText(), StringComparison.Ordinal);   // text mode again: the B8000h window is shown as characters
    }

    private static string? FindLocalRom(string relative)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", relative);
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    private PcEmulatorSession RealGlaBios(string glabios, string? optionRom)
    {
        PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? glabios : name == PcEmulatorSession.McgaOptionRomFile ? optionRom : null);
        _sessions.Add(session);
        Assert.True(session.SetConfiguration(PcPresets.All.Single(item => item.Id == "ibm-ps2-30")));
        return session;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RealGlaBios_WithAndWithoutTheOptionRom_ReachesTheBannerAndDiskBootFail(bool withOptionRom)
    {
        string? glabios = FindLocalRom(Path.Combine("ibm-pc-5150", PcEmulatorSession.BiosFile));
        string? rom = FindOptionRom();
        if (glabios is null || withOptionRom && rom is null) return;   // skipped: the ROMs are local only

        PcEmulatorSession session = RealGlaBios(glabios, withOptionRom ? rom : null);
        string screen = string.Empty;
        for (int frame = 0; frame < 3_000 && !screen.Contains("Disk Boot Fail", StringComparison.Ordinal); frame++)
        {
            _ = session.StepFrame();
            if (frame % 10 == 0) screen = session.ReadScreenText();
        }

        Assert.Contains("GLaBIOS", screen, StringComparison.Ordinal);
        Assert.Contains("Disk Boot Fail", screen, StringComparison.Ordinal);
    }

    /// <summary>
    /// Regression: with the option ROM fitted GLaBIOS used to stop at a beep code with a blank screen, because the ROM left the equipment word video bits
    /// (0040:0010 bits 5-4) at 00b, which GLaBIOS treats as "no video" after its ROM scan, and because the init enabled interrupts (STI) in the middle of POST.
    /// Now a boot sector on a floppy sets the mode through INT 10h of the ROM and draws a pixel.
    /// </summary>
    [Theory]
    [InlineData(0x13, 400)]
    [InlineData(0x11, 480)]
    public void RealGlaBios_WithTheOptionRom_BootsAFloppyThatSetsAMcgaModeThroughInt10(int mode, int lines)
    {
        string? glabios = FindLocalRom(Path.Combine("ibm-pc-5150", PcEmulatorSession.BiosFile));
        if (glabios is null || FindOptionRom() is not { } rom) return;   // skipped: the ROMs are local only

        byte[] image = new byte[737280];
        byte[] code =
        [
            .. Int10(mode),                                          // AX = 0013h or 0011h
            .. Pixel(0x0C, mode == 0x13 ? 0x0F : 0x01, 10, 20),       // white pixel at (10,20)
            0xEB, 0xFE,                                              // jmp $
        ];
        code.CopyTo(image, 0);
        image[510] = 0x55;
        image[511] = 0xAA;
        string disk = Path.Combine(_folder, "boot.img");
        File.WriteAllBytes(disk, image);
        PcEmulatorSession session = RealGlaBios(glabios, rom);
        Assert.True(session.InsertDisk(disk, 0));

        int white = mode == 0x13 ? 40 * 640 + 20 : 20 * 640 + 10;     // mode 13h: PEL is 2x2 dots
        for (int frame = 0; frame < 3_000; frame++)
        {
            _ = session.StepFrame();
            if (frame % 20 == 0 && session.FrameHeight == lines && Picture(session)[white] == White) break;
        }

        Assert.Equal(lines, session.FrameHeight);
        uint[] picture = Picture(session);
        Assert.Equal(White, picture[white]);
        Assert.Equal(mode == 0x13 ? 4 : 1, picture.Count(pixel => pixel == White));
    }
}
