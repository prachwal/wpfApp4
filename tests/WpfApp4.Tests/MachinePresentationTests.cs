using WpfApp4.Modules;
using Xunit;

namespace WpfApp4.Tests;

public class MachinePresentationTests
{
    private sealed class TestViewModel : IDisposable
    {
        public void Dispose()
        {
        }
    }

    private sealed class TestMachineModule : MachineModuleBase
    {
        public TestMachineModule()
            : base(new MachinePresentation(
                    "testmachine",
                    "Nav_TestMachine",
                    Order: 42,
                    Glyph: "\uE7FC",
                    BadgeCaption: "TM",
                    BadgeBackground: "#101820",
                    Accents: [new BadgeAccent("#E0605A", Width: 20)]),
                typeof(object), typeof(TestViewModel), typeof(IDisposable))
        {
        }

        public override string Name => "Test Machine";
    }

    [Fact]
    public void PresentationCtor_DrivesNavigationGlyphAndOrder()
    {
        TestMachineModule module = new();

        ModuleNavigationDescriptor nav = Assert.Single(module.GetNavigationItems());

        Assert.Equal("testmachine", nav.Id);
        Assert.Equal("Nav_TestMachine", nav.LabelKey);
        Assert.Equal("\uE7FC", nav.Glyph);
        Assert.Equal(42, nav.Order);
        Assert.Equal(42, module.Order);
        Assert.Equal("\uE7FC", module.Glyph);
    }

    [Fact]
    public void PresentationCtor_KeepsControllerValidation()
    {
        Assert.Throws<ArgumentException>(() => new BrokenModule());
    }

    private sealed class BrokenModule : MachineModuleBase
    {
        public BrokenModule()
            : base(new MachinePresentation(
                    "broken", "Nav_Broken", 1, "\uE7FC", "X", "#000000"),
                typeof(object), typeof(object), typeof(IComparable))
        {
        }

        public override string Name => "Broken";
    }

    [Fact]
    public void Catalog_FindsById_AndReturnsNullForUnknownOrEmpty()
    {
        MachineCatalog catalog = new([new MachinePresentation(
            "gameboy", "Nav_GameBoy", 69, "\uE7F7", "GB", "#C7C2BA")]);

        Assert.Equal("GB", catalog.Find("gameboy")?.BadgeCaption);
        Assert.Null(catalog.Find("unknown"));
        Assert.Null(catalog.Find(string.Empty));
        Assert.Single(catalog.Machines);
    }
}
