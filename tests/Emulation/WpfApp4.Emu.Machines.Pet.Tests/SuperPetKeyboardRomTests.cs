using System.Text;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pet.Tests;

/// <summary>Klawiatura w językach Waterloo: wielkie litery i symbole APL, sprawdzane tym, co policzy sam interpreter.</summary>
public sealed class SuperPetKeyboardRomTests
{
    private sealed class Session
    {
        public Session(string language, string banner, bool start6809 = true)
        {
            Built = SuperPetMachine.Create(SuperPetFiles.Roms(), start6809);
            ((FloppyDriveSet)Built.Devices["floppy"]).Drives[0].Insert(SuperPetFiles.LanguageDisk, false);
            if (!start6809)
            {
                Until(() => Codes.Contains("\u0012\u0005\u0001\u0004\u0019", StringComparison.Ordinal), "READY");
                return;
            }

            Until(() => Text.Contains("Select :", StringComparison.Ordinal), "menu");
            Type(language + "\r");
            Until(() => Text.Contains(banner, StringComparison.Ordinal), banner);
            Run(3_000_000);
        }

        public BuiltMachine Built { get; }

        private SuperPetBus Bus => (SuperPetBus)Built.Machine.Bus;

        /// <summary>Surowe komórki ekranu bez bitu inwersji.</summary>
        public string Codes => new(Bus.TextCells.ToArray().Select(c => (char)(c & 0x7F)).ToArray());

        public string Text => Codes;

        /// <summary>Ekran APL jako Unicode, tak jak pokazuje go screenText.</summary>
        public string Apl => new(Bus.TextCells.ToArray().Select(c => AplCharacterSet.ToCharacter(c)).ToArray());

        public string[] AplLines => [.. Enumerable.Range(0, 25).Select(r => Apl.Substring(r * 80, 80).Trim()).Where(l => l.Length > 0)];

        public void Run(long cycles) => Built.Machine.Run(cycles, CancellationToken.None);

        public void Type(string text)
        {
            foreach (var character in text) Assert.True(((PetKeyboard)Built.Devices["keyboard"]).TryEnqueueInput((byte)character));
            Run((text.Length * 200_000L) + 3_000_000);
        }

        public void TypeApl(string text) => Type(new string([.. text.Select(AplCharacterSet.ToCode)]));

        private void Until(Func<bool> done, string what)
        {
            for (var i = 0; i < 1_500 && !done(); i++) Run(100_000);
            Assert.True(done(), $"Brak {what}: {Text}");
        }
    }

    [SuperPetRomFact]
    public void MicroBasic_GetsCapitalAndSmallLetters()
    {
        var basic = new Session("basic", "Ready");

        basic.Type("print \"Ab Cd\"\r");

        Assert.Contains("print \"Ab Cd\"", basic.Text);
        Assert.True(basic.Text.IndexOf("Ab Cd", basic.Text.IndexOf("print", StringComparison.Ordinal) + 12, StringComparison.Ordinal) > 0, basic.Text);
    }

    [SuperPetRomFact]
    public void CommodoreBasic_StillTypesUnshiftedLetters()
    {
        var basic = new Session("", "", start6809: false);

        basic.Type("PRINT \"Ab\"\r");

        // Kody ekranowe 1 i 2 (litery bez Shiftu); z Shiftem byłyby 0x41 i 0x42.
        Assert.Contains("\n\u0001\u0002".TrimStart('\n'), basic.Codes);
        Assert.DoesNotContain("AB", basic.Codes);
    }

    [SuperPetRomTheory]
    [InlineData("2+3", "5")]
    [InlineData("2×3", "6")]
    [InlineData("12÷4", "3")]
    [InlineData("7-2", "5")]
    [InlineData("⍳5", "1 2 3 4 5")]
    [InlineData("⍴1 2 3", "3")]
    [InlineData("(2+3)×4", "20")]
    [InlineData("⌈2.5", "3")]
    [InlineData("+/⍳4", "10")]
    public void Apl_EvaluatesExpressionsTypedWithItsSymbols(string expression, string result)
    {
        var apl = new Session("apl", "clear ws");

        apl.TypeApl(expression + "\r");

        Assert.Contains(expression.ToUpperInvariant(), apl.Apl);
        Assert.Contains(result, apl.AplLines);
    }

    [SuperPetRomFact]
    public void Apl_AssignsAVariable_WithTheLeftArrow()
    {
        var apl = new Session("apl", "clear ws");

        apl.TypeApl("X←7\r");
        apl.TypeApl("X×X\r");

        Assert.Contains("X←7", apl.Apl);
        Assert.Contains("49", apl.AplLines);
    }

    [Fact]
    public void AplCharacterSet_RoundTripsEverySymbol()
    {
        foreach (var symbol in "⍺⊥∩⌊∊∇∆⍳∘⎕∣⊤○⋆⍴⌈∼↓∪⍵⊃↑⊂←→≤≥≠∨∧×÷¨¯⊢⊣◇")
            Assert.Equal(symbol, AplCharacterSet.ToCharacter((byte)AplCharacterSet.ToCode(symbol)));
    }
}
