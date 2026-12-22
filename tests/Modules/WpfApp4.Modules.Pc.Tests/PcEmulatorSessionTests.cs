using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcEmulatorSessionTests : IDisposable
{
    // MOV AX,B800h / MOV ES,AX / MOV BYTE ES:[0],'H' / MOV BYTE ES:[1],07h / HLT
    internal static readonly byte[] WriteHello = [0xB8, 0x00, 0xB8, 0x8E, 0xC0, 0x26, 0xC6, 0x06, 0x00, 0x00, 0x48, 0x26, 0xC6, 0x06, 0x01, 0x00, 0x07, 0xF4];

    private readonly string _folder = Directory.CreateTempSubdirectory("pc-session").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    internal string BiosPath { get; private set; } = string.Empty;

    /// <summary>A session whose BIOS file is the test program (or no BIOS at all when <paramref name="withBios"/> is false).</summary>
    internal PcEmulatorSession Session(bool withBios = true, byte[]? program = null)
    {
        if (withBios)
        {
            BiosPath = Path.Combine(_folder, $"bios-{Guid.NewGuid():N}.rom");
            File.WriteAllBytes(BiosPath, TestBios(program ?? WriteHello));
        }

        string bios = BiosPath;
        PcEmulatorSession session = new(name => withBios && name == PcEmulatorSession.BiosFile ? bios : null);
        _sessions.Add(session);
        return session;
    }

    internal string NewFile(string name, int length)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, new byte[length]);
        return path;
    }

    /// <summary>8 KiB BIOS: the program at its start (FE000h) and the reset jump at FFFF0h.</summary>
    internal static byte[] TestBios(byte[] program)
    {
        byte[] bios = new byte[0x2000];
        Array.Fill(bios, (byte)0xF4);
        program.CopyTo(bios, 0);
        // JMP FAR F000:E000 at the reset vector FFFF0h (offset 1FF0h of the BIOS image).
        bios[0x1FF0] = 0xEA;
        bios[0x1FF1] = 0x00;
        bios[0x1FF2] = 0xE0;
        bios[0x1FF3] = 0x00;
        bios[0x1FF4] = 0xF0;
        return bios;
    }

    [Fact]
    public void TextFont_UsesTheCp437FontFileInAProfileWithoutVga()
    {
        string fontPath = Path.Combine(_folder, "font.bin");
        byte[] font = new byte[PcEmulatorSession.VgaFontLength];
        font[0xCD * 16 + 7] = 0xFF;
        File.WriteAllBytes(fontPath, font);
        PcEmulatorSession withFile = new(name => name == PcEmulatorSession.VgaFontFile ? fontPath : null);
        _sessions.Add(withFile);
        Assert.True(withFile.SelectProfile("pc5150-cga"));

        Assert.Equal(PcEmulatorSession.VgaFontFile, withFile.TextFont().FileName);
        Assert.Equal(0xFF, withFile.TextFont().GetGlyphRows(0xCD)[7]);
        Assert.Same(WpfApp4.RasterDisplay.Glyphs.Cp437RetroFont.Instance, Session().TextFont());
    }

    [Fact]
    public void WithoutBios_NoMachine_AndTheScreenStaysBlank()
    {
        PcEmulatorSession session = Session(withBios: false);

        Assert.False(session.HasBios);
        session.PowerCycle();
        Assert.False(session.StepFrame());
        Assert.Equal(string.Empty, session.ReadScreenText());

        long version = -1;
        uint[] frame = new uint[PcEmulatorSession.ScreenWidth * PcEmulatorSession.ScreenHeight];
        Assert.True(session.TryRender(ref version, frame));
        Assert.All(frame, pixel => Assert.Equal(0xFF000000u, pixel));
    }

    [Fact]
    public void BiosProgram_WritesToTheScreen_OnTheFirstFrame()
    {
        PcEmulatorSession session = Session();

        session.PowerCycle();
        _ = session.StepFrame();

        Assert.StartsWith("H", session.ReadScreenText(), StringComparison.Ordinal);
        Assert.True(session.IsHalted);
    }

    [Fact]
    public void XtEga_MapsTheLocalOptionRom()
    {
        string bios = Path.Combine(_folder, "bios.rom");
        string ega = Path.Combine(_folder, "ega.rom");
        File.WriteAllBytes(bios, TestBios([0xF4]));
        byte[] option = new byte[512];
        option[0] = 0x55;
        option[1] = 0xAA;
        option[2] = 1;
        File.WriteAllBytes(ega, option);
        PcEmulatorSession session = new(name => name == PcEmulatorSession.BiosFile ? bios
            : name == PcEmulatorSession.EgaOptionRomFile ? ega : null);
        _sessions.Add(session);
        Assert.True(session.SelectProfile("pc5150-ega"));
        session.PowerCycle();

        Assert.Equal(option[..3], session.ReadMemory(0xC0000, 3));
    }

    [Fact]
    public void TextFrame_DrawsTheGlyphInTheLightGrayOfTheAttribute()
    {
        PcEmulatorSession session = Session();
        session.PowerCycle();
        _ = session.StepFrame();

        long version = -1;
        uint[] frame = new uint[PcEmulatorSession.ScreenWidth * PcEmulatorSession.ScreenHeight];
        Assert.True(session.TryRender(ref version, frame));
        // The attribute 07h is light gray on black; the H in cell 0 has ink pixels and paper pixels.
        Assert.Contains(0xFFAAAAAAu, frame);
        Assert.Contains(0xFF000000u, frame);
        Assert.False(session.TryRender(ref version, frame), "an unchanged frame is not drawn again");
    }

    [Fact]
    public void Profiles_ListEveryModelWithEveryCard()
    {
        PcEmulatorSession session = Session(withBios: false);

        Assert.Equal(16, session.Profiles.Count);
        Assert.Equal(16, session.Profiles.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());
        Assert.Contains(session.Profiles, p => p.Id == "pc486sx-vga");
        Assert.Contains(session.Profiles, p => p.Id == "pc486dx-vga");
        Assert.Contains(session.Profiles, p => p.Id == "pc486dx2-vga");
        Assert.Contains(session.Profiles, p => p.Id == "pc5160-ega");
        Assert.Contains(session.Profiles, p => p.Id == "pc5160-vga");
        Assert.Contains(session.Profiles, p => p.Id == "pc5170-ega");
        Assert.Contains(session.Profiles, p => p.Id == "pc5170-vga");
        Assert.Equal(PcProfilesDefault, session.SelectedProfileId);
    }

    private const string PcProfilesDefault = "pc5150-cga";

    [Fact]
    public void SelectProfile_SwitchesTheCard_AndRejectsUnknownIds()
    {
        PcEmulatorSession session = Session();
        session.PowerCycle();

        Assert.True(session.SelectProfile("pc5150-mda"));
        Assert.Equal("pc5150-mda", session.SelectedProfileId);
        Assert.True(session.IsMonochrome);
        Assert.False(session.SelectProfile("pc5150-xga"));
        Assert.Equal("pc5150-mda", session.SelectedProfileId);
    }

    [Fact]
    public void VgaProfile_WithoutVgaBios_ReportsTheMissingRomInsteadOfStarting()
    {
        PcEmulatorSession session = Session();
        Assert.True(session.SelectProfile("pc5150-vga"));

        session.PowerCycle();

        Assert.Equal(PcEmulatorSession.ErrorNoVgaBios, session.LastError);
        Assert.Equal("ibm-vga/vgabios-lgpl-8086.bin", PcEmulatorSession.VgaBiosLocation);
        Assert.Equal("ibm-vga/vgabios-lgpl-8086.bin", PcEmulatorSession.VgaBiosLocation);
    }

    [Fact]
    public void Floppy_InsertAndEject_ShowInMediaInUse()
    {
        PcEmulatorSession session = Session();
        string disk = NewFile("boot.img", 368640);

        Assert.True(session.InsertDisk(disk, 0));
        Assert.Equal(Path.GetFullPath(disk), session.FloppyPath(0));
        IMediaHolder holder = session;
        MediaUse use = Assert.Single(holder.MediaInUse);
        Assert.Equal("drive-a", use.Slot);
        Assert.False(use.Writable);

        Assert.True(session.EjectDisk(0));
        Assert.Null(session.FloppyPath(0));
        Assert.Empty(holder.MediaInUse);
    }

    [Fact]
    public void Floppy_WritableImage_CannotBeTakenByAnotherMachine()
    {
        PcEmulatorSession first = Session();
        PcEmulatorSession second = Session();
        string disk = NewFile("shared.img", 368640);
        Assert.True(first.InsertDisk(disk, 0));
        Assert.True(first.SetFloppyWritable(0, true));

        Assert.False(second.InsertDisk(disk, 0));
        Assert.Equal(MediaInUseException.MessageKey, second.LastError);
        Assert.Null(second.FloppyPath(0));
    }

    [Fact]
    public void Floppy_NotAnImageOfAnyFormat_IsRefusedWithTheReason()
    {
        PcEmulatorSession session = Session();
        string junk = NewFile("junk.img", 1000);

        Assert.False(session.InsertDisk(junk, 0));
        Assert.False(string.IsNullOrEmpty(session.LastError));
        Assert.Null(session.FloppyPath(0));
    }

    [Fact]
    public void HardDisk_NeedsTheXtIdeCard()
    {
        PcEmulatorSession session = Session();
        string image = NewFile("dos.img", 2064384);

        Assert.False(session.InsertHardDisk(image, writable: true));
        Assert.Equal(PcEmulatorSession.ErrorNoHardDisk, session.LastError);
        Assert.Null(session.DescribeHardDisk());
    }

    [Fact]
    public void HardDisk_WithTheCard_InsertsAndDescribesTheImage()
    {
        PcEmulatorSession session = Session();
        session.SetXtIde(true);
        string image = NewFile("dos.img", 2064384); // 4 cylinders of 16 heads x 63 sectors

        Assert.True(session.InsertHardDisk(image, writable: true));
        EmulatorHardDisk? disk = session.DescribeHardDisk();
        Assert.NotNull(disk);
        Assert.Equal("dos.img", disk.ImageName);
        Assert.True(disk.IsWritable);
        Assert.True(disk.IsConnected);
        Assert.Contains(((IMediaHolder)session).MediaInUse, use => use.Slot == PcEmulatorSession.HardDiskSlot && use.Writable);

        session.SetXtIde(false);
        Assert.Null(session.DescribeHardDisk());
        Assert.Empty(((IMediaHolder)session).MediaInUse);
    }

    [Fact]
    public void Registers_AndBreakpoints_ReachTheDebugger()
    {
        PcEmulatorSession session = Session();
        session.PowerCycle();

        var registers = session.ReadRegisters();
        Assert.Contains(registers, r => r.Name == "AX" && r.BitWidth == 16);
        Assert.Contains("AX=", session.FormatRegisters(registers), StringComparison.Ordinal);

        Assert.True(session.ToggleBreakpoint(0x0000));
        Assert.Equal([(uint)0], session.GetBreakpoints());
        Assert.False(session.ToggleBreakpoint(0x0000));
        Assert.Empty(session.GetBreakpoints());
        Assert.Equal(4, session.ReadMemory(0, 4).Length);
        Assert.Contains("ADD [BX+SI],AL", session.DisassembleAt(0, 1), StringComparison.Ordinal);
    }

    [Fact]
    public void Disassembler8086_FormatsImmediateAndRelativeInstructions()
    {
        byte[] program = [0xB8, 0x34, 0x12, 0x05, 0x01, 0x00, 0xEB, 0xFE, 0x8B, 0x46, 0xFE, 0xF4];

        string listing = Pc8086Disassembler.Disassemble(0, 5, address => program[address % program.Length]);

        Assert.Contains("MOV AX,#$1234", listing, StringComparison.Ordinal);
        Assert.Contains("ADD AX,#$0001", listing, StringComparison.Ordinal);
        Assert.Contains("JMP $0006", listing, StringComparison.Ordinal);
        Assert.Contains("MOV AX,[BP-$2]", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void Disassembler80286_DecodesSystemInstructionsAndKeeps8088EscapeBehavior()
    {
        byte[] program = [0x0F, 0x01, 0x07, 0x0F, 0x02, 0xC0, 0x0F, 0x05];

        string listing = Pc8086Disassembler.Disassemble(0, 3, address => program[address], is80286: true);
        string listing8088 = Pc8086Disassembler.Disassemble(0, 1, address => program[address]);

        Assert.Contains("SGDT [BX]", listing, StringComparison.Ordinal);
        Assert.Contains("LAR AX,AX", listing, StringComparison.Ordinal);
        Assert.Contains("LOADALL", listing, StringComparison.Ordinal);
        Assert.Contains("POP CS", listing8088, StringComparison.Ordinal);
    }

    [Fact]
    public void Disassembler80286_Decodes80186IntegerAnd286SystemGroups()
    {
        byte[] program = [
            0x60, 0x61, 0x62, 0x00, 0x63, 0xC1,
            0x68, 0x34, 0x12, 0x6A, 0xFE, 0x69, 0xD2, 0x78, 0x56, 0x6B, 0xC3, 0xFE,
            0x6C, 0x6D, 0x6E, 0x6F, 0xC0, 0xC0, 0x04, 0xC1, 0xC0, 0x03,
            0xC8, 0x34, 0x12, 0x02, 0xC9,
            0x0F, 0x00, 0xC0, 0x0F, 0x01, 0xE0, 0x0F, 0x06
        ];

        string listing = Pc8086Disassembler.Disassemble(0, 19, address => program[address], is80286: true);

        Assert.Contains("PUSHA", listing, StringComparison.Ordinal);
        Assert.Contains("POPA", listing, StringComparison.Ordinal);
        Assert.Contains("BOUND AX,[BX+SI]", listing, StringComparison.Ordinal);
        Assert.Contains("ARPL CX,AX", listing, StringComparison.Ordinal);
        Assert.Contains("PUSH #$1234", listing, StringComparison.Ordinal);
        Assert.Contains("PUSH #-$02", listing, StringComparison.Ordinal);
        Assert.Contains("IMUL DX,DX,#$5678", listing, StringComparison.Ordinal);
        Assert.Contains("IMUL AX,BX,#-$02", listing, StringComparison.Ordinal);
        Assert.Contains("INSB", listing, StringComparison.Ordinal);
        Assert.Contains("INSW", listing, StringComparison.Ordinal);
        Assert.Contains("OUTSB", listing, StringComparison.Ordinal);
        Assert.Contains("OUTSW", listing, StringComparison.Ordinal);
        Assert.Contains("ROL AL,#$04", listing, StringComparison.Ordinal);
        Assert.Contains("ROL AX,#$03", listing, StringComparison.Ordinal);
        Assert.Contains("ENTER #$1234,#$02", listing, StringComparison.Ordinal);
        Assert.Contains("LEAVE", listing, StringComparison.Ordinal);
        Assert.Contains("SLDT AX", listing, StringComparison.Ordinal);
        Assert.Contains("SMSW AX", listing, StringComparison.Ordinal);
        Assert.Contains("CLTS", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void Disassembler386_DecodesOperandAndAddressOverridesAndCommon386Instructions()
    {
        byte[] program = [0x66, 0xB8, 0x78, 0x56, 0x34, 0x12, 0x66, 0x89, 0xD8,
            0x67, 0x66, 0x8B, 0x44, 0x8D, 0xF0, 0x66, 0xE9, 0x01, 0x00, 0x00, 0x00,
            0x0F, 0xA2, 0x66, 0x0F, 0xAF, 0xC1, 0x0F, 0xB6, 0xC1, 0x66, 0x0F, 0xC1, 0xD8, 0x0F, 0x01, 0x07];

        string listing = Pc386Disassembler.Disassemble(0, 9, address => address < program.Length ? program[address] : (byte)0xF4, is486: true, supportsCpuid: true);

        Assert.Contains("MOV EAX,#$12345678", listing, StringComparison.Ordinal);
        Assert.Contains("MOV EAX,EBX", listing, StringComparison.Ordinal);
        Assert.Contains("MOV EAX,[EBP+ECX*4-$10]", listing, StringComparison.Ordinal);
        Assert.Contains("JMP $00000016", listing, StringComparison.Ordinal);
        Assert.Contains("CPUID", listing, StringComparison.Ordinal);
        Assert.True(listing.Contains("IMUL EAX,ECX", StringComparison.Ordinal), listing);
        Assert.Contains("MOVZX AX,CL", listing, StringComparison.Ordinal);
        Assert.Contains("XADD EAX,EBX", listing, StringComparison.Ordinal);
        Assert.Contains("SGDT [BX]", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void DebuggerReadsPhysicalRamAbove64KiBAndDoesNotWrapPastTheXtAddressSpace()
    {
        byte[] writeHighRam = [0xB8, 0x00, 0x10, 0x8E, 0xD8, 0xC6, 0x06, 0x00, 0x00, 0x5A, 0xF4];
        PcEmulatorSession session = Session(program: writeHighRam);
        session.PowerCycle();
        _ = session.StepFrame();

        Assert.Equal(0x000F_FFFFu, session.MaximumDebugAddress);
        Assert.Equal(0x5A, session.ReadMemory(0x10000, 1)[0]);
        Assert.Equal(new byte[] { 0xF4, 0xFF }, session.ReadMemory(session.MaximumDebugAddress, 2));
    }

    [Fact]
    public void DebuggerMaximumAddressMatchesAtAnd386PhysicalWidths()
    {
        PcEmulatorSession session = Session(withBios: false);

        Assert.True(session.SelectProfile("pc5170-ega"));
        Assert.Equal(0x00FF_FFFFu, session.MaximumDebugAddress);
        Assert.True(session.SelectProfile("pc386-vga"));
        Assert.Equal(uint.MaxValue, session.MaximumDebugAddress);
    }

    [Fact]
    public void SaveState_ThenLoad_BringsTheScreenCyclesAndHaltBack()
    {
        PcEmulatorSession session = Session();
        session.PowerCycle();
        _ = session.StepFrame();
        Assert.StartsWith("H", session.ReadScreenText(), StringComparison.Ordinal);
        long cyclesAtSave = session.TotalCycles;
        byte[] state = session.SaveState();

        session.PowerCycle(); // cold start: RAM and screen are blank again
        Assert.False(session.ReadScreenText().StartsWith('H'));

        session.LoadState(state);

        Assert.StartsWith("H", session.ReadScreenText(), StringComparison.Ordinal);
        Assert.True(session.IsHalted);
        Assert.Equal(cyclesAtSave, session.TotalCycles);
    }

    [Fact]
    public void SaveState_WithEgaCard_RoundTrips()
    {
        PcEmulatorSession session = Session();
        Assert.True(session.SelectProfile("pc5160-ega"));

        byte[] state = session.SaveState();
        Assert.NotEmpty(state);
        session.LoadState(state);
    }

    [Fact]
    public void LoadState_OfGarbage_IsRejectedAsInvalidData()
    {
        PcEmulatorSession session = Session();

        Assert.Throws<InvalidDataException>(() => session.LoadState([1, 2, 3]));
    }

    [Fact]
    public void IsHalted_IsFalse_WhenCpuExecutesHltWithInterruptsEnabled()
    {
        // MOV AL, 0FFh / OUT 21h, AL / STI / HLT (PIC masked so no IRQ wakes the CPU during the frame)
        PcEmulatorSession session = Session(program: [0xB0, 0xFF, 0xE6, 0x21, 0xFB, 0xF4]);

        session.PowerCycle();
        _ = session.StepFrame();

        Assert.False(session.IsHalted);
    }

    [Fact]
    public void IsHalted_IsTrue_WhenCpuExecutesHltWithInterruptsDisabled()
    {
        // CLI / HLT
        PcEmulatorSession session = Session(program: [0xFA, 0xF4]);

        session.PowerCycle();
        _ = session.StepFrame();

        Assert.True(session.IsHalted);
    }
}
