using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Devices.Vic6560;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.Vic20;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Vic20.Tests;

public sealed class Vic20InputProgramFactAttribute : FactAttribute
{
    public Vic20InputProgramFactAttribute()
    {
        if (Vic20InputProgramTests.Find(Path.Combine("roms", "vic20", "vic20-kernal.901486-07.bin")) is null
            || Vic20InputProgramTests.Find(Path.Combine("wpf-app", "tools", "vic20input", "VICINPUT.PRG")) is null)
            Skip = "Wymaga roms/vic20-*.bin oraz ../wpf-app/tools/vic20input/VICINPUT.PRG.";
    }
}

/// <summary>
/// Symuluje w kodzie pióro świetlne, paddle i mysz 1351 na VIC-20 i porównuje komórki ekranu zaznaczone przez
/// tools/vic20input/VICINPUT.PRG (odczyt z RAM ekranu i kolorów maszyny) z oczekiwaną pozycją wynikającą z symulowanego wejścia.
/// </summary>
public sealed class Vic20InputProgramTests
{
    private const int Columns = 22;
    private const int Frame = 22_168; // PAL: 71 cykli × 312 linii

    internal static string? Find(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, relative))) return Path.Combine(dir.FullName, relative);
        return null;
    }

    private static Vic20Bus NewBus()
    {
        var roms = Path.GetDirectoryName(Find(Path.Combine("roms", "vic20", "vic20-kernal.901486-07.bin")))!;
        var set = new Vic20RomSet(File.ReadAllBytes(Path.Combine(roms, "vic20-basic.901486-01.bin")),
            File.ReadAllBytes(Path.Combine(roms, "vic20-kernal.901486-07.bin")), File.ReadAllBytes(Path.Combine(roms, "vic20-characters.901460-03.bin")));
        return (Vic20Bus)Vic20Machine.Create(set).Machine.Bus;
    }

    private static (Machine Machine, Vic20Bus Bus) Start()
    {
        var roms = Path.GetDirectoryName(Find(Path.Combine("roms", "vic20", "vic20-kernal.901486-07.bin")))!;
        var set = new Vic20RomSet(File.ReadAllBytes(Path.Combine(roms, "vic20-basic.901486-01.bin")),
            File.ReadAllBytes(Path.Combine(roms, "vic20-kernal.901486-07.bin")), File.ReadAllBytes(Path.Combine(roms, "vic20-characters.901460-03.bin")));
        var built = Vic20Machine.Create(set);
        var machine = built.Machine;
        machine.Run(3_000_000, CancellationToken.None);

        var prg = File.ReadAllBytes(Find(Path.Combine("wpf-app", "tools", "vic20input", "VICINPUT.PRG"))!);
        var address = prg[0] | (prg[1] << 8);
        for (var index = 2; index < prg.Length; index++) machine.Bus.Write((uint)(address + index - 2), prg[index]);

        var keys = (IConsoleEndpoint)built.Devices["keyboard"];
        foreach (var c in "SYS4109\r")
        {
            while (!keys.TryEnqueueInput((byte)c)) machine.Run(20_000, CancellationToken.None);
            machine.Run(60_000, CancellationToken.None);
        }
        machine.Run(1_500_000, CancellationToken.None); // kolejka klawiatury dopisuje znaki wolniej niż je wstawiamy
        return (machine, Assert.IsType<Vic20Bus>(machine.Bus));
    }

    /// <summary>Komórka (kolumna, wiersz) ze znakiem <paramref name="code"/> poniżej nagłówka albo null.</summary>
    private static (int Column, int Row, int Color)? FindMarker(Vic20Bus bus, byte code)
    {
        var cells = bus.TextCells;
        for (var index = 0; index < cells.Length; index++)
            if (cells[index] == code) return (index % Columns, index / Columns, bus.Read((uint)(0x9600 + index)) & 0x0F);
        return null;
    }

    private static string Describe(Machine machine, Vic20Bus bus) => $"PC={machine.Cpu.ProgramCounter:X4} screen=[{string.Concat(bus.TextCells.ToArray().Select(c => (c & 0x7F) is >= 1 and <= 26 ? (char)(64 + (c & 0x7F)) : (c & 0x7F) is >= 32 and <= 63 ? (char)(c & 0x7F) : (char)46))}]";

    private static (int Left, int Top) TextOrigin(Vic20Bus bus) =>
        ((Vic20Bus.CanvasWidth - bus.Vic.FrameWidth) / 2, (Vic20Bus.CanvasHeight - bus.Vic.FrameHeight) / 2);

    [Vic20InputProgramFact]
    public void Pen_ShouldMarkTheCellUnderTheSimulatedPixelAndFollowTheButton()
    {
        var (machine, bus) = Start();
        var (left, top) = TextOrigin(bus);
        (int X, int Y)[] touches = [(left + 4, top + 4), (left + 90, top + 60), (left + 171, top + 179), (left + 8, top + 100), (left + 63, top + 31), (left + 127, top + 150)];
        var report = new List<string>();

        foreach (var (x, y) in touches)
        {
            Assert.True(bus.TriggerLightPenAtVisiblePixel(x, y));
            machine.Run(4 * Frame, CancellationToken.None);

            var marker = FindMarker(bus, 0x2A);
            var expected = ((x - left) / 8, (y - top) / 8);
            report.Add($"pixel=({x},{y}) LP=({bus.Vic.LightPenX},{bus.Vic.LightPenY}) oczekiwana komórka={expected} znaleziona={(marker is { } m ? $"({m.Column},{m.Row})" : "brak")}");
            Assert.True(marker is { } found && (found.Column, found.Row) == expected, string.Join(Environment.NewLine, report) + Environment.NewLine + Describe(machine, bus));
            Assert.Equal(7, marker!.Value.Color);                       // żółty, przycisk puszczony
        }

        bus.SetLightPenButton(true);
        machine.Run(4 * Frame, CancellationToken.None);
        Assert.Equal(2, FindMarker(bus, 0x2A)!.Value.Color);            // czerwony przy wciśniętym przycisku (Fire)
        bus.SetLightPenButton(false);
        machine.Run(4 * Frame, CancellationToken.None);
        Assert.Equal(7, FindMarker(bus, 0x2A)!.Value.Color);
    }

    [Vic20InputProgramFact]
    public void Pen_ShouldRejectPixelsOutsideTheCanvas()
    {
        var (_, bus) = Start();

        Assert.False(bus.TriggerLightPenAtVisiblePixel(-1, 10));
        Assert.False(bus.TriggerLightPenAtVisiblePixel(10, Vic20Bus.CanvasHeight));
    }

    [Trait("Category", "Slow")]
    [Vic20InputProgramFact]
    public void Paddle_ShouldMoveTheMarkerAndPressTheFireLine()
    {
        var (machine, bus) = Start();
        (byte X, byte Y)[] axes = [(0, 0), (12, 24), (100, 130), (255, 255), (60, 200), (11, 11)];
        var report = new List<string>();

        foreach (var (x, y) in axes)
        {
            bus.SetPaddle(1, new PaddleState(x, y, false));
            machine.Run(4 * Frame, CancellationToken.None);

            var marker = FindMarker(bus, 0x2B);
            var expected = (x / 12, y / 12);
            report.Add($"POT=({x},{y}) $9008/9={bus.Read(0x9008)}/{bus.Read(0x9009)} oczekiwana komórka={expected} znaleziona={(marker is { } m ? $"({m.Column},{m.Row})" : "brak")}");
            Assert.True(marker is { } found && (found.Column, found.Row) == expected, string.Join(Environment.NewLine, report) + Environment.NewLine + Describe(machine, bus));
        }

        Assert.Equal(JoystickButtons.None, bus.GetJoystick(1) & JoystickButtons.Fire);
        bus.SetPaddle(1, new PaddleState(30, 30, true));
        Assert.Equal(JoystickButtons.Fire, bus.GetJoystick(1) & JoystickButtons.Fire);   // przycisk paddle to linia Fire
        Assert.Equal(0u, bus.Read(0x911F) & 0x20u);                                       // PA5 niski
    }

    [Vic20InputProgramFact]
    public void Mouse1351_ShouldMoveThePaddleMarkerLikeThePotValues()
    {
        var (machine, bus) = Start();
        var mouse = new C64Mouse1351();
        var mapper = new C64MouseDeltaMapper();
        var report = new List<string>();

        foreach (var (hostDx, hostDy) in new (double, double)[] { (6, 4), (9, 7), (14, 3), (5, 10), (12, 12) })
        {
            var (dx, dy) = mapper.Map(hostDx, hostDy, 2.31, 2.89);
            var state = mouse.Move(dx, dy);
            bus.SetPaddle(1, state);
            machine.Run(4 * Frame, CancellationToken.None);

            var marker = FindMarker(bus, 0x2B);
            var expected = (state.X / 12, state.Y / 12);
            report.Add($"mysz licznik=({mouse.CounterX},{mouse.CounterY}) POT=({state.X},{state.Y}) oczekiwana komórka={expected} znaleziona={(marker is { } m ? $"({m.Column},{m.Row})" : "brak")}");
            Assert.True(marker is { } found && (found.Column, found.Row) == expected, string.Join(Environment.NewLine, report) + Environment.NewLine + Describe(machine, bus));
        }
    }

    [Vic20InputProgramFact]
    public void PaddleState_ShouldReachVicRegistersWithoutAProgram()
    {
        var bus = NewBus();

        bus!.SetPaddle(1, new PaddleState(0x24, 0x68, false));
        bus.SetPaddle(2, new PaddleState(0x9A, 0xDC, true)); // port 2 to alias jedynego portu

        Assert.Equal(0x9A, bus.Read(0x9008));
        Assert.Equal(0xDC, bus.Read(0x9009));
        Assert.True(bus.GetPaddle(1).Button);
        Assert.Throws<ArgumentOutOfRangeException>(() => bus.SetPaddle(3, PaddleState.Disconnected));
    }

    [Vic20InputProgramFact]
    public void LightPen_ShouldUseOriginUnitsAndStayInsideTheCanvas()
    {
        var bus = NewBus();
        bus!.Write(0x9000, 12);
        bus.Write(0x9001, 38);
        bus.Write(0x9002, 22);        // 22 kolumny
        bus.Write(0x9003, 23 << 1);   // 23 wiersze
        ((WpfApp4.Emu.Abstractions.IDevice)bus).Advance(3 * Vic6560.PalCyclesPerLine * Vic6560.PalRasterLines); // kilka klatek ustala rozmiar obszaru znaków

        Assert.True(bus.TriggerLightPenAtVisiblePixel(Vic20Bus.CanvasWidth / 2, Vic20Bus.CanvasHeight / 2));
        Assert.InRange(bus.Vic.LightPenX, 12, 255);
        Assert.InRange(bus.Vic.LightPenY, 38, 255);
    }
}
