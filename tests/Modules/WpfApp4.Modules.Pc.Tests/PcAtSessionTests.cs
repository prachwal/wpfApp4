using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;
using static WpfApp4.Modules.Pc.Tests.Stubs;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>The IBM PC/AT 5170 profile: its 64 KiB BIOS, the 8042 keyboard, the floppies and the WD1003 hard disk.</summary>
public sealed class PcAtSessionTests : IDisposable
{
    internal const string AtProfile = "ibm-pc-at-5170-ega";
    private const int AtClockHz = 6_000_000;

    // Polls the 8042 status (64h, bit 0), reads the scan code (60h) and stores it at 0500h, forever.
    private static readonly byte[] ReadKeyboard = [0xE4, 0x64, 0xA8, 0x01, 0x74, 0xFA, 0xE4, 0x60, 0xA2, 0x00, 0x05, 0xEB, 0xF3];

    private readonly string _folder = Directory.CreateTempSubdirectory("pc-at").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A session on the AT profile whose BIOS is <paramref name="program"/> (or no BIOS when <paramref name="withBios"/> is false).</summary>
    private PcEmulatorSession AtSession(byte[] program, bool withBios = true)
    {
        string bios = Path.Combine(_folder, $"at-{Guid.NewGuid():N}.rom");
        File.WriteAllBytes(bios, AtBios(program));
        PcEmulatorSession session = new(name => withBios && name == PcEmulatorSession.AtBiosFile ? bios : null);
        _sessions.Add(session);
        Assert.True(session.SelectProfile(AtProfile));
        return session;
    }

    /// <summary>64 KiB BIOS: the program at F000:E000 and the reset jump at FFFF0h.</summary>
    private static byte[] AtBios(byte[] program)
    {
        byte[] bios = new byte[0x10000];
        Array.Fill(bios, (byte)0xF4);
        program.CopyTo(bios, 0xE000);
        byte[] resetVector = [0xEA, 0x00, 0xE0, 0x00, 0xF0]; // JMP FAR F000:E000
        resetVector.CopyTo(bios, 0xFFF0);
        return bios;
    }

    private string NewFile(string name, int length)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, new byte[length]);
        return path;
    }

    [Fact]
    public void Profiles_IncludeTheAtWithItsEgaCard()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard, withBios: false);

        Assert.Contains(session.Profiles, p => p.Id == AtProfile);
        Assert.Equal(AtProfile, session.SelectedProfileId);
        Assert.True(session.IsAt);
        Assert.False(session.IsMonochrome);
        Assert.Equal(AtClockHz, session.ClockHz);
        Assert.Equal("Intel 80286", session.CpuArchitecture);

        Assert.True(session.SelectProfile("ibm-pc-5150-cga"));
        Assert.False(session.IsAt);
        Assert.Equal(4_772_727, session.ClockHz);
    }

    [Fact]
    public void Bios_IsTheSixtyFourKibImage_AndNoMachineStartsWithout()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard, withBios: false);

        Assert.False(session.HasBios);
        Assert.Equal($"{PcEmulatorSession.AtRomFolder}/{PcEmulatorSession.AtBiosFile}", session.BiosLocation);
        Assert.False(session.StepFrame());
    }

    [Fact]
    public void Bios_OfTheXtSize_IsNotAcceptedForTheAt()
    {
        string bios = NewFile("xt-sized.rom", 0x2000);
        PcEmulatorSession session = new(name => name == PcEmulatorSession.AtBiosFile ? bios : null);
        _sessions.Add(session);
        Assert.True(session.SelectProfile(AtProfile));

        Assert.False(session.HasBios);
    }

    [Fact]
    public void Keyboard_F1_ReachesPort60hThroughTheController()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);
        session.PowerCycle();
        for (int i = 0; i < 4; i++) _ = session.StepFrame();

        Assert.True(session.SetKey(0x3B, down: true)); // F1 in set 1; the AT sends set 2 (05h)
        for (int i = 0; i < 4; i++) _ = session.StepFrame();

        Assert.Equal(0x05, session.ReadMemory(0x0500, 1)[0]);
    }

    [Fact]
    public void TypeText_IsAcceptedByTheAtKeyboard()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);

        Assert.True(session.TypeText("DIR"));
    }

    [Fact]
    public void Floppies_TakeA12MbAndA144MbImage()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);
        session.PowerCycle();
        string small = NewFile("boot12.img", 1_228_800);
        string large = NewFile("boot144.img", 1_474_560);

        Assert.True(session.InsertDisk(small, 0));
        Assert.True(session.InsertDisk(large, 1));
        Assert.Equal(Path.GetFullPath(small), session.FloppyPath(0));
        Assert.Equal(Path.GetFullPath(large), session.FloppyPath(1));
        Assert.True(session.EjectDisk(1));
        Assert.Null(session.FloppyPath(1));
    }

    [Fact]
    public void HardDisk_IsOnTheBoard_WithoutAnyCard()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);
        session.PowerCycle();
        string image = NewFile("at-dos.img", 2064384); // 4 cylinders of 16 heads x 63 sectors

        Assert.False(session.HasXtIde);
        Assert.True(session.InsertHardDisk(image, writable: true));
        EmulatorHardDisk? disk = session.DescribeHardDisk();
        Assert.NotNull(disk);
        Assert.Equal("at-dos.img", disk.ImageName);
        Assert.Contains(((IMediaHolder)session).MediaInUse, use => use.Slot == PcEmulatorSession.HardDiskSlot);
    }

    [Fact]
    public void SaveState_IsRefusedWithNotSupported_UntilTheAtHasAStateFormat()
    {
        PcEmulatorSession session = AtSession(ReadKeyboard);
        session.PowerCycle();

        Assert.Throws<NotSupportedException>(() => session.SaveState());
    }

    [Fact]
    public void ViewModel_OffersTheAtOnlyItsOwnParts()
    {
        PcEmulatorSession session = new(_ => null);
        _sessions.Add(session);
        using PcViewModel vm = new(session, new StubUserSettingsService(), new StubLocalizationService());
        Assert.True(vm.SelectProfile(AtProfile));
        Assert.True(vm.IsAt);

        Assert.False(vm.Expansions.Single(e => e.Id == "hdc").IsAvailable);
        Assert.False(vm.Expansions.Single(e => e.Id == "com1").IsAvailable);
        Assert.False(vm.SetExpansionAttached("com1", true));
        Assert.True(vm.Expansions.Single(e => e.Id == "drive-a-write").IsAvailable);
        Assert.True(vm.Expansions.Single(e => e.Id == "adlib").IsAvailable);
    }
}
