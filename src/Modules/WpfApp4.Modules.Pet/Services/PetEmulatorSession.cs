using System.Globalization;
using System.Text;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Emu.Machines.Pet;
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
    public const string DefaultProfileId = PetModelKeys.Pet4032;
    public const string SuperPet6809ProfileId = "superpet-6809";
    public const string SuperPet6502ProfileId = "superpet-6502";
    public const string WaterlooRomFile = "superpet-waterloo-6809.rom";
    public const string SuperPetCharacterFile = "characters.901640-01.bin";

    public PetEmulatorSession()
        : this(file => FindLocalRom("pet", file) ?? FindLocalRom("superpet", file))
    {
    }

    /// <param name="findRom">Maps a ROM file name to its path, or null when the user does not have it.</param>
    public PetEmulatorSession(Func<string, string?> findRom)
        : base(findRom) => Start(DefaultProfileId);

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

    /// <summary>There is no 6809 disassembler, so in that mode the listing shows the bytes at the address.</summary>
    public override string DisassembleAt(ushort address, int instructionCount)
    {
        if (!Is6809Active)
        {
            return base.DisassembleAt(address, instructionCount);
        }

        StringBuilder text = new();
        byte[] bytes = ReadMemory(address, Math.Max(0, instructionCount) * 4);
        for (int offset = 0; offset < bytes.Length; offset += 4)
        {
            _ = text.AppendLine(CultureInfo.InvariantCulture,
                $"{(ushort)(address + offset):X4}  {string.Join(' ', bytes.Skip(offset).Take(4).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)))}");
        }

        return text.ToString();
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
        List<string> missing = [.. SystemRoms(model).Where(rom => ReadRom(rom.File, rom.Length) is null).Select(rom => rom.File)];
        if (IsSuperPetProfile(profileId))
        {
            if (ReadRom(WaterlooRomFile, SuperPetRomSet.WaterlooRomSize) is null)
            {
                missing.Add(WaterlooRomFile);
            }

            if (ReadRom(SuperPetCharacterFile, SuperPetRomSet.CharacterGeneratorSize) is null)
            {
                missing.Add(SuperPetCharacterFile);
            }
        }
        else if (ReadCharacters(model) is null)
        {
            missing.Add(PetRomFiles.Characters(model)[0]);
        }

        return missing;
    }

    protected override BuiltMachine? Build(string profileId, int hardware)
    {
        PetModel model = ModelOf(profileId);
        if (SystemRoms(model).Select(rom => ReadRom(rom.File, rom.Length)).ToArray() is not [{ } basic, { } editor, { } kernal])
        {
            return null;
        }

        if (!IsSuperPetProfile(profileId))
        {
            return ReadCharacters(model) is { } characters
                ? PetMachine.Create(model, new PetRomSet(basic, editor, kernal, characters))
                : null;
        }

        // The first half of the SuperPET generator is the 8032 one; the second holds ASCII and APL.
        return ReadRom(WaterlooRomFile, SuperPetRomSet.WaterlooRomSize) is { } waterloo
            && ReadRom(SuperPetCharacterFile, SuperPetRomSet.CharacterGeneratorSize) is { } generator
                ? SuperPetMachine.Create(
                    new SuperPetRomSet(new PetRomSet(basic, editor, kernal, generator.AsMemory(0, PetRomSet.CharactersSize)), waterloo, generator),
                    start6809: profileId == SuperPet6809ProfileId)
                : null;
    }

    protected override byte Peek(BuiltMachine built, ushort address) =>
        built.Machine.Bus is SuperPetBus board ? board.Peek(address) : ((PetBus)built.Machine.Bus).Peek(address);

    private static bool IsSuperPetProfile(string profileId) => profileId is SuperPet6809ProfileId or SuperPet6502ProfileId;

    // The SuperPET is built on the 8032 board.
    private static PetModel ModelOf(string profileId) =>
        IsSuperPetProfile(profileId) ? PetModel.Pet8032 : PetModel.For(profileId) ?? PetModel.Pet4032;

    private static (string File, int Length)[] SystemRoms(PetModel model) =>
    [
        ($"{model.Key}-basic.bin", model.BasicSize),
        ($"{model.Key}-editor.bin", PetRomSet.EditorSize),
        ($"{model.Key}-kernal.bin", PetRomSet.KernalSize),
    ];

    private byte[]? ReadCharacters(PetModel model) => PetRomFiles.Characters(model)
        .Select(file => ReadRom(file, PetRomSet.CharactersSize)).FirstOrDefault(data => data is not null);
}
