using System.Text;
using WpfApp4.Modules.SerialDevices;
using Xunit;

namespace WpfApp4.Modules.SerialDevices.Tests;

public sealed class BbsPeripheralTests
{
    private static string Drain(BbsPeripheral bbs)
    {
        var bytes = new List<byte>();
        while (bbs.TryRead(out byte value)) bytes.Add(value);
        return Encoding.ASCII.GetString([.. bytes]);
    }

    private static string Say(BbsPeripheral bbs, string text)
    {
        foreach (byte value in Encoding.Latin1.GetBytes(text)) bbs.Receive(value);
        return Drain(bbs);
    }

    /// <summary>A board whose caller has pressed RETURN and been greeted.</summary>
    private static BbsPeripheral Connected()
    {
        var bbs = new BbsPeripheral();
        Say(bbs, "\r");
        return bbs;
    }

    private static BbsPeripheral LoggedIn(string name = "Zed")
    {
        BbsPeripheral bbs = Connected();
        Say(bbs, name + "\r");
        return bbs;
    }

    [Fact]
    public void StaysQuietUntilTheComputerSendsSomething()
    {
        // Nothing listens on the cable when the device is plugged in, so a greeting sent then would be lost.
        var bbs = new BbsPeripheral();

        Assert.Equal(string.Empty, Drain(bbs));
        Assert.Equal("idle", bbs.Status);
    }

    [Fact]
    public void TheFirstByteWakesItAndItAsksForAName()
    {
        var bbs = new BbsPeripheral();

        Assert.Equal("*** WpfApp4 Local BBS ***\r\nWelcome, traveler!\r\nName: ", Say(bbs, "\r"));
        Assert.Equal(string.Empty, Drain(bbs));
    }

    [Fact]
    public void TheByteThatWakesItIsNotTheStartOfTheName()
    {
        var bbs = new BbsPeripheral();
        Say(bbs, "Q");

        Assert.Contains("Hello, Guest.", Say(bbs, "\r"));
    }

    [Fact]
    public void ANameLeadsToTheMenu()
    {
        BbsPeripheral bbs = Connected();

        Assert.Equal("\r\nHello, Zed.\r\n1. Leave a message\r\n2. Information\r\n3. Exit\r\nChoice: ", Say(bbs, "Zed\r"));
    }

    [Fact]
    public void ANameIsCutToTwentyFourPrintableCharactersAndEmptyBecomesGuest()
    {
        BbsPeripheral bbs = Connected();
        Assert.Contains("Hello, " + new string('A', 24) + ".", Say(bbs, new string('A', 40) + "\r"));

        BbsPeripheral empty = Connected();
        Assert.Contains("Hello, Guest.", Say(empty, "\r"));
    }

    [Fact]
    public void InformationShowsTextAndReturnsToTheMenu()
    {
        var bbs = LoggedIn();

        string answer = Say(bbs, "2\r");

        Assert.StartsWith("WpfApp4 Local BBS\r\nA tiny demonstration board. Messages are not saved.\r\n", answer);
        Assert.EndsWith("Choice: ", answer);
    }

    [Fact]
    public void AMessageIsAcknowledgedButNotKept()
    {
        var bbs = LoggedIn();

        Assert.Equal("Message: ", Say(bbs, "1\r"));
        string answer = Say(bbs, "HI THERE\r");

        Assert.StartsWith("Message received: HI THERE\r\n", answer);
        Assert.EndsWith("Choice: ", answer);
    }

    [Fact]
    public void AMessageIsCutAtTwoHundredFortyCharacters()
    {
        var bbs = LoggedIn();
        Say(bbs, "1\r");

        string answer = Say(bbs, new string('x', 300) + "\r");

        Assert.StartsWith("Message received: " + new string('x', 240) + "\r\n", answer);
    }

    [Fact]
    public void AnUnknownChoiceIsRefusedAndAsksAgain()
    {
        var bbs = LoggedIn();

        string answer = Say(bbs, "9\r");

        Assert.StartsWith("Please choose 1, 2, or 3.\r\n", answer);
        Assert.EndsWith("Choice: ", answer);
    }

    [Fact]
    public void ExitSaysGoodbyeAndTheNextCallerIsGreetedOnTheNextKey()
    {
        var bbs = LoggedIn();

        Assert.Equal("Goodbye!\r\n", Say(bbs, "3\r"));
        Assert.Equal("idle", bbs.Status);
        Assert.EndsWith("Welcome, traveler!\r\nName: ", Say(bbs, "\r"));
        Assert.Contains("Hello, Ann.", Say(bbs, "Ann\r"));
    }

    [Fact]
    public void ALineEndsWithCrLfOrLfAndTheLfAfterCrIsNotASecondLine()
    {
        BbsPeripheral crlf = Connected();
        string afterCrLf = Say(crlf, "Zed\r\n");
        Assert.Equal(1, afterCrLf.Split("Hello,").Length - 1);
        Assert.EndsWith("Choice: ", afterCrLf); // the LF did not answer the menu with an empty choice

        BbsPeripheral lf = Connected();
        Assert.Contains("Hello, Zed.", Say(lf, "Zed\n"));
    }

    [Fact]
    public void BytesThatAreNotPrintableAreDropped()
    {
        BbsPeripheral bbs = Connected();

        Assert.Contains("Hello, Zed.", Say(bbs, "Z\u0001eÿd\r"));
    }

    [Fact]
    public void ALineWithoutAnEndIsCutAtFiveHundredTwelveBytes()
    {
        BbsPeripheral bbs = Connected();

        // The first 512 bytes make the name (cut to 24); the rest starts the next line, which answers the menu.
        string answer = Say(bbs, new string('A', 520));
        Assert.Contains("Hello, " + new string('A', 24) + ".", answer);
    }
}
