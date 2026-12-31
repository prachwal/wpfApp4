using WpfApp4.Emu.Abstractions.Keyboard;

namespace WpfApp4.Emu.Abstractions.Tests;

public sealed class KeyboardMappingEngineTests
{
    private static KeyboardProfile LoadAtomProfile()
    {
        var path = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "..", "..", "..", "..", "..", "..",
            "src", "Emulation", "WpfApp4.Emu.Machines.Atom", "Keyboard", "atom.physical-default.json"));
        return KeyboardProfileSerializer.Deserialize(File.ReadAllText(path));
    }

    [Fact]
    public void Engine_ShouldIsolateSourcesAndRefCountSharedAliases()
    {
        var events = new List<(string Key, bool Pressed)>();
        var engine = new KeyboardMappingEngine(LoadAtomProfile(), (k, p) => events.Add((k, p)));

        Assert.True(engine.ProcessKeyEvent("wpf", "LeftShift", [], true));
        Assert.True(engine.ProcessKeyEvent("mcp", "RightShift", [], true));
        Assert.True(engine.IsGuestKeyPressed("SHIFT"));
        Assert.Single(events); // raised true only once

        engine.ReleaseSource("wpf");
        Assert.True(engine.IsGuestKeyPressed("SHIFT")); // mcp still holds SHIFT
        Assert.Single(events);

        engine.ReleaseSource("mcp");
        Assert.False(engine.IsGuestKeyPressed("SHIFT"));
        Assert.Equal(2, events.Count);
        Assert.Equal(("SHIFT", false), events[1]);
    }

    [Fact]
    public void Engine_ShouldRememberChordFromKeyDownUntilKeyUpAndStayIdempotent()
    {
        var engine = new KeyboardMappingEngine(LoadAtomProfile());

        // Press D8 with Shift -> COLON (Atom * key)
        Assert.True(engine.ProcessKeyEvent("wpf", "D8", ["Shift"], true));
        Assert.True(engine.IsGuestKeyPressed("COLON"));
        Assert.False(engine.IsGuestKeyPressed("8"));

        // Duplicate press is idempotent
        Assert.True(engine.ProcessKeyEvent("wpf", "D8", ["Shift"], true));

        // Release D8 WITHOUT Shift -> must still release COLON, not 8
        Assert.True(engine.ProcessKeyEvent("wpf", "D8", [], false));
        Assert.False(engine.IsGuestKeyPressed("COLON"));
        Assert.Empty(engine.GetActiveGuestKeys());
    }

    [Fact]
    public void Engine_ReleaseAll_ShouldClearAllSourcesAndFireReleaseCallbacks()
    {
        var released = new List<string>();
        var engine = new KeyboardMappingEngine(LoadAtomProfile(), (k, p) => { if (!p) released.Add(k); });

        engine.ProcessKeyEvent("wpf", "A", [], true);
        engine.ProcessKeyEvent("mcp", "Space", [], true);

        engine.ReleaseAll();

        Assert.Empty(engine.GetActiveGuestKeys());
        Assert.Empty(engine.GetActiveSources());
        Assert.Contains("A", released);
        Assert.Contains("SPACE", released);
    }

    [Fact]
    public void Engine_ShouldRejectInvalidProfile()
    {
        var bad = new KeyboardProfile { SchemaVersion = 99, MachineId = "", ProfileId = "bad" };
        Assert.Throws<ArgumentException>(() => new KeyboardMappingEngine(bad));
    }
}
