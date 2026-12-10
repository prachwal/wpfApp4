using WpfApp4.Emu.ChipDemos.Tools;

namespace WpfApp4.Emu.ChipDemos.Tests.ChipDemos;

public sealed class ChipCatalogTests
{
    public static TheoryData<string> Ids()
    {
        var data = new TheoryData<string>();
        foreach (var entry in ChipCatalog.All) data.Add(entry.Id);
        return data;
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Entries_ShouldHaveUniqueIds()
        => ChipCatalog.All.Select(static entry => entry.Id).Should().OnlyHaveUniqueItems();

    [Theory, Trait("Category", "ChipDemos")]
    [MemberData(nameof(Ids))]
    public void Registers_ShouldBeConsistent(string id)
    {
        var entry = ChipCatalog.All.Single(e => e.Id == id);

        entry.Registers.Should().NotBeEmpty();
        entry.Registers.Select(static r => r.Offset).Should().OnlyHaveUniqueItems($"{id}: offset rejestru musi być jednoznaczny");
        entry.Registers.Select(static r => r.Name).Should().OnlyHaveUniqueItems();
        entry.Registers.Should().OnlyContain(static r => r.Mask != 0, "maska 0 ukryłaby każdy błąd odczytu");
        entry.Registers.Where(static r => r.PatternSafe).Should().OnlyContain(static r => r.Access == RegisterAccess.ReadWrite, $"{id}: wzorce zapis/odczyt mają sens tylko dla ReadWrite");
    }

    [Theory, Trait("Category", "ChipDemos")]
    [MemberData(nameof(Ids))]
    public void Registers_ShouldBeReadableAndWritableAsDeclared(string id)
    {
        var entry = ChipCatalog.All.Single(e => e.Id == id);

        foreach (var register in entry.Registers)
        {
            var read = () => entry.Bus(entry.Create()).Read(register.Offset);
            read.Should().NotThrow($"{id}.{register.Name}: odczyt");
            if (register.Access == RegisterAccess.ReadOnly) continue;
            var write = () => entry.Bus(entry.Create()).Write(register.Offset, 0x00);
            write.Should().NotThrow($"{id}.{register.Name}: zapis (Access={register.Access})");
        }
    }

    [Theory, Trait("Category", "ChipDemos")]
    [MemberData(nameof(Ids))]
    public void RegisterTester_ShouldPassOnEveryEntry(string id)
    {
        var entry = ChipCatalog.All.Single(e => e.Id == id);

        var checks = RegisterTester.Run(() => entry.Bus(entry.Create()), entry.Registers).ToArray();

        checks.Where(static c => !c.Passed).Should().BeEmpty();
    }

    [Fact, Trait("Category", "ChipDemos")]
    public void Sid_ShouldDeclareWriteOnlyVoiceRegistersAndReadOnlyOscEnv()
    {
        var sid = ChipCatalog.All.Single(static e => e.Id == "sid").Registers;

        sid.Where(static r => r.Offset <= 0x18).Should().OnlyContain(static r => r.Access == RegisterAccess.WriteOnly);
        sid.Where(static r => r.Offset >= 0x19).Should().OnlyContain(static r => r.Access == RegisterAccess.ReadOnly);
    }
}
