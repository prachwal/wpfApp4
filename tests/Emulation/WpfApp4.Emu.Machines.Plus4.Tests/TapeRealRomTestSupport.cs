using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Console;
using WpfApp4.Emu.Runtime;

namespace WpfApp4.Emu.Machines.Plus4.Tests;

internal static class TapeRealRomTestSupport
{
    private static string Screen(IMachineDisplay display)
    {
        var cells = display.TextCells;
        var text = new StringBuilder();
        for (var index = 0; index < cells.Length; index++)
        {
            var code = cells[index] & 0x7F;
            text.Append(code switch { 0 => '@', >= 1 and <= 26 => (char)('A' + code - 1), >= 32 and <= 63 => (char)code, _ => '.' });
            if ((index + 1) % display.Columns == 0) text.AppendLine();
        }
        return text.ToString();
    }

    private static void Type(Machine machine, IConsoleEndpoint keys, string text)
    {
        foreach (var character in text)
        {
            while (!keys.TryEnqueueInput((byte)character)) machine.Run(20_000, CancellationToken.None);
            machine.Run(120_000, CancellationToken.None);
        }
    }

    private static string WaitForFreshReady(Machine machine, IMachineDisplay display, string screen)
    {
        var readyWasCleared = !screen.Contains("READY.", StringComparison.Ordinal);
        for (var cycle = 0; cycle < 40_000_000; cycle += 250_000)
        {
            machine.Run(250_000, CancellationToken.None);
            screen = Screen(display);
            if (!screen.Contains("READY.", StringComparison.Ordinal)) readyWasCleared = true;
            else if (readyWasCleared) return screen;
        }
        return screen;
    }

    public static void RoundTrip(Machine machine, IReadOnlyDictionary<string, IDevice> devices, Func<uint, byte> read, Action<int, byte[]> loadRam, int start, string saveMarker, string loadMarker, int? endExclusive = null)
    {
        var keys = (IConsoleEndpoint)devices["keyboard"];
        var display = (IMachineDisplay)machine.Bus;
        var deck = (ICassetteDeck)devices["cassette"];
        var path = Path.Combine(Path.GetTempPath(), $"cbm-tape-{Guid.NewGuid():N}.tap");
        try
        {
            deck.Insert(path, writable: true);
            machine.Run(3_000_000, CancellationToken.None);
            Type(machine, keys, "10 PRINT\"TAPE OK\"\r");
            machine.Run(1_000_000, CancellationToken.None);

            Type(machine, keys, "SAVE\"MYPROG\"\r");
            var screen = Screen(display);
            for (var cycle = 0; cycle < 5_000_000 && !screen.Contains(saveMarker, StringComparison.Ordinal); cycle += 25_000)
            {
                machine.Run(25_000, CancellationToken.None);
                screen = Screen(display);
            }
            Assert.True(screen.Contains(saveMarker, StringComparison.Ordinal), $"SAVE prompt missing: PC={machine.Cpu.ProgramCounter:X4}; screen={screen}");
            Assert.Equal(CassetteMode.Stopped, deck.Mode);
            deck.Record();
            screen = WaitForFreshReady(machine, display, screen);
            Assert.Contains("READY.", screen);
            deck.Stop();

            var end = endExclusive ?? (read(0x2D) | (read(0x2E) << 8));
            Assert.InRange(end, start + 2, 0xA000);
            var saved = new byte[end - start];
            for (var index = 0; index < saved.Length; index++) saved[index] = read((uint)(start + index));
            Assert.Contains("READY.", Screen(display));
            Assert.NotEmpty(TapDeckBase.ParseTap(File.ReadAllBytes(path), allowC16: true));

            loadRam(start, Enumerable.Repeat((byte)0xFF, saved.Length).ToArray());
            deck.Rewind();
            for (var cycle = 0; deck.Mode == CassetteMode.Rewinding && cycle < 3_000_000; cycle += 100_000)
                machine.Run(100_000, CancellationToken.None);
            Assert.Equal(CassetteMode.Stopped, deck.Mode);
            Assert.Equal(TimeSpan.Zero, deck.Position);
            Type(machine, keys, "LOAD\"MYPROG\"\r");
            screen = Screen(display);
            for (var cycle = 0; cycle < 5_000_000 && !screen.Contains(loadMarker, StringComparison.Ordinal); cycle += 25_000)
            {
                machine.Run(25_000, CancellationToken.None);
                screen = Screen(display);
            }
            Assert.True(screen.Contains(loadMarker, StringComparison.Ordinal), $"LOAD prompt missing: PC={machine.Cpu.ProgramCounter:X4}; deck={deck.Mode}; PORT={read(1):X2}; screen={screen}");
            deck.Play();
            for (var cycle = 0; cycle < 40_000_000 && deck.Mode == CassetteMode.Playing; cycle += 250_000)
                machine.Run(250_000, CancellationToken.None);
            machine.Run(1_000_000, CancellationToken.None);
            screen = Screen(display);

            var loaded = new byte[saved.Length];
            for (var index = 0; index < loaded.Length; index++) loaded[index] = read((uint)(start + index));
            Assert.True(saved.AsSpan().SequenceEqual(loaded), $"{screen}\nPC={machine.Cpu.ProgramCounter:X4}; ST={read(0x90):X2}; Deck={deck.Mode} at {deck.Position}/{deck.Length}; loaded={Convert.ToHexString(loaded.AsSpan(0, Math.Min(loaded.Length, 16)))}");
            Assert.Contains("READY.", screen);
            Type(machine, keys, "RUN\r");
            machine.Run(1_000_000, CancellationToken.None);
            Assert.Contains("TAPE OK", Screen(display));
        }
        finally
        {
            if (deck.Mode == CassetteMode.Recording) deck.Stop();
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
