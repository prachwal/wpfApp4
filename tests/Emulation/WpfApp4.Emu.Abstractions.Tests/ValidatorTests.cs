using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Abstractions.Tests;

/// <summary>Walidator na małym katalogu testowym (płyta XT i AT, kilka kart): bez CPU, ROM-ów i katalogu PC.</summary>
public sealed class ValidatorTests
{
    private static readonly ConfigurationCatalog Catalog = TestCatalog.Build();
    private static readonly ConfigurationValidator Validator = new(Catalog);

    [Fact]
    public void IoOverlap_TwoSerialsOnSameAddress()
    {
        var result = Validate("xt", Card("serial", "s1"), Card("serial", "s2"));

        Assert.Contains("io-overlap", Codes(result));
    }

    [Fact]
    public void IrqConflict_SbIrq7VsParallelIrq7()
    {
        var result = Validate("xt", Card("sb", "s1"), Card("lpt", "s2"));

        Assert.Contains("irq-conflict", Codes(result));
    }

    [Fact]
    public void DmaConflict_SameChannel()
    {
        var result = Validate("xt", Card("sb", "s1"), Card("dma1", "s2"));

        Assert.Contains("dma-conflict", Codes(result));
    }

    [Fact]
    public void MemoryOverlap_CgaAndEga()
    {
        var result = Validate("xt", Card("cga", "s1"), Card("ega", "s2"));

        Assert.Contains("memory-overlap", Codes(result));
    }

    [Fact]
    public void SlotOccupied_SecondCard()
    {
        var result = Validate("xt", Card("cga", "s1"), Card("lpt", "s1"));

        Assert.Contains("slot-occupied", Codes(result));
    }

    [Fact]
    public void BusMismatch_Isa16CardInIsa8Slot()
    {
        var result = Validate("at", Card("ne2000", "s3"));

        Assert.Contains("bus-mismatch", Codes(result));
    }

    [Fact]
    public void EightBitCardFitsIsa16Slot()
    {
        var result = Validate("at", Card("sb", "s1"));

        Assert.DoesNotContain("bus-mismatch", Codes(result));
    }

    [Fact]
    public void ExclusiveGroup_TwoVideoCards()
    {
        var result = Validate("xt", Card("cga", "s1"), Card("ega", "s2"));

        Assert.Contains("exclusive-group", Codes(result));
    }

    [Fact]
    public void Requires_MissingComponent()
    {
        var result = Validate("xt", Card("widget", "s1"));

        Assert.Contains("requires", Codes(result));
    }

    [Fact]
    public void BoardMismatch()
    {
        var result = Validate("xt", Card("ne2000", null));

        Assert.Contains("board-mismatch", Codes(result));
    }

    [Fact]
    public void InstanceLimit_ThirdSerial()
    {
        var result = Validate("xt", Card("serial", "s1"), Card("serial", "s2"), Card("serial", "s3"));

        Assert.Contains("instance-limit", Codes(result));
    }

    [Fact]
    public void JumperValue_OutsideOptions()
    {
        var result = Validate("xt", Card("serial", "s1", new() { ["port"] = "0x378" }));

        Assert.Contains("jumper-value", Codes(result));
    }

    [Fact]
    public void NoJumperEntry_UsesDefault()
    {
        var result = Validate("xt", Card("serial", "s1"));

        Assert.True(result.IsValid);
        Assert.Equal(0x3F8, PlacedSettings.Value(Catalog.Component("serial")!, "port", null));
    }

    [Fact]
    public void Attachment_KindAndPoint()
    {
        var mouse = Card("fdc", "s1", attachments: new() { ["driveA"] = new("mouse") });
        var floppy = Card("fdc", "s1", attachments: new() { ["driveA"] = new("floppy-35-144", new Dictionary<string, string> { ["image"] = "a.img" }) });
        var badSetting = Card("fdc", "s1", attachments: new() { ["driveA"] = new("floppy-35-144", new Dictionary<string, string> { ["bogus"] = "1" }) });

        Assert.Contains("attachment-kind", Codes(Validate("xt", mouse)));
        Assert.True(Validate("xt", floppy).IsValid);
        Assert.Contains("bad-setting", Codes(Validate("xt", badSetting)));
    }

    [Fact]
    public void ValidConfiguration_HasNoIssues()
    {
        var result = Validate("xt",
            Card("cga", "s1"),
            Card("sb", "s2", new() { ["port"] = "0x220", ["irq"] = "5", ["dma"] = "3" }),
            Card("fdc", "s3", attachments: new() { ["driveA"] = new("floppy-35-144", new Dictionary<string, string> { ["image"] = "a.img" }) }));

        Assert.Empty(result.Issues);
    }

    private static ConfigurationValidation Validate(string board, params PlacedComponent[] components) =>
        Validator.Validate(new MachineConfiguration("test", "Test", board, components));

    private static PlacedComponent Card(string id, string? slot, Dictionary<string, string>? settings = null,
        Dictionary<string, PlacedAttachment>? attachments = null) =>
        new(id, slot, settings, attachments);

    private static IEnumerable<string> Codes(ConfigurationValidation result) => result.Issues.Select(issue => issue.Code);
}

/// <summary>Mały katalog testowy: płyta XT (3× ISA8), płyta AT (2× ISA16 + 1× ISA8) i karty potrzebne do scenariuszy walidatora.</summary>
internal static class TestCatalog
{

    public static ConfigurationCatalog Build()
    {
        var boards = new[]
        {
            new BoardSpec("xt", "XT", [new("s1", SlotBus.Isa8, "Slot 1"), new("s2", SlotBus.Isa8, "Slot 2"), new("s3", SlotBus.Isa8, "Slot 3")],
                [256, 640], 640, [4772726], 4772726),
            new BoardSpec("at", "AT", [new("s1", SlotBus.Isa16, "Slot 1"), new("s2", SlotBus.Isa16, "Slot 2"), new("s3", SlotBus.Isa8, "Slot 3")],
                [512, 640], 640, [6000000], 6000000),
        };
        var components = new[]
        {
            Card("cga", SlotBus.Isa8, "video", ["xt", "at"], resources: new(Io: [new(0x3D0, 0x3DF)], Memory: [new(0xB8000, 0xBBFFF)])),
            Card("ega", SlotBus.Isa8, "video", ["xt", "at"], resources: new(Memory: [new(0xB8000, 0xBFFFF)])),
            Card("serial", SlotBus.Isa8, null, ["xt", "at"], maxInstances: 2,
                jumpers: [new("port", "Address", [
                    new("0x3F8", "COM1", new(Io: [new(0x3F8, 0x3FF)], Irq: 4)),
                    new("0x2F8", "COM2", new(Io: [new(0x2F8, 0x2FF)], Irq: 3))], "0x3F8")]),
            Card("sb", SlotBus.Isa8, null, ["xt", "at"], jumpers:
            [
                new("port", "Port", [new("0x220", "220h", new(Io: [new(0x220, 0x22F)]))], "0x220"),
                new("irq", "IRQ", [new("2", "IRQ 2", new(Irq: 2)), new("3", "IRQ 3", new(Irq: 3)), new("5", "IRQ 5", new(Irq: 5)), new("7", "IRQ 7", new(Irq: 7))], "7"),
                new("dma", "DMA", [new("0", "DMA 0", new(Dma: 0)), new("1", "DMA 1", new(Dma: 1)), new("3", "DMA 3", new(Dma: 3))], "1"),
            ]),
            Card("lpt", SlotBus.Isa8, null, ["xt", "at"], resources: new(Io: [new(0x378, 0x37F)], Irq: 7)),
            Card("dma1", SlotBus.Isa8, null, ["xt", "at"], resources: new(Dma: 1)),
            Card("ne2000", SlotBus.Isa16, null, ["at"], resources: new(Io: [new(0x300, 0x31F)])),
            Card("widget", SlotBus.Isa8, null, ["xt", "at"], requires: ["serial"]),
            Card("fdc", SlotBus.Isa8, null, ["xt", "at"], resources: new(Io: [new(0x3F0, 0x3F7)], Irq: 6, Dma: 2),
                points: [new("driveA", AttachmentKinds.Floppy, "A:")]),
        };
        var attachments = new[]
        {
            new AttachmentDescriptor("floppy-35-144", AttachmentKinds.Floppy, "F35", "Pc_Test_Floppy", "Pc_Test_Floppy_Desc", [], ["image", "writable"]),
            new AttachmentDescriptor("mouse", AttachmentKinds.Serial, "MOUSE", "Pc_Test_Mouse", "Pc_Test_Mouse_Desc", []),
        };
        return new("test", boards, components, attachments, []);
    }

    private static ComponentDescriptor Card(string id, SlotBus bus, string? group, IReadOnlyList<string> boards,
        ResourceSpec? resources = null, IReadOnlyList<JumperSpec>? jumpers = null, IReadOnlyList<string>? requires = null,
        IReadOnlyList<AttachmentPointSpec>? points = null, int maxInstances = 1) =>
        new(id, ComponentCategory.Misc, id, "Pc_Test_" + id, "Pc_Test_" + id + "_Desc", bus, group, boards, requires ?? [],
            points, resources, jumpers, null, maxInstances);
}
