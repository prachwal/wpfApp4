using WpfApp4.Emu.Cbm.Hosting;
using WpfApp4.Emu.Machines.Pet;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pet.Services;

/// <summary>
/// The PET in the shared Commodore host: ROMs from the ignored <c>roms/pet</c> folder, five models, IEEE-488 drive 8,
/// the first Datasette and the CB2 speaker. No cartridge slot and no control ports.
/// </summary>
public sealed class PetEmulatorSession : CbmEmulatorSession
{
    public const string DefaultProfileId = PetModelKeys.Pet4032;

    public PetEmulatorSession()
        : this(file => FindLocalRom("pet", file))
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
            model.Key, $"{model.DisplayName} · {model.RamKb} KB · {model.Columns}×{PetModel.Rows}"))];

    protected override IReadOnlyList<string> DiskExtensions => [".d64", ".d80", ".prg"];

    private PetModel Model => PetModel.For(SelectedProfileId) ?? PetModel.Pet4032;

    public override IReadOnlyList<string> MissingRoms(string profileId)
    {
        PetModel model = PetModel.For(profileId) ?? PetModel.Pet4032;
        List<string> missing = [.. SystemRoms(model).Where(rom => ReadRom(rom.File, rom.Length) is null).Select(rom => rom.File)];
        if (ReadCharacters(model) is null)
        {
            missing.Add(PetRomFiles.Characters(model)[0]);
        }

        return missing;
    }

    protected override BuiltMachine? Build(string profileId, int hardware)
    {
        PetModel model = PetModel.For(profileId) ?? PetModel.Pet4032;
        byte[]?[] roms = [.. SystemRoms(model).Select(rom => ReadRom(rom.File, rom.Length))];
        return roms is [{ } basic, { } editor, { } kernal] && ReadCharacters(model) is { } characters
            ? PetMachine.Create(model, new PetRomSet(basic, editor, kernal, characters))
            : null;
    }

    protected override byte Peek(BuiltMachine built, ushort address) => ((PetBus)built.Machine.Bus).Peek(address);

    private static (string File, int Length)[] SystemRoms(PetModel model) =>
    [
        ($"{model.Key}-basic.bin", model.BasicSize),
        ($"{model.Key}-editor.bin", PetRomSet.EditorSize),
        ($"{model.Key}-kernal.bin", PetRomSet.KernalSize),
    ];

    private byte[]? ReadCharacters(PetModel model) => PetRomFiles.Characters(model)
        .Select(file => ReadRom(file, PetRomSet.CharactersSize)).FirstOrDefault(data => data is not null);
}
