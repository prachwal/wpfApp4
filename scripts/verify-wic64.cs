#:project ../src/Emulation/WpfApp4.Emu.Machines.C64/WpfApp4.Emu.Machines.C64.csproj

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;

if (args.Length != 2)
    throw new ArgumentException("Podaj pliki PRG przykładu 02-http-get i klienta SKTP v0.24.");

await VerifyAsync(args[0], false);
await VerifyAsync(args[1], true);

static async Task VerifyAsync(string path, bool legacy)
{
    byte[] image = ReadProgram(path);
    using var listener = new TcpListener(IPAddress.Loopback, 0);
    listener.Start();

    // W RAM zmieniamy tylko adres serwera. Stała długość zachowuje adresy kodu i danych.
    string original = legacy ? "http://sktpdemo.cafeobskur.de" : "http://x.wic64.net/test/message.txt";
    string local = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
    byte[] target = Encoding.ASCII.GetBytes(local.PadRight(original.Length, 'a'));
    byte[] pattern = Encoding.ASCII.GetBytes(original);
    int replacements = 0;
    for (int p = 0; p <= image.Length - pattern.Length; p++)
    {
        if (!image.AsSpan(p, pattern.Length).SequenceEqual(pattern)) continue;
        target.CopyTo(image, p);
        replacements++;
    }
    if (replacements == 0) throw new InvalidDataException("Brak adresu serwera w wybranym programie.");

    ushort entry = legacy ? (ushort)0x08A6 : (ushort)0x0810;
    ushort success = legacy ? (ushort)0x08B6 : (ushort)0x0C6D;
    ushort response = legacy ? (ushort)0x0ED4 : (ushort)0x0CF2;
    byte[] expected = legacy ? "ABCDEFGHIJKLMNOPQRSTUVWXYZ"u8.ToArray() : [0x00, 0x61, 0xFE, 0xFF, 0x00];
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
    Task<string> request = ServeAsync(listener, expected, timeout.Token);

    var built = C64CycleMachine.Create(C64Machine.CreateTestRoms(), serialInterface: C64SerialInterface.None);
    var cpu = (IDebuggableCpu)built.Machine.Cpu;
    using var port = (C64CycleUserPortAdapter)built.Devices["userport"];
    using var device = new WiC64UserPort(port, new WiC64HttpTransport(allowLocalTargets: true));
    built.Machine.Reset();
    cpu.Step();
    for (int address = 0x0801; address < 0x8000; address++)
        built.Machine.Bus.Write((ushort)address, image[address]);
    cpu.SetRegister("PC", entry);

    while (cpu.ProgramCounter != success)
    {
        timeout.Token.ThrowIfCancellationRequested();
        long before = cpu.TotalCycles;
        cpu.Step();
        device.Advance(cpu.TotalCycles - before);
        if (device.IsBusy) await Task.Yield();
    }

    var received = new byte[expected.Length];
    for (int i = 0; i < received.Length; i++)
        received[i] = built.Machine.Bus.Read((ushort)(response + i));
    if (!received.AsSpan().SequenceEqual(expected))
        throw new InvalidDataException($"Niepoprawna odpowiedź pod ${response:X4}: {Convert.ToHexString(received)}");
    string requestLine = await request;
    string expectedPath = new Uri(Encoding.ASCII.GetString(target)).AbsolutePath;
    if (legacy) expectedPath += "/sktp.php?session=new&type=64&username=wic64test&f=wic&v=0.24";
    if (requestLine != $"GET {expectedPath} HTTP/1.1")
        throw new InvalidDataException($"Niepoprawne żądanie: {requestLine}");
    Console.WriteLine($"{(legacy ? 'W' : 'R')} PC=${success:X4} RAM=${response:X4} {Convert.ToHexString(received)} {requestLine}");
}

static async Task<string> ServeAsync(TcpListener listener, byte[] payload, CancellationToken token)
{
    using var peer = await listener.AcceptTcpClientAsync(token);
    var stream = peer.GetStream();
    using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
    string first = await reader.ReadLineAsync(token) ?? throw new EndOfStreamException();
    while (await reader.ReadLineAsync(token) is { Length: > 0 }) { }
    var header = Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {payload.Length}\r\nConnection: close\r\n\r\n");
    await stream.WriteAsync(header, token);
    await stream.WriteAsync(payload, token);
    return first;
}

static byte[] ReadProgram(string path)
{
    byte[] file = File.ReadAllBytes(path);
    if (file.Length < 3 || BinaryPrimitives.ReadUInt16LittleEndian(file) != 0x0801)
        throw new InvalidDataException("Oczekiwano PRG ładowanego pod $0801.");
    var image = new byte[65536];
    if (file[2] != ':')
    {
        file.AsSpan(2).CopyTo(image.AsSpan(0x0801));
        return image;
    }
    // Wydanie ACME visrealm dodaje rekordy Intel HEX po adresie startowym CBM.
    foreach (string line in Encoding.ASCII.GetString(file, 2, file.Length - 2).Split('\n', StringSplitOptions.RemoveEmptyEntries))
    {
        byte[] record = Convert.FromHexString(line.Trim()[1..]);
        if (record.Length != record[0] + 5 || (record.Sum(b => b) & 255) != 0)
            throw new InvalidDataException("Niepoprawny rekord Intel HEX.");
        if (record[3] == 0)
            record.AsSpan(4, record[0]).CopyTo(image.AsSpan(BinaryPrimitives.ReadUInt16BigEndian(record.AsSpan(1))));
    }
    return image;
}
