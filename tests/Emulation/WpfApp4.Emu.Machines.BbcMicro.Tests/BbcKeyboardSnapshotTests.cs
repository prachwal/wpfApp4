using System.Text.Json;
using WpfApp4.Emu.Machines.BbcMicro;
using Xunit;

namespace WpfApp4.Emu.Machines.BbcMicro.Tests;

public sealed class BbcKeyboardSnapshotTests
{
    [Fact]
    public void BasicContinuesTypingAfterRestore()
    {
        string roms = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "..", "roms", "bbcmicro"));
        string os = Path.Combine(roms, "os.rom");
        string basic = Path.Combine(roms, "basic.rom");
        if (!File.Exists(os) || !File.Exists(basic)) return;
        var machine = BbcMicroMachine.Create(File.ReadAllBytes(os), File.ReadAllBytes(basic));
        for (int i = 0; i < 120; i++) machine.StepFrame();
        Assert.True(machine.TypeText("PRINT 12345\r"));
        for (int i = 0; i < 18; i++) machine.StepFrame();
        var snapshot = machine.Capture();
        for (int i = 0; i < 200; i++) machine.StepFrame();
        string expected = machine.ReadScreenText();
        Assert.Contains("12345", expected);
        machine.Restore(snapshot);
        for (int i = 0; i < 200; i++) machine.StepFrame();
        Assert.Equal(expected, machine.ReadScreenText());
    }

    [Fact]
    public void QueuedAndHeldKeysResumeAfterSerializedRestore()
    {
        BbcMicroMachine machine = BbcMicroMachine.Create();
        Assert.True(machine.TypeText("ABC"));
        machine.StepFrame();
        BbcMicroSnapshot snapshot = machine.Capture();
        BbcKeyboardState keyboard = Assert.IsType<BbcKeyboardState>(snapshot.Bus.Keyboard);
        Assert.NotNull(keyboard.Active);
        Assert.Equal(2, keyboard.Queue.Length);
        var restored = JsonSerializer.Deserialize<BbcKeyboardState>(JsonSerializer.Serialize(keyboard));
        Assert.NotNull(restored);

        for (int i = 0; i < 20; i++) machine.StepFrame();
        var expected = machine.Capture().Bus.Keyboard!;
        machine.Restore(snapshot with { Bus = snapshot.Bus with { Keyboard = restored } });
        for (int i = 0; i < 20; i++) machine.StepFrame();
        var actual = machine.Capture().Bus.Keyboard!;
        Assert.Equal(expected.Matrix, actual.Matrix);
        Assert.Equal(expected.Queue, actual.Queue);
        Assert.Equal(expected.Active, actual.Active);
        Assert.Equal(expected.HoldFrames, actual.HoldFrames);
        Assert.Equal(expected.ReleaseFrames, actual.ReleaseFrames);
    }

    [Fact]
    public void LegacySnapshotClearsPendingKeys()
    {
        BbcMicroMachine machine = BbcMicroMachine.Create();
        var snapshot = machine.Capture();
        Assert.True(machine.TypeText("ABC"));
        machine.StepFrame();
        machine.Restore(snapshot with { Bus = snapshot.Bus with { Keyboard = null } });
        var keyboard = machine.Capture().Bus.Keyboard!;
        Assert.Empty(keyboard.Queue);
        Assert.Null(keyboard.Active);
        Assert.All(keyboard.Matrix, row => Assert.Equal(0, row));
    }

    [Fact]
    public void ResetReleasesActiveTypedKey()
    {
        BbcMicroMachine machine = BbcMicroMachine.Create();
        Assert.True(machine.TypeText("ABC"));
        machine.StepFrame();
        Assert.NotNull(machine.Capture().Bus.Keyboard!.Active);
        machine.Reset();
        var keyboard = machine.Capture().Bus.Keyboard!;
        Assert.Null(keyboard.Active);
        Assert.Empty(keyboard.Queue);
        Assert.All(keyboard.Matrix, row => Assert.Equal(0, row));
    }
}
