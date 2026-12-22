using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Machines.C64;

namespace WpfApp4.Emu.Machines.C64.Tests.Machines;

public sealed class C64RomProviderTests
{
    [Fact]
    public void Presets_DescribeBothRomSetsInBothRegions()
    {
        var catalog = C64Configurations.Catalog;
        Assert.Equal(4, catalog.Presets.Count);
        foreach (var preset in catalog.Presets)
            Assert.True(new ConfigurationValidator(catalog).Validate(preset).IsValid);
        Assert.Contains(catalog.Presets, p => p.Id == "c64-pal-original" && p.Parameter("sid") == "6581");
        Assert.Contains(catalog.Presets, p => p.Id == "c64-ntsc-open" && p.Parameter("sid") == "8580");
    }

    [Fact]
    public void Load_UsesOnlyTheSelectedSetAndRejectsMissingOrInvalidRoles()
    {
        var root = Directory.CreateTempSubdirectory("c64-rom-test-");
        string folder = Path.Combine(root.FullName, "c64");
        Directory.CreateDirectory(folder);
        try
        {
            var provider = new C64RomProvider(root.FullName);
            void Write(string name, int size, byte value) => File.WriteAllBytes(Path.Combine(folder, name), Enumerable.Repeat(value, size).ToArray());
            Write("c64-basic.bin", C64RomSet.BasicSize, 1);
            Write("c64-kernal.bin", C64RomSet.KernalSize, 2);
            Write("chargen-901225-01.bin", C64RomSet.ChargenSize, 3);
            Assert.False(provider.CanLoad("open"));
            Assert.Throws<InvalidOperationException>(() => provider.Load("open"));
            Write("c64-basic-open.rom", C64RomSet.BasicSize, 4);
            Write("c64-kernal-open.rom", C64RomSet.KernalSize, 5);
            Write("c64-chargen-open.rom", 1, 6);
            Assert.False(provider.CanLoad("open"));
            Write("c64-chargen-open.rom", C64RomSet.ChargenSize, 6);
            var original = provider.Load("original");
            var open = provider.Load("open");
            Assert.Equal((byte)1, original.Basic[0]);
            Assert.Equal((byte)2, original.Kernal[0]);
            Assert.Equal((byte)3, original.Chargen[0]);
            Assert.Equal((byte)4, open.Basic[0]);
            Assert.Equal((byte)5, open.Kernal[0]);
            Assert.Equal((byte)6, open.Chargen[0]);
            File.Delete(Path.Combine(folder, "c64-kernal.bin"));
            Assert.False(provider.CanLoad("original"));
            Assert.Throws<InvalidOperationException>(() => provider.Load("original"));
            Assert.False(provider.CanLoad("unknown"));
        }
        finally
        {
            foreach (string file in Directory.GetFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
            root.Delete();
        }
    }
}
