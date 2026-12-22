using System.Globalization;
using System.IO;
using Microsoft.Extensions.Configuration;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Emu.Cpu.M6809;
using WpfApp4.Emu.Machines.Pet;
using WpfApp4.Emu.Machines.Pet.Ieee;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pet.Services;

/// <summary>
/// The PET in the shared Commodore host: ROMs from the ignored <c>roms/pet</c> folder, five models, IEEE-488 drive 8,
/// the first Datasette and the CB2 speaker. No cartridge slot and no control ports. The SuperPET adds two profiles, one
/// for each position of its processor switch, with the Waterloo ROMs from the ignored <c>roms/superpet</c> folder.
/// </summary>
public sealed class PetEmulatorSession : CbmEmulatorSession
{
    private PetIeeePrinter? _ieeePrinter;
    public const string DefaultProfileId = PetModelKeys.Pet4032;
    public const string SuperPet6809ProfileId = "superpet-6809";
    public const string SuperPet6502ProfileId = "superpet-6502";
    public const string WaterlooRomFile = "superpet-waterloo-6809.rom";
    public const string SuperPetCharacterFile = "characters.901640-01.bin";

    public PetEmulatorSession()
        : this(file => FindLocalRom("pet", file) ?? FindLocalRom("superpet", file))
    {
    }

    public PetEmulatorSession(IConfiguration configuration)
        : this(ConfiguredRomPaths.CreateFinder(configuration,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [WaterlooRomFile] = "SuperPetWaterlooRomPath" },
            file => FindLocalRom("pet", file) ?? FindLocalRom("superpet", file), "pet", "superpet"))
    {
    }

    /// <param name="findRom">Maps a ROM file name to its path, or null when the user does not have it.</param>
    public PetEmulatorSession(Func<string, string?> findRom)
        : base(findRom, PrinterTransport.Ieee488) => Start(DefaultProfileId);

    // The SuperPET adds an ACIA 6551; the plain PET models have no RS-232.
    public override bool HasSerialPort => IsSuperPet;

    public override bool SupportsIeeePrinter => true;

    protected override void AttachPrinterDeviceUnsafe(PrinterProfile profile, PrintCapture capture)
    {
        if (Built?.Devices.TryGetValue("ieee", out IDevice? device) != true || device is not PetIeeeBus ieee) return;
        _ieeePrinter = new PetIeeePrinter(capture);
        ieee.AttachDevice(_ieeePrinter);
    }

    protected override void DetachPrinterDeviceUnsafe()
    {
        if (_ieeePrinter is not null && Built?.Devices.TryGetValue("ieee", out IDevice? device) == true && device is PetIeeeBus ieee)
            ieee.DetachDevice(_ieeePrinter);
        _ieeePrinter = null;
    }

    public override int JoystickPortCount => 0;

    public override int FrameWidth => PetBus.CanvasWidth;

    public override int FrameHeight => PetBus.CanvasHeight;

    public override int FramesPerSecond => Model.RefreshHz;

    public override int ClockHz => Model.ClockHz;

    public override IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
        [.. PetModel.All.Select(model => new EmulatorProfileInfo(
            model.Key, $"{model.DisplayName} · {model.RamKb} KB · {model.Columns}×{PetModel.Rows}")),
        new(SuperPet6809ProfileId, "SuperPET SP9000 · 6809 · Waterloo"),
        new(SuperPet6502ProfileId, "SuperPET SP9000 · 6502 · BASIC 4")];

    /// <summary>True when the selected profile is one of the two SuperPET ones.</summary>
    public bool IsSuperPet => IsSuperPetProfile(SelectedProfileId);

    /// <summary>True while the SuperPET runs its 6809; programs can switch processors at any time.</summary>
    public bool Is6809Active
    {
        get
        {
            lock (Sync)
            {
                return Built?.Machine.Bus is SuperPetBus { Is6809Active: true };
            }
        }
    }

    public override string CpuArchitecture => Is6809Active ? "Motorola 6809" : base.CpuArchitecture;

    public override string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) =>
        registers.Any(register => register.Name == "DP")
            ? string.Join("  ", registers.Select(r => $"{r.Name}={r.Value.ToString(r.BitWidth > 8 ? "X4" : "X2", CultureInfo.InvariantCulture)}"))
            : null;

    public override IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (Sync)
        {
            return Is6809Active && Built?.Machine.Cpu is IDebuggableCpu cpu
                ? [.. cpu.Registers.Select(r => new CpuRegisterSnapshot(r.Name, (uint)r.Value, r.Bits))]
                : base.ReadRegisters();
        }
    }

    public override string DisassembleAt(uint address, int instructionCount)
    {
        lock (Sync)
        {
            return Built?.Machine.Bus is SuperPetBus { Is6809Active: true } board
                ? Disassembler6809.Disassemble(
                    (ushort)address, instructionCount, board.Peek, (ushort)Built.Machine.Cpu.ProgramCounter, GetBreakpoints().Select(static address => (ushort)address).ToHashSet())
                : base.DisassembleAt(address, instructionCount);
        }
    }

    /// <summary>True while microAPL runs: typed and shown characters are APL ones.</summary>
    public bool IsAplActive
    {
        get
        {
            lock (Sync)
            {
                return Built?.Machine.Bus is SuperPetBus { IsAplActive: true };
            }
        }
    }

    // Control characters keep their meaning; everything printable, arrows included, is an APL symbol or letter.
    protected override char Translate(char c) => c >= ' ' && IsAplActive ? AplCharacterSet.ToCode(c) : c;

    /// <summary>Waterloo writes ASCII into screen memory (APL has its own set), the PET modes write screen codes.</summary>
    protected override char ScreenCharacter(byte cell) =>
        Built?.Machine.Bus is not SuperPetBus { Is6809Active: true } board ? base.ScreenCharacter(cell)
        : board.IsAplActive ? AplCharacterSet.ToCharacter(cell)
        : (cell & 0x7F) is >= 32 and < 127 ? (char)(cell & 0x7F) : ' ';

    protected override IReadOnlyList<string> DiskExtensions => [".d64", ".d80", ".prg"];

    private PetModel Model => ModelOf(SelectedProfileId);

    public override IReadOnlyList<string> MissingRoms(string profileId)
    {
        PetModel model = ModelOf(profileId);
        var configuration = PetConfigurations.ForProfile(profileId);
        return new PetRomCatalog(this, model).Check(configuration.BoardKey, configuration.Parameter("romSet")!)!.Missing;
    }

    protected override BuiltMachine? Build(string profileId, int hardware)
    {
        PetModel model = ModelOf(profileId);
        var configuration = PetConfigurations.ForProfile(profileId);
        var catalog = new PetRomCatalog(this, model);
        if (!new ConfigurationValidator(PetConfigurations.Catalog).ValidateForStart(configuration, catalog).IsValid)
            return null;
        var spec = PetConfigurations.RomSet(configuration);
        if (ReadRole(spec, "basic", model.BasicSize) is not { } basic
            || ReadRole(spec, "editor", PetRomSet.EditorSize) is not { } editor
            || ReadRole(spec, "kernal", PetRomSet.KernalSize) is not { } kernal)
        {
            return null;
        }

        if (!IsSuperPetProfile(profileId))
        {
            return ReadRole(spec, "characters", PetRomSet.CharactersSize) is { } characters
                ? PetMachine.Create(model, new PetRomSet(basic, editor, kernal, characters))
                : null;
        }

        // The first half of the SuperPET generator is the 8032 one; the second holds ASCII and APL.
        return ReadRole(spec, "waterloo", SuperPetRomSet.WaterlooRomSize) is { } waterloo
            && ReadRole(spec, "characters", SuperPetRomSet.CharacterGeneratorSize) is { } generator
                ? SuperPetMachine.Create(
                    new SuperPetRomSet(new PetRomSet(basic, editor, kernal, generator.AsMemory(0, PetRomSet.CharactersSize)), waterloo, generator),
                    start6809: configuration.Parameter("startupCpu") == "6809")
                : null;
    }

    protected override byte Peek(BuiltMachine built, ushort address) =>
        built.Machine.Bus is SuperPetBus board ? board.Peek(address) : ((PetBus)built.Machine.Bus).Peek(address);

    private static bool IsSuperPetProfile(string profileId) => profileId is SuperPet6809ProfileId or SuperPet6502ProfileId;

    // The SuperPET is built on the 8032 board.
    private static PetModel ModelOf(string profileId) =>
        IsSuperPetProfile(profileId) ? PetModel.Pet8032 : PetModel.For(profileId) ?? throw new ArgumentException("Unknown PET profile.", nameof(profileId));

    private byte[]? ReadRole(RomSetSpec spec, string role, int size) => spec.Files.Single(file => file.Role == role).Paths
        .Select(path => ReadRom(Path.GetFileName(path), size)).FirstOrDefault(data => data is not null);

    private sealed class PetRomCatalog(PetEmulatorSession session, PetModel model) : IRomSetCatalog
    {
        public IReadOnlyList<RomSetStatus> Status(string boardKey) => PetConfigurations.Catalog.Board(boardKey)?.RomSetList
            .Select(CheckSet).ToArray() ?? [];

        public RomSetStatus? Check(string boardKey, string romSetId) => PetConfigurations.Catalog.Board(boardKey)?.RomSetList
            .FirstOrDefault(set => set.Id == romSetId) is { } spec ? CheckSet(spec) : null;

        private RomSetStatus CheckSet(RomSetSpec spec)
        {
            int Size(string role) => role switch
            {
                "basic" => model.BasicSize,
                "editor" => PetRomSet.EditorSize,
                "kernal" => PetRomSet.KernalSize,
                "characters" => spec.Id == "waterloo" ? SuperPetRomSet.CharacterGeneratorSize : PetRomSet.CharactersSize,
                "waterloo" => SuperPetRomSet.WaterlooRomSize,
                _ => throw new InvalidOperationException("Unknown PET ROM role.")
            };
            var missing = spec.Files.Where(file => session.ReadRole(spec, file.Role, Size(file.Role)) is null)
                .Select(file => Path.GetFileName(file.Paths[0])!).ToArray();
            return new(spec, missing.Length == 0, missing);
        }
    }
}
