using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.WesternDigital.Tests;

public sealed class ComponentReferenceTests
{
    [Fact]
    public void ComponentAssemblyIsReferenced()
    {
        Assert.Equal("WpfApp4.Emu.Devices.WesternDigital", typeof(Wd1793).Assembly.GetName().Name);
    }

    [Fact]
    public void SnapshotPreservesDensityAndCustomByteTiming()
    {
        Wd1793 original = new(byteCycles: 73, doubleDensity: true);
        Wd1793Snapshot custom = original.CaptureState();
        Wd1793 restored = new(byteCycles: 19);
        restored.RestoreState(custom);
        Assert.True(restored.CaptureState().DoubleDensity);
        Assert.Equal(73, restored.CaptureState().ByteCycles);

        original.SetDensity(false);
        Wd1793Snapshot changed = original.CaptureState();
        restored.RestoreState(changed);
        Assert.False(restored.CaptureState().DoubleDensity);
        Assert.Equal(160, restored.CaptureState().ByteCycles);

        restored.RestoreState(custom with { DoubleDensity = null, ByteCycles = null });
        Assert.False(restored.CaptureState().DoubleDensity);
        Assert.Equal(160, restored.CaptureState().ByteCycles);
    }
}
