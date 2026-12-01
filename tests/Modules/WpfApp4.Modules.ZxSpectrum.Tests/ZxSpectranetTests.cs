using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfApp4.Emu.Machines.ZxSpectrum;
using Xunit;
using Xunit.Abstractions;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>
/// The Spectranet card: paged memory, CPLD ports, AM29F010 flash and the W5100. Behaviour as in
/// docs/emulation/spectranet.md (Fuse peripherals/spectranet.c read for behaviour; AM29F010 and W5100 data sheets).
/// </summary>
public sealed class ZxSpectranetTests(ITestOutputHelper output)
{
    private const int Page = 0x1000;
    private static readonly ZxSpectrumModel Spectrum48 = ZxSpectrumModel.FindById("zx48")!;

    private static (ZxBus Bus, ZxSpectranet Card) Create(Func<IPAddress, bool>? isBlocked = null)
    {
        byte[] flash = new byte[ZxSpectranet.FlashLength];
        Array.Fill(flash, (byte)0xFF);
        for (int page = 0; page < 32; page++) flash[page * Page] = (byte)(0x40 + page); // a marker in each page
        ZxUla ula = new(Spectrum48.FrameTStates);
        byte[] rom = new byte[Spectrum48.RomSizeBytes];
        rom[0] = 0xF3;
        ZxBus bus = new(Spectrum48, new ZxMemory(Spectrum48, rom), ula, new ZxKeyboard(ula), new ZxTapeDeck());
        ZxSpectranet card = new(flash, new ZxW5100(isBlocked ?? (static _ => false)));
        bus.Spectranet = card;
        bus.Reset();
        return (bus, card);
    }

    [Fact]
    public void AfterReset_TheCardHidesTheRom_WithFixedPagesAndNothingInTheWindows()
    {
        (ZxBus bus, ZxSpectranet card) = Create();

        Assert.True(card.IsPaged);
        Assert.Equal(0x40, bus.Read(0x0000)); // flash page 0
        Assert.Equal(0xFF, bus.Read(0x1000));
        bus.Write(0x1000, 0x12);
        Assert.Equal(0xFF, bus.Read(0x1000));
        bus.Write(0x3000, 0x34); // RAM page $C0 is always at $3000
        Assert.Equal(0x34, bus.Read(0x3000));
    }

    [Fact]
    public void PagePorts_PutFlashAndRamIntoTheTwoWindows()
    {
        (ZxBus bus, _) = Create();

        bus.Out(0x003B, 0x01);
        bus.Out(0x013B, 0xC0);
        Assert.Equal(0x41, bus.Read(0x1000));
        bus.Write(0x3005, 0x99);
        Assert.Equal(0x99, bus.Read(0x2005)); // the same RAM page through window B

        bus.Out(0x013B, 0x02);
        Assert.Equal(0x42, bus.Read(0x2000));
    }

    [Fact]
    public void Fetches_PageTheCardOutAfter007C_AndInBefore0008And3FF8()
    {
        (ZxBus bus, ZxSpectranet card) = Create();

        card.BeforeOpcodeFetch(0x007C);
        Assert.True(card.IsPaged); // out only after the opcode was read
        card.AfterOpcodeFetch(0x007C);
        Assert.False(card.IsPaged);
        Assert.Equal(0xF3, bus.Read(0x0000));

        card.BeforeOpcodeFetch(0x0010);
        card.BeforeOpcodeFetch(0x3FF7);
        Assert.False(card.IsPaged);
        card.BeforeOpcodeFetch(0x3FFA);
        Assert.True(card.IsPaged);
        card.AfterOpcodeFetch(0x007C);
        card.BeforeOpcodeFetch(0x0008);
        Assert.True(card.IsPaged);
    }

    [Fact]
    public void ControlPort_PagesInAndOutOnlyWhatItPagedIn_AndReadsBack()
    {
        (ZxBus bus, ZxSpectranet card) = Create();

        bus.Out(0x033B, 0x00);
        Assert.True(card.IsPaged); // paged by reset, not by this port

        card.AfterOpcodeFetch(0x007C);
        bus.Out(0x033B, 0x01);
        Assert.True(card.IsPaged);
        bus.Out(0x033B, 0x00);
        Assert.False(card.IsPaged);

        bus.Out(0x00FE, 0x05);
        bus.Out(0x033B, 0x88);
        Assert.Equal(0x0D, bus.In(0x033B)); // border 5, trap active, bit 7 stored as 1 reads as 0
        bus.Out(0x033B, 0x00);
        Assert.Equal(0x85, bus.In(0x033B));
        Assert.Equal(0x03, bus.In(0x023B)); // CPLD version
    }

    [Fact]
    public void ProgrammableTrap_RaisesNmi_AndAReadOfItsPortStartsAtTheLowByteAgain()
    {
        (ZxBus bus, ZxSpectranet card) = Create();
        int nmis = 0;
        card.RaiseNmi = () => nmis++;

        bus.Out(0x023B, 0x99); // a stray low byte
        _ = bus.In(0x023B);    // progtrap.asm: reading resets the low/high switch
        bus.Out(0x023B, 0x34);
        bus.Out(0x023B, 0x12);
        card.BeforeOpcodeFetch(0x1234);
        Assert.Equal(0, nmis); // not active yet

        card.AfterOpcodeFetch(0x007C);
        bus.Out(0x033B, 0x08);
        card.BeforeOpcodeFetch(0x1234);
        Assert.Equal(1, nmis);
        Assert.False(card.IsPaged); // the trapped instruction still comes from the ROM

        card.BeforeOpcodeFetch(0x0066); // the CPU has accepted the NMI
        Assert.True(card.IsPaged); // otherwise the ROM's handler runs, which resets the machine
    }

    [Fact]
    public void AnOrdinaryJumpTo0066_DoesNotPageTheCardIn()
    {
        (_, ZxSpectranet card) = Create();
        card.AfterOpcodeFetch(0x007C);

        card.BeforeOpcodeFetch(0x0066);

        Assert.False(card.IsPaged);
    }

    [Fact]
    public void NmiButton_RaisesNmi_AndTheCardPagesInWhenTheCpuAcceptsIt()
    {
        (_, ZxSpectranet card) = Create();
        int nmis = 0;
        card.RaiseNmi = () => nmis++;
        card.AfterOpcodeFetch(0x007C);

        card.PressNmi();
        Assert.Equal(1, nmis);
        card.BeforeOpcodeFetch(0x0066);

        Assert.True(card.IsPaged);
    }

    /// <summary>The command sequences of the AM29F010 data sheet, written through window B as the card's software does.</summary>
    private static void FlashCommand(ZxBus bus, byte command)
    {
        bus.Out(0x013B, 0x01);
        bus.Write(0x2555, 0xAA);
        bus.Write(0x22AA, 0x55);
        bus.Write(0x2555, command);
    }

    [Fact]
    public void Flash_ProgramsByClearingBits_AndErasesASectorOf16K()
    {
        (ZxBus bus, ZxSpectranet card) = Create();

        bus.Out(0x013B, 0x04);
        bus.Write(0x2010, 0x00);
        Assert.Equal(0xFF, bus.Read(0x2010)); // a write without the command sequence does nothing

        FlashCommand(bus, 0xA0);
        bus.Out(0x013B, 0x04);
        bus.Write(0x2010, 0x5A);
        Assert.Equal(0x5A, bus.Read(0x2010));
        FlashCommand(bus, 0xA0);
        bus.Out(0x013B, 0x04);
        bus.Write(0x2010, 0xF0);
        Assert.Equal(0x50, bus.Read(0x2010)); // programming cannot set a bit again
        Assert.True(card.IsFlashModified);

        FlashCommand(bus, 0x80);
        bus.Write(0x2555, 0xAA);
        bus.Write(0x22AA, 0x55);
        bus.Out(0x013B, 0x04); // sector 1 = pages 4-7
        bus.Write(0x2000, 0x30);
        Assert.Equal(0xFF, bus.Read(0x2010));
        Assert.Equal(0xFF, bus.Read(0x2000));
        bus.Out(0x013B, 0x01);
        Assert.Equal(0x41, bus.Read(0x2000)); // sector 0 is untouched
    }

    [Fact]
    public void Flash_ResetCommandAbandonsASequence()
    {
        (ZxBus bus, _) = Create();
        bus.Out(0x013B, 0x01);
        bus.Write(0x2555, 0xAA);
        bus.Write(0x2000, 0xF0);
        bus.Write(0x22AA, 0x55);
        bus.Write(0x2555, 0xA0);
        bus.Write(0x2001, 0x00);

        Assert.Equal(0xFF, bus.Read(0x2001));
    }

    // --- W5100, through the paged memory: page $40 + n holds addresses n * $1000 ---

    private const int Socket0 = 0x0400;

    private static void Poke(ZxBus bus, int address, params byte[] values)
    {
        foreach (byte value in values)
        {
            bus.Out(0x003B, (byte)(0x40 + (address >> 12)));
            bus.Write((uint)(0x1000 + (address & 0xFFF)), value);
            address++;
        }
    }

    private static byte Peek(ZxBus bus, int address)
    {
        bus.Out(0x003B, (byte)(0x40 + (address >> 12)));
        return bus.Read((uint)(0x1000 + (address & 0xFFF)));
    }

    private static int Peek16(ZxBus bus, int address) => Peek(bus, address) << 8 | Peek(bus, address + 1);

    private static async Task WaitForAsync(ZxSpectranet card, Func<bool> reached)
    {
        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
        while (!reached())
        {
            card.Network.Poll();
            await Task.Delay(5, timeout.Token);
        }
    }

    private static void Open(ZxBus bus, byte mode, IPEndPoint target)
    {
        Poke(bus, Socket0, mode);
        Poke(bus, Socket0 + 0x01, 0x01); // OPEN
        Poke(bus, Socket0 + 0x0C, target.Address.GetAddressBytes());
        Poke(bus, Socket0 + 0x10, (byte)(target.Port >> 8), (byte)target.Port);
    }

    private static void Send(ZxBus bus, byte[] data)
    {
        int write = Peek16(bus, Socket0 + 0x24);
        for (int index = 0; index < data.Length; index++) Poke(bus, 0x4000 + ((write + index) & 0x7FF), data[index]);
        write += data.Length;
        Poke(bus, Socket0 + 0x24, (byte)(write >> 8), (byte)write);
        Poke(bus, Socket0 + 0x01, 0x20); // SEND
    }

    private static byte[] Receive(ZxBus bus, int count)
    {
        int read = Peek16(bus, Socket0 + 0x28);
        byte[] data = new byte[count];
        for (int index = 0; index < count; index++) data[index] = Peek(bus, 0x6000 + ((read + index) & 0x7FF));
        read += count;
        Poke(bus, Socket0 + 0x28, (byte)(read >> 8), (byte)read);
        Poke(bus, Socket0 + 0x01, 0x40); // RECV
        return data;
    }

    [Fact]
    public async Task W5100_Tcp_ConnectsSendsAndReceives_AndSeesTheServerClose()
    {
        (ZxBus bus, ZxSpectranet card) = Create();
        using TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        Open(bus, 0x01, (IPEndPoint)server.LocalEndpoint);
        Assert.Equal(0x13, Peek(bus, Socket0 + 0x03)); // SOCK_INIT
        Assert.Equal(0x0800, Peek16(bus, Socket0 + 0x20)); // TX free

        Poke(bus, Socket0 + 0x01, 0x04); // CONNECT
        Assert.Equal(0, Peek(bus, Socket0 + 0x01)); // the command register clears itself
        await WaitForAsync(card, () => Peek(bus, Socket0 + 0x03) == 0x17);
        Assert.Equal(0x01, Peek(bus, Socket0 + 0x02)); // CON
        Poke(bus, Socket0 + 0x02, 0x01);
        Assert.Equal(0, Peek(bus, Socket0 + 0x02));
        using TcpClient accepted = await server.AcceptTcpClientAsync();

        Send(bus, "ping"u8.ToArray());
        await WaitForAsync(card, () => (Peek(bus, Socket0 + 0x02) & 0x10) != 0); // SEND_OK
        byte[] received = new byte[4];
        await accepted.GetStream().ReadExactlyAsync(received);
        Assert.Equal("ping"u8.ToArray(), received);
        Assert.Equal(0x0800, Peek16(bus, Socket0 + 0x20));

        await accepted.GetStream().WriteAsync("pong!"u8.ToArray());
        await WaitForAsync(card, () => Peek16(bus, Socket0 + 0x26) == 5);
        Assert.Equal("pong!", Encoding.ASCII.GetString(Receive(bus, 5)));
        Assert.Equal(0, Peek16(bus, Socket0 + 0x26));

        accepted.Close();
        await WaitForAsync(card, () => Peek(bus, Socket0 + 0x03) == 0x1C); // CLOSE_WAIT
        Poke(bus, Socket0 + 0x01, 0x10); // CLOSE
        Assert.Equal(0, Peek(bus, Socket0 + 0x03));
    }

    /// <summary>
    /// The card's F_recv (rom/w5100_rxtx.asm, "check for RST condition") waits for RECV or DISCON alone, so a reset
    /// reported as a timeout leaves the program waiting for ever.
    /// </summary>
    [Fact]
    public async Task W5100_Tcp_AResetByTheServer_RaisesTheDisconnectInterrupt()
    {
        (ZxBus bus, ZxSpectranet card) = Create();
        using TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        Open(bus, 0x01, (IPEndPoint)server.LocalEndpoint);
        Poke(bus, Socket0 + 0x01, 0x04);
        await WaitForAsync(card, () => Peek(bus, Socket0 + 0x03) == 0x17);
        using TcpClient accepted = await server.AcceptTcpClientAsync();
        Poke(bus, Socket0 + 0x02, 0x1F);

        accepted.Client.LingerState = new LingerOption(true, 0); // a reset, as from a killed server
        accepted.Client.Close(); // TcpClient.Close would shut the connection down first
        await WaitForAsync(card, () => Peek(bus, Socket0 + 0x03) == 0x00);

        Assert.Equal(0x02, Peek(bus, Socket0 + 0x02));
    }

    [Fact]
    public async Task W5100_Udp_PrefixesEachDatagramWithItsSender_AndIgnoresStrangers()
    {
        (ZxBus bus, ZxSpectranet card) = Create();
        using UdpClient server = new(new IPEndPoint(IPAddress.Loopback, 0));
        using UdpClient stranger = new(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
        IPEndPoint target = (IPEndPoint)server.Client.LocalEndPoint!;
        Open(bus, 0x02, target);
        Assert.Equal(0x22, Peek(bus, Socket0 + 0x03)); // SOCK_UDP

        Send(bus, "query"u8.ToArray());
        UdpReceiveResult query = await server.ReceiveAsync();
        Assert.Equal("query"u8.ToArray(), query.Buffer);

        await stranger.SendAsync("spoof"u8.ToArray(), new IPEndPoint(IPAddress.Loopback, query.RemoteEndPoint.Port));
        await server.SendAsync("answer"u8.ToArray(), query.RemoteEndPoint);
        await WaitForAsync(card, () => Peek16(bus, Socket0 + 0x26) > 0);

        byte[] header = Receive(bus, 8);
        Assert.Equal(new byte[] { 127, 0, 0, 1, (byte)(target.Port >> 8), (byte)target.Port, 0, 6 }, header);
        Assert.Equal("answer", Encoding.ASCII.GetString(Receive(bus, 6)));
    }

    [Fact]
    public async Task W5100_RefusesABlockedTarget_AndListening()
    {
        (ZxBus bus, ZxSpectranet card) = Create(static address => IPAddress.IsLoopback(address));
        using TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        Open(bus, 0x01, (IPEndPoint)server.LocalEndpoint);
        Poke(bus, Socket0 + 0x01, 0x04);
        Assert.Equal(0, Peek(bus, Socket0 + 0x03));
        Assert.Equal(0x08, Peek(bus, Socket0 + 0x02)); // TIMEOUT
        Assert.False(server.Pending());

        using UdpClient udpServer = new(new IPEndPoint(IPAddress.Loopback, 0));
        Poke(bus, Socket0 + 0x02, 0x1F);
        Open(bus, 0x02, (IPEndPoint)udpServer.Client.LocalEndPoint!);
        Send(bus, "no"u8.ToArray());
        Assert.Equal(0x08, Peek(bus, Socket0 + 0x02));
        await Task.Delay(50);
        card.Network.Poll();
        Assert.Equal(0, udpServer.Available);

        Poke(bus, Socket0 + 0x02, 0x1F);
        Poke(bus, Socket0, 0x01);
        Poke(bus, Socket0 + 0x01, 0x01);
        Poke(bus, Socket0 + 0x01, 0x02); // LISTEN
        Assert.Equal(0, Peek(bus, Socket0 + 0x03));
        Assert.Equal(0x08, Peek(bus, Socket0 + 0x02));
    }

    [Fact]
    public void W5100_KeepsTheCommonRegisters_UntilASoftwareReset()
    {
        (ZxBus bus, _) = Create();
        Poke(bus, 0x000F, 192, 168, 1, 20); // our IP: remembered only, the traffic uses Windows sockets
        Assert.Equal(192, Peek(bus, 0x000F));
        Assert.Equal(0x55, Peek(bus, 0x001A)); // 2 KB per socket

        Poke(bus, 0x0000, 0x80);

        Assert.Equal(0, Peek(bus, 0x000F));
    }

    private static byte[] LocalRom(string name)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string path = Path.Combine(dir.FullName, "roms", "zxspectrum", name);
            if (File.Exists(path)) return File.ReadAllBytes(path);
        }

        throw new FileNotFoundException(name);
    }

    /// <summary>
    /// The card's own firmware: it shows its banner, starts BASIC through a programmable trap and leaves the machine
    /// at the Sinclair copyright line.
    /// </summary>
    [ZxRomFact("zx-spectrum.rom", "spectranet.rom")]
    public void RealFirmware_BootsAndHandsOverToBasic()
    {
        ZxInterface1Tests.Spectrum spectrum = new(LocalRom("zx-spectrum.rom"));
        using ZxSpectranet card = new(LocalRom("spectranet.rom"), new ZxW5100(static _ => true));
        spectrum.Bus.Spectranet = card;
        spectrum.Reset();

        spectrum.RunFrames(40 * 50);
        string screen = spectrum.ReadScreen();
        output.WriteLine(screen);

        Assert.Contains("1982 Sinclair Research", screen, StringComparison.Ordinal);
        Assert.False(card.IsPaged);
    }

    // --- The card's socket library, called from a program in RAM as its own programs do ---

    private const ushort Code = 0x8000, Address = 0x8100, SockInfo = 0x8110, Message = 0x8120;
    private const ushort Result = 0x9000, Reply = 0x9010;
    // include/spectranet.inc: the jump table, reached through HLCALL ($3FFA) or IXCALL ($3FFD).
    private const ushort SocketCall = 0x3E00, CloseCall = 0x3E03, ConnectCall = 0x3E0F, SendCall = 0x3E12,
        RecvCall = 0x3E15, SendToCall = 0x3E18, RecvFromCall = 0x3E1B;

    private sealed class Z80Program
    {
        private readonly List<byte> _bytes = [];
        private readonly List<int> _failJumps = [];

        public Z80Program Emit(params byte[] bytes)
        {
            _bytes.AddRange(bytes);
            return this;
        }

        public Z80Program Word(byte opcode, ushort value) => Emit(opcode, (byte)value, (byte)(value >> 8));
        public Z80Program LoadFd() => Word(0x3A, Result); // LD A,(fd)
        public Z80Program StoreCount() => Emit(0xED, 0x43).Emit(unchecked((byte)(Result + 2)), (byte)((Result + 2) >> 8)); // LD (count),BC
        public Z80Program HlCall(ushort routine) => Word(0x21, routine).Word(0xCD, 0x3FFA);
        public Z80Program IxCall(ushort routine) => Emit(0xDD).Word(0x21, routine).Word(0xCD, 0x3FFD);

        public Z80Program FailOnCarry()
        {
            _failJumps.Add(_bytes.Count + 1);
            return Word(0xDA, 0); // JP C,fail
        }

        public byte[] Finish()
        {
            Emit(0x3E, 0xA5).Word(0x32, Result + 3).Emit(0x18, 0xFE); // done: $A5, then spin
            int fail = Code + _bytes.Count;
            Word(0x32, Result + 1).Emit(0x3E, 0xEE).Word(0x32, Result + 3).Emit(0x18, 0xFE); // error number and $EE
            foreach (int at in _failJumps) (_bytes[at], _bytes[at + 1]) = ((byte)fail, (byte)(fail >> 8));
            return [.. _bytes];
        }
    }

    private static void Load(ZxInterface1Tests.Spectrum spectrum, ushort at, params byte[] data)
    {
        for (int index = 0; index < data.Length; index++) spectrum.Bus.Write((uint)(at + index), data[index]);
    }

    private static ZxInterface1Tests.Spectrum Boot(ZxSpectranet card)
    {
        ZxInterface1Tests.Spectrum spectrum = new(LocalRom("zx-spectrum.rom"));
        spectrum.Bus.Spectranet = card;
        spectrum.Reset();
        spectrum.RunFrames(40 * 50);
        Load(spectrum, Result, new byte[0x200]);
        return spectrum;
    }

    private async Task RunProgramAsync(ZxInterface1Tests.Spectrum spectrum, byte[] program)
    {
        Load(spectrum, Code, program);
        ((WpfApp4.Emu.Abstractions.Debugging.IDebuggableCpu)spectrum.Machine.Cpu).SetRegister("SP", 0x7FF0);
        ((WpfApp4.Emu.Abstractions.Debugging.IDebuggableCpu)spectrum.Machine.Cpu).SetRegister("PC", Code);
        for (int frame = 0; frame < 3_000 && spectrum.Bus.Read(Result + 3) == 0; frame++)
        {
            spectrum.RunFrames(1);
            await Task.Delay(1); // the server on this computer answers in real time
        }

        output.WriteLine($"done={spectrum.Bus.Read(Result + 3):X2} error={spectrum.Bus.Read(Result + 1):X2}");
        Assert.Equal(0xA5, spectrum.Bus.Read(Result + 3));
    }

    private static string ReadReply(ZxInterface1Tests.Spectrum spectrum)
    {
        int length = spectrum.Bus.Read(Result + 2);
        return Encoding.ASCII.GetString([.. Enumerable.Range(0, length).Select(index => spectrum.Bus.Read((uint)(Reply + index)))]);
    }

    [ZxRomFact("zx-spectrum.rom", "spectranet.rom")]
    public async Task RealFirmware_TalksTcpWithAServer()
    {
        using ZxSpectranet card = new(LocalRom("spectranet.rom"), new ZxW5100(static _ => false));
        ZxInterface1Tests.Spectrum spectrum = Boot(card);
        using TcpListener server = new(IPAddress.Loopback, 0);
        server.Start();
        int port = ((IPEndPoint)server.LocalEndpoint).Port;
        Task<byte[]> served = Task.Run(async () =>
        {
            using TcpClient client = await server.AcceptTcpClientAsync();
            byte[] request = new byte[4];
            await client.GetStream().ReadExactlyAsync(request);
            await client.GetStream().WriteAsync("SPECTRANET-TCP-OK"u8.ToArray());
            await Task.Delay(500);
            return request;
        });
        Load(spectrum, Address, 127, 0, 0, 1);
        Load(spectrum, Message, "ping"u8.ToArray());

        await RunProgramAsync(spectrum, new Z80Program()
            .Emit(0x0E, 0x01).HlCall(SocketCall).FailOnCarry().Word(0x32, Result) // C = SOCK_STREAM
            .LoadFd().Word(0x11, Address).Word(0x01, (ushort)port).HlCall(ConnectCall).FailOnCarry()
            .LoadFd().Word(0x11, Message).Word(0x01, 4).HlCall(SendCall).FailOnCarry()
            .LoadFd().Word(0x11, Reply).Word(0x01, 64).HlCall(RecvCall).FailOnCarry().StoreCount()
            .LoadFd().HlCall(CloseCall)
            .Finish());

        Assert.Equal("ping"u8.ToArray(), await served.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("SPECTRANET-TCP-OK", ReadReply(spectrum));
    }

    [ZxRomFact("zx-spectrum.rom", "spectranet.rom")]
    public async Task RealFirmware_ExchangesUdpDatagrams()
    {
        using ZxSpectranet card = new(LocalRom("spectranet.rom"), new ZxW5100(static _ => false));
        ZxInterface1Tests.Spectrum spectrum = Boot(card);
        using UdpClient server = new(new IPEndPoint(IPAddress.Loopback, 0));
        int port = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        Task<byte[]> served = Task.Run(async () =>
        {
            UdpReceiveResult request = await server.ReceiveAsync();
            await server.SendAsync("SPECTRANET-UDP-OK"u8.ToArray(), request.RemoteEndPoint);
            return request.Buffer;
        });
        // The library's sockinfo (z88dk/socklib/sendto_callee.asm): remote address, remote port, local port.
        Load(spectrum, SockInfo, 127, 0, 0, 1, (byte)port, (byte)(port >> 8), 0, 0);
        Load(spectrum, Message, "ping"u8.ToArray());

        await RunProgramAsync(spectrum, new Z80Program()
            .Emit(0x0E, 0x02).HlCall(SocketCall).FailOnCarry().Word(0x32, Result) // C = SOCK_DGRAM
            .LoadFd().Word(0x21, SockInfo).Word(0x11, Message).Word(0x01, 4).IxCall(SendToCall).FailOnCarry()
            .LoadFd().Word(0x21, 0x9100).Word(0x11, Reply).Word(0x01, 64).IxCall(RecvFromCall).FailOnCarry().StoreCount()
            .LoadFd().HlCall(CloseCall)
            .Finish());

        Assert.Equal("ping"u8.ToArray(), await served.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal("SPECTRANET-UDP-OK", ReadReply(spectrum));
    }
}
