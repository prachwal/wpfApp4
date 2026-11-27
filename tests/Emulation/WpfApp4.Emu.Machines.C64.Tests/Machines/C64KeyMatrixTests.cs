using WpfApp4.Emu.Machines.Commodore;
using System.Text;
using WpfApp4.Emu.Machines.C64;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64KeyMatrixTests
{
    // Klawisz (row, column) jest wcisniety, gdy przy wybranym wierszu (bit 0 na PA) odpowiednia kolumna czyta 0.
    private static bool IsDown(C64Keyboard keyboard, int row, int column) => (keyboard.ReadColumns((byte)~(1 << row)) & (1 << column)) == 0;

    private static void Send(C64Keyboard keyboard, byte[] bytes)
    {
        foreach (var b in bytes) Assert.True(keyboard.TryEnqueueInput(b));
        keyboard.Advance(1000); // zaczyna pierwszy klawisz z kolejki
    }

    [Fact]
    public void SetKey_ShouldHoldKeyUntilReleased()
    {
        var keyboard = new C64Keyboard();
        keyboard.SetKey(0, 4, true); // F1
        keyboard.Advance(5_000_000);
        Assert.True(IsDown(keyboard, 0, 4));
        keyboard.SetKey(0, 4, false);
        Assert.False(IsDown(keyboard, 0, 4));
    }

    [Fact]
    public void SetKey_ShouldSupportSeveralKeysAtOnce()
    {
        var keyboard = new C64Keyboard();
        keyboard.SetKey(1, 7, true); // lewy Shift
        keyboard.SetKey(7, 5, true); // C=
        Assert.True(IsDown(keyboard, 1, 7));
        Assert.True(IsDown(keyboard, 7, 5));
    }

    [Fact]
    public void SetKey_ShouldRejectPositionsOutsideMatrix()
    {
        var keyboard = new C64Keyboard();
        Assert.Throws<ArgumentOutOfRangeException>(() => keyboard.SetKey(8, 0, true));
        Assert.Throws<ArgumentOutOfRangeException>(() => keyboard.SetKey(0, -1, true));
    }

    [Fact]
    public void Restore_ShouldRaiseEvent()
    {
        var keyboard = new C64Keyboard();
        bool? state = null;
        keyboard.RestoreChanged += pressed => state = pressed;
        keyboard.SetRestore(true);
        Assert.True(state);
    }

    [Theory]
    [InlineData(0x85, 0, 4, false)]  // F1
    [InlineData(0x89, 0, 4, true)]   // F2 = Shift+F1
    [InlineData(0x86, 0, 5, false)]  // F3
    [InlineData(0x8A, 0, 5, true)]   // F4
    [InlineData(0x87, 0, 6, false)]  // F5
    [InlineData(0x8B, 0, 6, true)]   // F6
    [InlineData(0x88, 0, 3, false)]  // F7
    [InlineData(0x8C, 0, 3, true)]   // F8
    [InlineData(0x13, 6, 3, false)]  // HOME
    [InlineData(0x93, 6, 3, true)]   // CLR = Shift+HOME
    [InlineData(0x94, 0, 0, true)]   // INST = Shift+DEL
    public void TerminalPetscii_ShouldPressFunctionAndEditKeys(int petscii, int row, int column, bool shift)
    {
        var keyboard = new C64Keyboard();
        // droga terminala: PETSCII z klawiatury -> sekwencja dla hosta -> macierz C64
        var wire = PetsciiAsciiAdapter.Encode([(byte)petscii]);
        Assert.NotEmpty(wire);
        Send(keyboard, wire);
        Assert.True(IsDown(keyboard, row, column), $"klawisz ({row},{column}) powinien byc wcisniety; wire={BitConverter.ToString(wire)} pressed={string.Join(",", Enumerable.Range(0, 64).Where(i => IsDown(keyboard, i / 8, i % 8)).Select(i => $"({i / 8},{i % 8})"))}");
        Assert.Equal(shift, IsDown(keyboard, 1, 7));
    }

    [Fact]
    public void FunctionKeySequence_ShouldNotLeakBracketOrDigitsAsKeys()
    {
        var keyboard = new C64Keyboard();
        Send(keyboard, Encoding.ASCII.GetBytes("\u001b[11~"));
        Assert.False(IsDown(keyboard, 0, 1)); // RETURN
        Assert.False(IsDown(keyboard, 7, 0)); // '1'
    }
}
