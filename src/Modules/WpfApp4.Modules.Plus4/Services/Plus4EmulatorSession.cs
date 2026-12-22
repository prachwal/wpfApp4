using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using System.IO;
using Microsoft.Extensions.Configuration;
using WpfApp4.Emu.Machines.Plus4;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Plus4.Services;

/// <summary>
/// The Plus/4, C16 and C116 in the shared Commodore host: ROMs from the ignored <c>roms/plus4</c> folder, PAL/NTSC,
/// the optional 3-plus-1 ROMs, cartridges, two joystick ports and TED sound.
/// </summary>
public sealed class Plus4EmulatorSession : CbmEmulatorSession
{
    public const string DefaultProfileId = "plus4-pal";
    public const string BasicRomFile = "plus4-basic.318006-01.bin";
    public const string PalKernalRomFile = "plus4-kernal.318005-05.bin";
    public const string NtscKernalRomFile = "plus4-kernal.318004-05.bin";
    public const string FunctionLowRomFile = "plus4-3plus1-lo.317053-01.bin";
    public const string FunctionHighRomFile = "plus4-3plus1-hi.317054-01.bin";

    public Plus4EmulatorSession()
        : this(file => FindLocalRom("plus4", file))
    {
    }

    public Plus4EmulatorSession(IConfiguration configuration)
        : this(ConfiguredRomPaths.CreateFinder(configuration, new Dictionary<string, string>(), file => FindLocalRom("plus4", file), "plus4"))
    {
    }

    /// <param name="findRom">Maps a ROM file name to its path, or null when the user does not have it.</param>
    public Plus4EmulatorSession(Func<string, string?> findRom)
        : base(findRom) => Start(DefaultProfileId);

    // Only the Plus/4 has the 6551; the C16 and C116 have no serial port.
    public override bool HasSerialPort => SelectedProfileId.StartsWith("plus4", StringComparison.Ordinal);

    public override bool SupportsIecPrinter => true;

    public override int JoystickPortCount => 2;

    public override int FrameWidth => Ted7360.CanvasWidth;

    public override int FrameHeight => Ted7360.CanvasHeight;

    public override int FramesPerSecond => IsNtscProfile(SelectedProfileId) ? 60 : 50;

    public override int ClockHz => IsNtscProfile(SelectedProfileId) ? Plus4Machine.NtscClockHz : Plus4Machine.PalClockHz;

    public override IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
    [
        new(DefaultProfileId, "Plus/4 · 64 KB · PAL"),
        new("plus4-ntsc", "Plus/4 · 64 KB · NTSC"),
        new("c16-pal", "C16 · 16 KB · PAL"),
        new("c16-ntsc", "C16 · 16 KB · NTSC"),
        new("c116-pal", "C116 · 16 KB · PAL"),
    ];

    /// <summary>True when the built-in 3-plus-1 programs are mapped (Plus/4 with both function ROMs).</summary>
    public bool HasFunctionRoms { get; private set; }

    public override IReadOnlyList<string> MissingRoms(string profileId)
    {
        var spec = Plus4Configurations.RomSetFor(Plus4Configurations.For(profileId));
        return [.. spec.Files.Select(file => Path.GetFileName(file.Paths[0]))
            .Where(file => ReadRom(file, Plus4RomSet.RomSize) is null)];
    }

    /// <summary>
    /// Inserts a <c>.crt</c> or a raw 8-64 KB image, or one to four window files (<c>.c1l .c1h .c2l .c2h</c>), and resets the machine.
    /// </summary>
    public void InsertCartridge(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        foreach (string path in paths)
        {
            CheckMedia(path, ".crt", ".bin", ".rom", ".c1l", ".c1h", ".c2l", ".c2h");
        }

        Plus4Cartridge cartridge = Plus4Cartridge.Load(paths);
        MountCartridge($"{cartridge.Name} • {cartridge.SizeKb} KB", built => ((Plus4Bus)built.Machine.Bus).Insert(cartridge));
    }

    protected override byte Peek(BuiltMachine built, ushort address) => ((Plus4Bus)built.Machine.Bus).Peek(address);

    protected override void UnmountCartridge(BuiltMachine built) => ((Plus4Bus)built.Machine.Bus).Eject();

    protected override void OnMachineBuilt() =>
        HasFunctionRoms = Built is not null && HasBuiltInPrograms(SelectedProfileId) && ReadFunctionRoms() is not null;

    protected override BuiltMachine? Build(string profileId, int hardware)
    {
        var configuration = Plus4Configurations.For(profileId);
        if (!new ConfigurationValidator(Plus4Configurations.Catalog).Validate(configuration).IsValid) return null;
        var spec = Plus4Configurations.RomSetFor(configuration);
        byte[]? Read(string role) => ReadRom(Path.GetFileName(spec.Files.Single(file => file.Role == role).Paths[0]), Plus4RomSet.RomSize);
        byte[]? basic = Read("basic");
        byte[]? kernal = Read("kernal");
        if (basic is null || kernal is null)
        {
            return null;
        }

        // The 3-plus-1 programs are optional: BASIC works without them.
        (byte[] Low, byte[] High)? functions = HasBuiltInPrograms(profileId) ? ReadFunctionRoms() : null;
        try
        {
            return Plus4Machine.Create(new Plus4RomSet(basic, kernal, functions?.Low, functions?.High),
                pal: configuration.Parameter("romSet") == "pal", ramKb: (int)configuration.NumberParameter(MachineConfiguration.RamParameter)!.Value);
        }
        catch (ArgumentException)
        {
            // A file with the right size that is not this KERNAL has no keyboard tables.
            return null;
        }
    }

    private static bool IsNtscProfile(string profileId) => profileId.EndsWith("-ntsc", StringComparison.Ordinal);

    // Only the Plus/4 has 64 KB and the 3-plus-1 ROMs.
    private static bool HasBuiltInPrograms(string profileId) => profileId.StartsWith("plus4", StringComparison.Ordinal);

    private (byte[] Low, byte[] High)? ReadFunctionRoms() =>
        ReadRom(FunctionLowRomFile, Plus4RomSet.RomSize) is { } low && ReadRom(FunctionHighRomFile, Plus4RomSet.RomSize) is { } high
            ? (low, high)
            : null;
}
