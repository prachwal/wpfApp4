using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using System.IO;
using Microsoft.Extensions.Configuration;
using WpfApp4.Emu.Devices.Vic6560;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Vic20.Services;

/// <summary>
/// The VIC-20 in the shared Commodore host: ROMs from the ignored <c>roms/vic20</c> folder, PAL/NTSC, RAM blocks,
/// cartridges, one joystick port, VIC-I sound and the RESTORE key.
/// </summary>
public sealed class Vic20EmulatorSession : CbmEmulatorSession
{
    public const string PalProfileId = "pal";
    public const string NtscProfileId = "ntsc";
    public const string BasicRomFile = "vic20-basic.901486-01.bin";
    public const string PalKernalRomFile = "vic20-kernal.901486-07.bin";
    public const string NtscKernalRomFile = "vic20-kernal.901486-06.bin";
    public const string CharacterRomFile = "vic20-characters.901460-03.bin";
    private const int AllRamBlocks = 15;

    private int _restoreFrames;

    public Vic20EmulatorSession()
        : this(file => FindLocalRom("vic20", file))
    {
    }

    public Vic20EmulatorSession(IConfiguration configuration)
        : this(ConfiguredRomPaths.CreateFinder(configuration, new Dictionary<string, string>(), file => FindLocalRom("vic20", file), "vic20"))
    {
    }

    /// <param name="findRom">Maps a ROM file name to its path, or null when the user does not have it.</param>
    public Vic20EmulatorSession(Func<string, string?> findRom)
        : base(findRom) =>
        Start(MissingRoms(PalProfileId).Count == 0 || MissingRoms(NtscProfileId).Count > 0 ? PalProfileId : NtscProfileId);

    public override bool HasSerialPort => true;

    public override bool SupportsIecPrinter => true;

    public override int JoystickPortCount => 1;

    public override int FrameWidth => Vic20Bus.CanvasWidth;

    public override int FrameHeight => Vic20Bus.CanvasHeight;

    public override int FramesPerSecond => IsNtsc ? 60 : 50;

    public override int ClockHz => IsNtsc ? Vic20Machine.NtscClockHz : Vic20Machine.PalClockHz;

    public override IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
    [
        new(PalProfileId, "VIC-20 PAL (6561)"),
        new(NtscProfileId, "VIC-20 NTSC (6560)"),
    ];

    /// <summary>Fitted RAM expansion blocks; the unexpanded machine has none.</summary>
    public Vic20RamBlocks RamBlocks => (Vic20RamBlocks)Hardware;

    private bool IsNtsc => SelectedProfileId == NtscProfileId;

    public override IReadOnlyList<string> MissingRoms(string profileId)
    {
        var spec = Vic20Configurations.RomSetFor(Vic20Configurations.For(profileId, 0));
        return [.. spec.Files.Where(file => ReadRom(Path.GetFileName(file.Paths[0]), Size(file.Role)) is null)
            .Select(file => Path.GetFileName(file.Paths[0]))];
    }

    private static int Size(string role) => role switch
    {
        "basic" => Vic20RomSet.BasicSize, "kernal" => Vic20RomSet.KernalSize,
        "characters" => Vic20RomSet.ChargenSize, _ => throw new ArgumentOutOfRangeException(nameof(role))
    };

    /// <summary>Fits another set of RAM blocks and power cycles.</summary>
    public bool SetRamBlocks(Vic20RamBlocks blocks) => Fit((int)blocks);

    /// <summary>Inserts a <c>.crt</c>, <c>.prg</c> or raw 4/8 KB <c>.bin</c>/<c>.a0</c> cartridge and resets the machine.</summary>
    public void InsertCartridge(string path)
    {
        CheckMedia(path, ".crt", ".prg", ".bin", ".a0");
        IVic20Cartridge cartridge = Vic20CartridgeLoader.Load(path);
        MountCartridge($"{cartridge.Name} • {cartridge.Description}", built => ((Vic20Bus)built.Machine.Bus).Insert(cartridge));
    }

    /// <summary>Presses the RESTORE key (wired to NMI through VIA1 CA1, not part of the keyboard matrix).</summary>
    public void PressRestore()
    {
        lock (Sync)
        {
            if (Built?.Devices["keyboard"] is Vic20Keyboard keyboard)
            {
                keyboard.SetRestore(true);
                _restoreFrames = 3;
            }
        }
    }

    protected override bool IsValidHardware(int hardware) => hardware is >= 0 and <= AllRamBlocks;

    protected override byte Peek(BuiltMachine built, ushort address) => ((Vic20Bus)built.Machine.Bus).Peek(address);

    protected override void UnmountCartridge(BuiltMachine built) => ((Vic20Bus)built.Machine.Bus).Eject();

    protected override void OnFrameStarting(BuiltMachine built)
    {
        if (_restoreFrames > 0 && --_restoreFrames == 0)
        {
            ((Vic20Keyboard)built.Devices["keyboard"]).SetRestore(false);
        }
    }

    protected override void OnMachineBuilt() => _restoreFrames = 0;

    protected override BuiltMachine? Build(string profileId, int hardware)
    {
        var configuration = Vic20Configurations.For(profileId, hardware);
        if (!new ConfigurationValidator(Vic20Configurations.Catalog).Validate(configuration).IsValid) return null;
        var spec = Vic20Configurations.RomSetFor(configuration);
        byte[]? Read(string role) => ReadRom(Path.GetFileName(spec.Files.Single(file => file.Role == role).Paths[0]), Size(role));
        byte[]? basic = Read("basic");
        byte[]? kernal = Read("kernal");
        byte[]? characters = Read("characters");
        if (basic is null || kernal is null || characters is null)
        {
            return null;
        }

        try
        {
            return Vic20Machine.Create(new Vic20RomSet(basic, kernal, characters),
                configuration.Parameter("romSet") == NtscProfileId ? Vic6560Standard.Ntsc : Vic6560Standard.Pal,
                ramBlocks: Vic20Configurations.RamBlocksFor(configuration));
        }
        catch (ArgumentException)
        {
            // A file with the right size that is not this KERNAL has no keyboard tables.
            return null;
        }
    }
}
