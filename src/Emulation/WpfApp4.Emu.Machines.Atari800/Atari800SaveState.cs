using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Pia;
using WpfApp4.Emu.Machines.Atari800.Chips;

namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>
/// Full Atari 800 / 800XL machine save-state snapshot serialized as UTF-8 JSON (.ataristate).
/// </summary>
public sealed record Atari800SaveState(
    int Version,
    string ProfileId,
    long TotalCycles,
    CpuSnapshot Cpu,
    byte[] Ram,
    byte XlPortBDdr,
    byte XlPortBOutput,
    byte ConsoleButtons,
    long MachineCycles,
    Pia6820StateSnapshot Pia,
    AtariPokeyStateSnapshot Pokey,
    AtariAnticStateSnapshot Antic,
    AtariGtiaStateSnapshot Gtia,
    AtariCartridgeStateSnapshot? LeftCartridge = null,
    AtariCartridgeStateSnapshot? RightCartridge = null)
{
    public const int CurrentVersion = 2;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    public static Atari800SaveState Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Atari800SaveState state = JsonSerializer.Deserialize<Atari800SaveState>(data, JsonOptions)
            ?? throw new InvalidDataException("Invalid Atari 800 save state file.");
        if (state.Version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported Atari 800 save state version {state.Version} (expected {CurrentVersion}).");
        }

        if (string.IsNullOrWhiteSpace(state.ProfileId)
            || state.Cpu is null
            || state.Ram is null
            || state.Pia is null
            || state.Pokey is null
            || state.Antic is null
            || state.Gtia is null)
        {
            throw new InvalidDataException("Incomplete Atari 800 save state payload.");
        }

        return state;
    }

    public static Atari800SaveState Capture(Atari800Bus bus, ICpuCore cpu, string profileId, long totalCycles = 0)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);

        (byte xlPortBDdr, byte xlPortBOutput, byte consoleButtons, long machineCycles) = bus.CaptureBusRegisters();
        return new Atari800SaveState(
            CurrentVersion,
            profileId,
            totalCycles,
            cpu.Capture(),
            bus.CaptureRam(),
            xlPortBDdr,
            xlPortBOutput,
            consoleButtons,
            machineCycles,
            bus.Pia.CaptureState(),
            bus.Pokey.CaptureState(),
            bus.Antic.CaptureState(),
            bus.Gtia.CaptureState(),
            bus.LeftCartridge?.CaptureState(),
            bus.RightCartridge?.CaptureState());
    }

    public void Restore(Atari800Bus bus, ICpuCore cpu)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);

        // Validate everything that can reject the snapshot before mutating any state.
        ValidateCartridge(bus.LeftCartridge, LeftCartridge, "left");
        ValidateCartridge(bus.RightCartridge, RightCartridge, "right");

        cpu.Restore(Cpu);
        // Zaległy restart (np. po włożeniu kartridża) skasowałby przywrócony stan w pierwszym cyklu.
        _ = bus.TakeCartridgeRestartRequest();
        _ = bus.TakeResetRequest();
        bus.RestoreRam(Ram);
        bus.Pia.RestoreState(Pia);
        bus.Pokey.RestoreState(Pokey);
        bus.Antic.RestoreState(Antic);
        bus.Gtia.RestoreState(Gtia);
        bus.RestoreBusRegisters(XlPortBDdr, XlPortBOutput, ConsoleButtons, MachineCycles);
        bus.Keyboard.Reset();
        if (LeftCartridge is not null) bus.LeftCartridge!.RestoreState(LeftCartridge);
        if (RightCartridge is not null) bus.RightCartridge!.RestoreState(RightCartridge);
        if (cpu is IInterruptible interruptible)
        {
            interruptible.SetIrq(bus.IrqAsserted);
        }
    }

    private static void ValidateCartridge(IAtariCartridge? current, AtariCartridgeStateSnapshot? saved, string slot)
    {
        if (current is null && saved is null)
        {
            return;
        }

        if (current is null || saved is null)
        {
            throw new InvalidDataException($"Save state cartridge in the {slot} slot does not match the inserted cartridge.");
        }

        AtariCartridgeStateSnapshot now = current.CaptureState();
        if (now.Type != saved.Type || !string.Equals(now.RomSha256, saved.RomSha256, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"Save state cartridge in the {slot} slot does not match the inserted cartridge.");
        }
    }
}
