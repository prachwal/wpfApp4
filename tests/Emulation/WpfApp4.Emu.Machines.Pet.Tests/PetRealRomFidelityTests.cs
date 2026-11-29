using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pet.Tests;

/// <summary>
/// Zachowania, które widać dopiero na prawdziwych ROM-ach: tempo przerwania, klawisze z Shiftem, dźwięk CB2 i migawka.
/// </summary>
public sealed class PetRealRomFidelityTests
{
    private static (BuiltMachine Built, PetBus Bus, PetMachineTestRig Rig) Boot(PetModel model)
    {
        var roms = PetMachineTests.Load(model.Key)!;
        var built = PetMachine.Create(model, roms);
        var rig = new PetMachineTestRig(built);
        rig.Run(4_000_000);
        Assert.Contains("READY.", rig.ScreenText());
        return (built, (PetBus)built.Machine.Bus, rig);
    }

    private static void Type(PetMachineTestRig rig, string text, long settle = 2_000_000)
    {
        rig.Type(text);
        rig.Run((text.Length * 140_000L) + settle);
    }

    /// <summary>
    /// Odświeżanie obrazu daje jedno przerwanie na ramkę (CB1 PIA1), a KERNAL liczy w nim zegar TI, który ma iść
    /// 60 jiffy na sekundę: w 2001 przy 60 Hz po jednym na ramkę, w EDIT ROM-ach 50 Hz z dodatkowym co piątą.
    /// </summary>
    [PetRomTheory]
    [InlineData("pet-2001-32")]
    [InlineData("pet-4032")]
    [InlineData("pet-8032")]
    public void JiffyClock_RunsAtSixtyPerSecond(string key)
    {
        var (_, bus, rig) = Boot(PetModel.For(key)!);
        int Jiffies() => (bus.Peek(0x8D) << 16) | (bus.Peek(0x8E) << 8) | bus.Peek(0x8F);
        var before = Jiffies();

        rig.Run(5 * PetModel.PalClockHz);

        Assert.InRange(Jiffies() - before, 296, 304);
    }

    [PetRomFact]
    public void GraphicsKeyboard_TypesShiftedCursorKeysAndClear()
    {
        var (_, bus, rig) = Boot(PetModel.Pet4032);

        rig.Type("\u0093"); // CLR = Shift+HOME
        rig.Run(500_000);
        Assert.DoesNotContain("READY.", rig.ScreenText());

        // W dół, w prawo, "A", w górę, w lewo, "B": B ląduje wiersz wyżej, w miejscu A.
        Type(rig, "\u0011\u001DA\u0091\u009DB", 500_000);

        Assert.Equal(2, bus.TextCells[1]);          // wiersz 0, kolumna 1
        Assert.Equal(1, bus.TextCells[40 + 1]);     // wiersz 1, kolumna 1
    }

    [PetRomFact]
    public void BusinessKeyboard_TypesShiftedPunctuation()
    {
        var (_, _, rig) = Boot(PetModel.Pet8032);

        Type(rig, "PRINT\"!#$%&'()*+<>?=\"\r");

        Assert.Contains("\n!#$%&'()*+<>?=", rig.ScreenText().Replace("\r", string.Empty));
    }

    /// <summary>
    /// Klasyczny dźwięk PET-a: rejestr przesuwny VIA w trybie swobodnym (ACR=16) taktowany T2=100 z wzorcem 15.
    /// Okres to 8 przesunięć po 2*(100+2) cykli, czyli około 613 Hz.
    /// </summary>
    [PetRomFact]
    public void Cb2Sound_HasTheFrequencySetByTheClassicPokes()
    {
        var (_, bus, rig) = Boot(PetModel.Pet4032);
        Type(rig, "POKE59467,16:POKE59466,15:POKE59464,100\r");
        var drain = new short[bus.SampleRate];
        _ = bus.ReadSamples(drain);

        rig.Run(PetModel.PalClockHz / 2);
        var samples = new short[bus.SampleRate / 2];
        var count = bus.ReadSamples(samples);

        var rising = 0;
        for (var i = 1; i < count; i++)
            if (samples[i - 1] < 0 && samples[i] > 0) rising++;
        Assert.InRange(rising * (double)bus.SampleRate / count, 595, 630);
    }

    [PetRomFact]
    public void Snapshot_RestoresScreenAndKeepsTheMachineRunning()
    {
        var (built, _, rig) = Boot(PetModel.Pet8032);
        Type(rig, "X=41\r");
        var snapshot = (IMachineSnapshot)built.Machine.Cpu;
        var sections = snapshot.CaptureSections();
        var screen = rig.ScreenText();

        var other = PetMachine.Create(PetModel.Pet8032, PetMachineTests.Load("pet-8032")!);
        ((IMachineSnapshot)other.Machine.Cpu).RestoreSections(sections);
        var restored = new PetMachineTestRig(other);

        Assert.Equal(screen, restored.ScreenText());
        Type(restored, "PRINTX+1\r");
        Assert.Contains("42", restored.ScreenText());
    }

    [Fact]
    public void Snapshot_WithAMissingSection_IsRefused()
    {
        var roms = new PetRomSet(new byte[0x3000], new byte[0x800], new byte[0x1000], new byte[0x800]);
        var snapshot = (IMachineSnapshot)PetMachine.Create(PetModel.Pet4032, roms).Machine.Cpu;
        var sections = new Dictionary<string, byte[]>(snapshot.CaptureSections());
        sections.Remove("bus");

        Assert.Throws<ArgumentException>(() => snapshot.RestoreSections(sections));
    }
}
