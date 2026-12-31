using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Services;
using WpfApp4.Modules.Pc.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

/// <summary>T16 stage 2: the Generic PC 386 profile (80386 on the AT bus, Bochs legacy BIOS, VGA).</summary>
public sealed class Pc386SessionTests : IDisposable
{
    internal const string Profile = "pc386-vga";

    // MOV EAX,12345678h (66 B8 ...) / HLT: only an 80386 core keeps the whole EAX.
    private static readonly byte[] LoadEax = [0x66, 0xB8, 0x78, 0x56, 0x34, 0x12, 0xF4];

    // Clears startup BAT (AAh), enables KBC aux port (A8h -> 64h) and PS/2 mouse streaming (D4h -> 64h, F4h -> 60h),
    // consumes FAh, then polls port 64h bit 0 to read 3 packet bytes into 0000:0500..0502 and halts.
    private static readonly byte[] Ps2MouseReadPacket =
    [
        0x31, 0xC0,             // XOR AX, AX
        0x8E, 0xD8,             // MOV DS, AX
        0xE4, 0x60,             // IN AL, 60h (clear startup BAT AAh)
        0xB0, 0xA8, 0xE6, 0x64, // MOV AL, A8h; OUT 64h, AL
        0xB0, 0xD4, 0xE6, 0x64, // MOV AL, D4h; OUT 64h, AL
        0xB0, 0xF4, 0xE6, 0x60, // MOV AL, F4h; OUT 60h, AL
        0xE4, 0x60,             // IN AL, 60h (ACK FAh)
        0xBF, 0x00, 0x05,       // MOV DI, 0500h
        0xB9, 0x03, 0x00,       // MOV CX, 3
        0xE4, 0x64,             // wait_byte: IN AL, 64h
        0xA8, 0x01,             // TEST AL, 1
        0x74, 0xFA,             // JZ wait_byte
        0xE4, 0x60,             // IN AL, 60h
        0x88, 0x05,             // MOV [DI], AL
        0x47,                   // INC DI
        0xE2, 0xF3,             // LOOP wait_byte
        0xF4,                   // HLT
    ];

    private readonly string _folder = Directory.CreateTempSubdirectory("pc-386").FullName;
    private readonly List<PcEmulatorSession> _sessions = [];

    public void Dispose()
    {
        foreach (PcEmulatorSession session in _sessions)
        {
            session.Dispose();
        }

        Directory.Delete(_folder, recursive: true);
    }

    private PcEmulatorSession Session(bool withBios = true, byte[]? program = null)
    {
        string bios = Path.Combine(_folder, "bios.bin");
        byte[] image = new byte[0x10000];
        Array.Fill(image, (byte)0xF4);
        (program ?? LoadEax).CopyTo(image, 0xE000);
        new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(image, 0xFFF0); // JMP FAR F000:E000
        File.WriteAllBytes(bios, image);
        string vga = Path.Combine(_folder, "vga.bin");
        byte[] option = new byte[0x2000];
        option[0] = 0x55; option[1] = 0xAA; option[2] = 0x10;
        File.WriteAllBytes(vga, option);
        PcEmulatorSession session = new(name => name switch
        {
            PcEmulatorSession.Bios386File when withBios => bios,
            PcEmulatorSession.VgaOptionRomFile => vga,
            _ => null,
        }, cmosDirectory: Path.Combine(_folder, "cmos"));
        _sessions.Add(session);
        Assert.True(session.SelectProfile(Profile));
        return session;
    }

    [Fact]
    public void Profile_IsListed_AndDescribesThe386()
    {
        PcEmulatorSession session = Session(withBios: false);

        Assert.Contains(session.Profiles, p => p.Id == Profile);
        Assert.True(session.IsAt);
        Assert.True(session.Is386);
        Assert.Equal("Intel 80386", session.CpuArchitecture);
        Assert.Equal(20_000_000, session.ClockHz);
        Assert.Equal(PcEmulatorSession.Bios386File, session.BiosFileName);
        Assert.Equal(PcEmulatorSession.Rom386Folder, session.RomFolderName);
        Assert.False(session.HasBios);

        Assert.True(session.SelectProfile("pc5170-ega"));
        Assert.False(session.Is386);
        Assert.Equal("Intel 80286", session.CpuArchitecture);
    }

    [Theory]
    [InlineData("pc486sx-vga", "Intel 80486SX")]
    [InlineData("pc486dx-vga", "Intel 80486DX")]
    [InlineData("pc486dx2-vga", "Intel 80486DX2")]
    public void Configuration_ShouldReportTheSelected486Model(string profileId, string expectedArchitecture)
    {
        PcEmulatorSession session = Session(withBios: false);
        Assert.True(session.SetConfiguration(PcModuleConfigurations.FindBasic(profileId)!));

        Assert.Equal(expectedArchitecture, session.CpuArchitecture);
        Assert.True(session.IsAt);
        Assert.True(session.Is386);
        Assert.Equal(PcEmulatorSession.Bios386File, session.BiosFileName);
        Assert.Equal(PcEmulatorSession.Rom386Folder, session.RomFolderName);
        Assert.Equal("generic-pc-386", session.ImageFolderKey);
        Assert.True(session.HasCdRom);
    }

    [Fact]
    public void NoMachineStartsWithoutTheBios()
    {
        PcEmulatorSession session = Session(withBios: false);

        Assert.False(session.StepFrame());
        Assert.Equal(PcEmulatorSession.ErrorNoMachine, session.LastError);
        Assert.Null(session.ActiveConfiguration);
    }

    [Fact]
    public void Machine_RunsThe386Core_AndExposesItsThirtyTwoBitRegisters()
    {
        PcEmulatorSession session = Session();
        Assert.True(session.HasBios);

        session.StepFrame();

        Assert.NotNull(session.ActiveConfiguration);
        Assert.True(session.IsHalted);
        Assert.Equal(0x12345678u, session.ReadRegisters().Single(r => r.Name == "EAX").Value);
    }

    [Fact]
    public void SerialMouse_IsReachedByTheHostMouse_On386()
    {
        // The 386 once registered its mouse under another name than the session looked for, so the host mouse never arrived.
        PcEmulatorSession session = Session();
        Assert.False(session.MoveMouse(1, 1, false));

        Assert.True(session.SetCom1(true));
        Assert.True(session.SetSerialMouse(true));
        session.StepFrame();

        Assert.True(session.MoveMouse(3, -2, leftButton: true, rightButton: true));
    }

    [Fact]
    public void Ps2Mouse_ReceivesHostMotion_OnceGuestEnablesStreaming()
    {
        PcEmulatorSession session = Session(program: Ps2MouseReadPacket);
        FitPs2Mouse(session);
        Assert.True(session.HasPs2Mouse);
        Assert.True(session.HasMouse);

        session.StepFrame();
        Assert.False(session.IsHalted);

        Assert.True(session.MoveMouse(5, -3, leftButton: true, rightButton: false, middleButton: true));
        session.StepFrame();

        Assert.True(session.IsHalted);
        Assert.Equal([0x0D, 0x05, 0x03], session.ReadMemory(0x0500, 3));
    }

    [Fact]
    public void PcViewModel_HostMouseSync_DoesNotHomeSlam_AndMoveIsOneToOne()
    {
        PcEmulatorSession session = Session(program: Ps2MouseReadPacket);
        FitPs2Mouse(session);
        using PcViewModel vm = new(
            session,
            new Stubs.StubUserSettingsService(),
            new Stubs.StubLocalizationService(),
            profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));
        Assert.True(vm.HostMouseActive);
        Assert.True(vm.Start());

        vm.StepSingleFrame();
        vm.HostMouseSync(120, 80);
        vm.HostMouseMove(7, 5);
        vm.StepSingleFrame();

        Assert.True(session.IsHalted);
        // Header: 0x08 | signY (0x20) = 0x28; dx = 7; dy = -5 (0xFB). No -3000 corner slam, 1:1 X and Y.
        Assert.Equal([0x28, 0x07, 0xFB], session.ReadMemory(0x0500, 3));
    }

    private static void FitPs2Mouse(PcEmulatorSession session)
    {
        Assert.True(session.SetConfiguration(session.Configuration with
        {
            Components = [.. session.Configuration.Components, new PlacedComponent("ps2mouse")],
        }));
        session.Reset(); // a running machine keeps the devices it was built with
    }

    private static void FitCdRom(PcEmulatorSession session)
    {
        Assert.True(session.SetConfiguration(WithCdRom(session.Configuration)));
        session.Reset(); // a running machine keeps the drives it was built with
    }

    private static MachineConfiguration WithCdRom(MachineConfiguration configuration) => configuration with
    {
        Components = [.. configuration.Components.Select(item => item.ComponentId != CardIds.FdcHdcAt ? item : item with
        {
            Attachments = new Dictionary<string, PlacedAttachment>(item.Attachments!) { ["cd0"] = new(AttachmentIds.CdRomImage) },
        })],
    };

    private static void FitNe2000(PcEmulatorSession session, string attachment)
    {
        Assert.True(session.SetConfiguration(session.Configuration with
        {
            Components = [.. session.Configuration.Components, new PlacedComponent(CardIds.Ne2000, "slot4",
                Attachments: new Dictionary<string, PlacedAttachment> { ["lan"] = new(attachment) })],
        }));
        session.Reset(); // a running machine keeps the cards it was built with
        Assert.True(session.ConfigurationRefusal is null, string.Join(", ", session.ConfigurationRefusal?.Items ?? []));
    }

    [Fact]
    public void Network_IsAbsentFromTheBasicProfile()
    {
        PcEmulatorSession session = Session();

        Assert.False(session.HasNetwork);
        Assert.Null(session.DescribeNetwork());
    }

    [Fact]
    public void Network_Ne2000WithNetNone_IsBuiltAndReportedNotConnected()
    {
        PcEmulatorSession session = Session();
        FitNe2000(session, AttachmentIds.NetNone);

        Assert.True(session.HasNetwork);
        EmulatorNetwork network = session.DescribeNetwork()!;
        Assert.Equal(("ne2000", "net-none", "net-none", false, 0x300, 10), (network.Card, network.Backend, network.RequestedBackend, network.Connected, network.BasePort, network.Irq));
        Assert.Equal("52:54:00:12:34:56", network.MacAddress);
        Assert.Equal(0, network.TxFrames + network.RxFrames);
    }

    [Fact]
    public void Network_SlirpInTheConfiguration_IsStoredAndReportedButTheCardStaysOnNetNone()
    {
        PcEmulatorSession session = Session();
        FitNe2000(session, AttachmentIds.NetSlirp);

        EmulatorNetwork network = session.DescribeNetwork()!;
        Assert.Equal("net-none", network.Backend);
        Assert.Equal("net-slirp", network.RequestedBackend);
        Assert.False(network.Connected);
    }

    [Fact]
    public void Network_ConsentStartsOff_ConnectsOnlyWhileGiven_AndIsOffAgainAfterAReset()
    {
        PcEmulatorSession session = Session();
        FitNe2000(session, AttachmentIds.NetSlirp);

        Assert.True(session.CanAllowNetwork);
        Assert.False(session.NetworkConsent);
        Assert.False(session.DescribeNetwork()!.Consent);
        Assert.Null(session.DescribeNetwork()!.Host);

        session.NetworkConsent = true;
        EmulatorNetwork on = session.DescribeNetwork()!;
        Assert.Equal(("net-slirp", true, true), (on.Backend, on.Connected, on.Consent));
        Assert.NotNull(on.Host);
        Assert.Equal(0, on.Host!.TotalConnections);
        Assert.False(on.AllowLocalTargets);
        Assert.False(on.AllowPrivateTargets);

        session.NetworkConsent = false;
        Assert.Equal(("net-none", false), (session.DescribeNetwork()!.Backend, session.DescribeNetwork()!.Connected));

        session.NetworkConsent = true;
        session.Reset(); // a new build: the consent is not kept
        Assert.False(session.NetworkConsent);
        Assert.Equal("net-none", session.DescribeNetwork()!.Backend);
    }

    [Fact]
    public void Network_WithNetNone_HasNothingToAllow()
    {
        PcEmulatorSession session = Session();
        FitNe2000(session, AttachmentIds.NetNone);

        Assert.False(session.CanAllowNetwork);
        session.NetworkConsent = true;
        Assert.False(session.NetworkConsent);
        Assert.Equal("net-none", session.DescribeNetwork()!.Backend);
    }

    [Fact]
    public void Network_TwoCopiesOnTheHub_GetDifferentMacAddresses_AndEachAllowsForItself()
    {
        PcEmulatorSession first = Session();
        PcEmulatorSession second = Session();
        FitNe2000(first, AttachmentIds.NetHub);
        FitNe2000(second, AttachmentIds.NetHub);

        string macFirst = first.DescribeNetwork()!.MacAddress;
        string macSecond = second.DescribeNetwork()!.MacAddress;
        Assert.NotEqual(macFirst, macSecond);
        Assert.StartsWith("52:54:00:12:34:", macFirst);

        first.NetworkConsent = true;
        Assert.Equal("net-hub", first.DescribeNetwork()!.Backend);
        Assert.Equal("net-none", second.DescribeNetwork()!.Backend); // the other copy has not agreed
        Assert.Null(first.DescribeNetwork()!.Host); // the hub has no sockets and no host counters
    }

    private string Iso(string name = "disc.iso")
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, new byte[4 * 2048]);
        return path;
    }

    [Fact]
    public void CdRom_IsInTheBasicProfile()
    {
        PcEmulatorSession session = Session();

        Assert.True(session.HasCdRom);
        Assert.NotNull(session.DescribeCdRom());
    }

    [Fact]
    public void CdRom_IsRefusedWhenTheConfigurationHasNone()
    {
        PcEmulatorSession session = Session();
        Assert.True(session.SetConfiguration(session.Configuration with
        {
            Components = [.. session.Configuration.Components.Select(item => item.ComponentId != CardIds.FdcHdcAt ? item : item with
            {
                Attachments = item.Attachments!.Where(pair => pair.Key != "cd0").ToDictionary(pair => pair.Key, pair => pair.Value),
            })],
        }));
        session.Reset();

        Assert.False(session.HasCdRom);
        Assert.Null(session.DescribeCdRom());
        Assert.False(session.InsertCdRom(Iso()));
        Assert.Equal(PcEmulatorSession.ErrorNoCdRom, session.LastError);
    }

    [Fact]
    public void CdRom_InsertAndEject_ShowTheDiscAndTheMachineBuildsWithTheDrive()
    {
        PcEmulatorSession session = Session();
        FitCdRom(session);
        Assert.True(session.HasCdRom);
        Assert.Equal(new EmulatorCdRom(null, false, false, null), session.DescribeCdRom());

        Assert.True(session.InsertCdRom(Iso()));

        EmulatorCdRom disc = session.DescribeCdRom()!;
        Assert.Equal("disc.iso", disc.ImageName);
        Assert.True(disc.HasDisc);
        Assert.Contains("4 x 2048", disc.Description, StringComparison.Ordinal);
        Assert.Contains(((IMediaHolder)session).MediaInUse, use => use is { Slot: PcEmulatorSession.CdRomSlot, Writable: false });

        Assert.True(session.EjectCdRom());
        Assert.False(session.DescribeCdRom()!.HasDisc);
        Assert.DoesNotContain(((IMediaHolder)session).MediaInUse, use => use.Slot == PcEmulatorSession.CdRomSlot);
    }

    [Fact]
    public void CdRom_SameFileInTwoMachines_IsAllowedBecauseItIsReadOnly_AndAWritingDriveStillConflicts()
    {
        PcEmulatorSession first = Session();
        FitCdRom(first);
        PcEmulatorSession second = Session();
        FitCdRom(second);
        string iso = Iso();

        Assert.True(first.InsertCdRom(iso));
        Assert.True(second.InsertCdRom(iso));
        Assert.True(MediaLocks.IsTaken(first, "drive-a", iso, writable: true)); // a floppy drive that writes the same file is refused
    }

    [Fact]
    public void CdRom_RefusesAMissingFile_AndAFileTooShortForASector()
    {
        PcEmulatorSession session = Session();
        FitCdRom(session);

        Assert.False(session.InsertCdRom(Path.Combine(_folder, "none.iso")));
        Assert.Equal(PcEmulatorSession.ErrorCdFileMissing, session.LastError);
        string tiny = Path.Combine(_folder, "tiny.iso");
        File.WriteAllBytes(tiny, new byte[10]);
        Assert.False(session.InsertCdRom(tiny));
        Assert.False(session.DescribeCdRom()!.HasDisc);
    }

    [Fact]
    public void CdRom_SurvivesARebuildOfTheMachine()
    {
        PcEmulatorSession session = Session();
        FitCdRom(session);
        Assert.True(session.InsertCdRom(Iso()));

        session.StepFrame();
        session.Reset();

        Assert.True(session.DescribeCdRom()!.HasDisc);
    }

    [Fact]
    public void CdRom_FirstUseMountsTheFirstIsoOfTheImageFolder()
    {
        PcEmulatorSession session = Session();
        FitCdRom(session);
        _ = Iso("b.iso");
        _ = Iso("a.iso");

        Assert.True(session.MountDefaultCdRom(_folder));
        Assert.Equal("a.iso", session.DescribeCdRom()!.ImageName);
    }

    [Fact]
    public void SoundBlasterPreset_ProducesAudioSamples()
    {
        PcEmulatorSession session = Session();
        MachineConfiguration preset = PcPresets.All.Single(p => p.Id == "pc-386-vga-sb");
        Assert.True(session.SetConfiguration(preset));
        Assert.True(session.HasSoundBlaster);
        session.Reset();

        for (int i = 0; i < 12; i++)
        {
            _ = session.StepFrame();
        }

        short[] buffer = new short[882];
        int read = session.ReadAudioSamples(buffer);
        Assert.True(read > 0, $"Expected > 0 samples from 386 Sound Blaster, got {read}");
    }

    [Fact]
    public void Win311Preset_UsesVirtualAbsoluteMouse_AndServesSerialCableOnCom1()
    {
        // Wait for CTS on COM1 (3FEh bit 4), configure 8N1 (03h -> 3FBh), transmit 'Z' (3F8h), then HLT.
        // CTS goes active after frame 1 when ServeSerialUnsafe attaches the loopback device to COM1.
        byte[] transmitCom1 =
        [
            0xBA, 0xFE, 0x03, // MOV DX, 03FEh (MSR)
            0xEC,             // wait_cts: IN AL, DX
            0xA8, 0x10,       // TEST AL, 10h
            0x74, 0xFB,       // JZ wait_cts
            0xBA, 0xFB, 0x03, // MOV DX, 03FBh (LCR)
            0xB0, 0x03,       // MOV AL, 03h (8N1)
            0xEE,             // OUT DX, AL
            0xBA, 0xF8, 0x03, // MOV DX, 03F8h (THR)
            0xB0, (byte)'Z',  // MOV AL, 'Z'
            0xEE,             // OUT DX, AL
            0xF4,             // HLT
        ];
        PcEmulatorSession session = Session(program: transmitCom1);
        LoopbackPeripheral loopback = new();
        using PcViewModel vm = new(
            session,
            new Stubs.StubUserSettingsService(),
            new Stubs.StubLocalizationService(),
            serialDevices: [new LoopbackFactory(loopback)],
            profileMedia: new PcProfileMediaStore(Path.Combine(_folder, "pc-profile-media.json")));

        MachineConfiguration win311 = PcPresets.All.Single(p => p.Id == "pc-386-win311");
        Assert.True(session.SetConfiguration(win311));
        session.Reset();
        vm.ActiveSideTabIndex = 2;

        Assert.True(session.HasCom1);
        Assert.True(session.HasCom2);
        Assert.False(session.HasSerialMouse);
        Assert.True(session.HasVirtMouse);
        Assert.True(session.HasSerialCable);
        Assert.True(vm.HasCom1);
        Assert.True(vm.HasCom2);
        Assert.True(vm.HasAnyCom);
        Assert.False(vm.HasSerialMouse);
        Assert.True(vm.HasVirtMouse);
        Assert.True(vm.HasSerialCable);
        Assert.False(vm.IsSerialCableBlockedByMouse);
        Assert.False(vm.IsSerialCableOnCom2WithMouse);
        Assert.True(vm.Serial.IsSerialAvailable);

        Assert.True(vm.Serial.AttachSerialDevice("loopback"));
        Assert.True(vm.Serial.ConfigureSerial(9600, "8N1", rtsCts: false));
        _ = session.StepFrame(); // frame 1: ServeSerialUnsafe hooks FarReceived and raises CTS on COM1
        _ = session.StepFrame(); // frame 2: guest sees CTS, transmits 'Z' on COM1, and halts
        Assert.True(session.IsHalted);
        Assert.Equal([(byte)'Z'], loopback.Received);
        Assert.True(session.SetAbsoluteMouse(32768, 16384, leftButton: true));
    }

    private sealed class LoopbackPeripheral : ISerialPeripheral
    {
        private readonly Queue<byte> _echo = new();
        public List<byte> Received { get; } = [];
        public string Status => "loopback";
        public void Receive(byte value)
        {
            Received.Add(value);
            _echo.Enqueue(value);
        }

        public bool TryRead(out byte value)
        {
            if (_echo.Count > 0)
            {
                value = _echo.Dequeue();
                return true;
            }

            value = 0;
            return false;
        }

        public void Dispose() { }
    }

    private sealed class LoopbackFactory(LoopbackPeripheral peripheral) : ISerialPeripheralFactory
    {
        public string Id => "loopback";
        public string NameKey => "Loopback";
        public ISerialPeripheral Create() => peripheral;
    }
}
