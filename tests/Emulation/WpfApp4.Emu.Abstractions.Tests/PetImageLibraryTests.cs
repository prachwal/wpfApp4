using WpfApp4.Emu.Abstractions.Media;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class PetImageLibraryTests
{
    [Theory]
    [InlineData("pet-2001-8k")]
    [InlineData("pet-2001-16k")]
    [InlineData("pet-2001-32k")]
    [InlineData("pet-4000-16k")]
    [InlineData("pet-4000-32k")]
    [InlineData("pet-8000-32k")]
    [InlineData("pet-8000-96k")]
    public void PresetsShareThePetMediaFolder(string profile) =>
        Assert.Equal("pet", ImageLibrary.MachineFolder(profile));
}
