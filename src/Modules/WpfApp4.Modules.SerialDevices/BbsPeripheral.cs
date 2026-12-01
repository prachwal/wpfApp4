using System.Text;
using WpfApp4.Services;

namespace WpfApp4.Modules.SerialDevices;

/// <summary>
/// A small text bulletin board at the far end of the cable. It stays silent until the computer sends a byte (a caller pressing
/// RETURN: nothing listens on the cable when the device is plugged in, so an earlier greeting would be lost), then asks for a
/// name, offers a menu (leave a message, information, exit) and answers line by line in ASCII with CR LF. Messages are shown back
/// and not saved. It does not echo what the computer sends, as a host that expects the terminal to echo locally. After "Exit" it
/// is silent again until the next key. Ported from the BBS of prachwal/c64print, which served the same dialogue over TCP.
/// </summary>
public sealed class BbsPeripheral : ISerialPeripheral
{
    public const int Capacity = 64 * 1024;
    private const int MaxLine = 512;
    private const int MaxName = 24;
    private const int MaxMessage = 240;

    private enum Step { Idle, Name, Menu, Message }

    private readonly Queue<byte> _output = new();
    private readonly StringBuilder _line = new();
    private Step _step = Step.Idle;
    private string _name = "Guest";
    private bool _swallowLf;

    public string Status => _step switch { Step.Idle => "idle", Step.Name => "login", _ => $"online: {_name}" };

    public void Receive(byte value)
    {
        if (_step == Step.Idle)
        {
            Greet(); // the byte that woke the board is not part of the answer
            return;
        }

        if (_swallowLf)
        {
            _swallowLf = false;
            if (value == 10) return;
        }
        if (value is 10 or 13)
        {
            _swallowLf = value == 13;
            EndOfLine();
        }
        else if (value is >= 32 and <= 126)
        {
            _line.Append((char)value);
            if (_line.Length >= MaxLine) EndOfLine();
        }
    }

    public bool TryRead(out byte value) => _output.TryDequeue(out value);

    public void Dispose() => _output.Clear();

    private void EndOfLine()
    {
        string line = _line.ToString();
        _line.Clear();
        switch (_step)
        {
            case Step.Name:
                _name = line.Trim();
                if (_name.Length > MaxName) _name = _name[..MaxName];
                if (_name.Length == 0) _name = "Guest";
                ShowMenu();
                break;
            case Step.Message:
                Send($"Message received: {(line.Length > MaxMessage ? line[..MaxMessage] : line)}\r\n");
                ShowMenu();
                break;
            default:
                Choose(line.Trim());
                break;
        }
    }

    private void Choose(string choice)
    {
        switch (choice)
        {
            case "1":
                _step = Step.Message;
                Send("Message: ");
                break;
            case "2":
                Send("WpfApp4 Local BBS\r\nA tiny demonstration board. Messages are not saved.\r\n");
                ShowMenu();
                break;
            case "3":
                Send("Goodbye!\r\n");
                _step = Step.Idle;
                break;
            default:
                Send("Please choose 1, 2, or 3.\r\n");
                ShowMenu();
                break;
        }
    }

    private void Greet()
    {
        _step = Step.Name;
        _line.Clear();
        _swallowLf = false;
        Send("*** WpfApp4 Local BBS ***\r\nWelcome, traveler!\r\nName: ");
    }

    private void ShowMenu()
    {
        _step = Step.Menu;
        Send($"\r\nHello, {_name}.\r\n1. Leave a message\r\n2. Information\r\n3. Exit\r\nChoice: ");
    }

    private void Send(string text)
    {
        foreach (byte value in Encoding.ASCII.GetBytes(text))
            if (_output.Count < Capacity) _output.Enqueue(value);
    }
}

public sealed class BbsPeripheralFactory : ISerialPeripheralFactory
{
    public string Id => "bbs";

    public string NameKey => "Serial_Device_Bbs";

    public ISerialPeripheral Create() => new BbsPeripheral();
}
