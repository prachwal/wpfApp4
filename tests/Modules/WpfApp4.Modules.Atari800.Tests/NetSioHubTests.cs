using System.Net;
using System.Net.Sockets;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Machines.Atari800;
using WpfApp4.Modules.Atari800.Services;
using Xunit;

namespace WpfApp4.Modules.Atari800.Tests;

public sealed class NetSioHubTests
{
    // The stand-in FujiNet answers from the test thread, which a busy computer may delay past the limits of the real one.
    private static readonly TimeSpan Patient = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Handshake_AndBusTraffic_UseOnlyFirstConnectedClient()
    {
        await using var hub = new NetSioHub(0);
        using var first = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var second = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);

        await first.SendAsync(new byte[] { 0xC2 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0xC3 }, (await first.ReceiveAsync(timeout.Token)).Buffer);
        await first.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0xC7, 3 }, (await first.ReceiveAsync(timeout.Token)).Buffer);
        await second.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await second.SendAsync(new byte[] { 0x02, 99 }, address, timeout.Token);
        await first.SendAsync(new byte[] { 0xC4 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0xC5 }, (await first.ReceiveAsync(timeout.Token)).Buffer);
        await first.SendAsync(new byte[] { 0x02, 1, 2 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0x02, 1, 2 }, await hub.ReceiveAsync(timeout.Token));
        Assert.True(hub.Send(0x11, []));
        Assert.Equal(new byte[] { 0x11, 0 }, (await first.ReceiveAsync(timeout.Token)).Buffer);
        await first.SendAsync(new byte[] { 0xC0 }, address, timeout.Token);
        await first.SendAsync(new byte[] { 0xC2 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0xC3 }, (await first.ReceiveAsync(timeout.Token)).Buffer);
        await second.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0xC7, 3 }, (await second.ReceiveAsync(timeout.Token)).Buffer);
    }

    [Fact]
    public async Task Credit_IsRestoredOnlyWhenThereIsRoom()
    {
        await using var hub = new NetSioHub(0);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0xC7, 3 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        for (byte value = 0; value < 3; value++)
            await client.SendAsync(new byte[] { 0x02, value }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0xC6, 0 }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0xC4 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0xC5 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        Assert.Equal(new byte[] { 0x02, 0 }, await hub.ReceiveAsync(timeout.Token));
        Assert.Equal(new byte[] { 0x02, 1 }, await hub.ReceiveAsync(timeout.Token));
        Assert.Equal(new byte[] { 0xC7, 2 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        Assert.Equal(new byte[] { 0x02, 2 }, await hub.ReceiveAsync(timeout.Token));
    }

    [Fact]
    public async Task Transaction_ReadsAndChecksData()
    {
        await using var hub = new NetSioHub(0);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        var transaction = new NetSioTransaction(hub) { SynchronizationTimeout = Patient };
        byte[] data = new byte[3];

        Task<int> result = transaction.ExecuteAsync(0x31, 0x52, 1, 0, 0x40, data, Patient, timeout.Token);
        Assert.Equal(new byte[] { 0x11, 0 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        Assert.Equal(new byte[] { 0x02, 0x31, 0x52, 1, 0, 0x84, 1 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        Assert.Equal(new byte[] { 0x18, 0, 2 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A', 0, 0 }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0x02, (byte)'C', 1, 2, 3, 6 }, address, timeout.Token);

        Assert.Equal(1, await result);
        Assert.Equal(new byte[] { 1, 2, 3 }, data);
    }

    [Fact]
    public async Task Transaction_IgnoresTruncatedSynchronizationResponse()
    {
        await using var hub = new NetSioHub(0);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        var transaction = new NetSioTransaction(hub) { SynchronizationTimeout = Patient };
        Task<int> result = transaction.ExecuteAsync(0x31, 0x53, 0, 0, 0, [], Patient, timeout.Token);
        await client.ReceiveAsync(timeout.Token); await client.ReceiveAsync(timeout.Token); await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A' }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'N', 0, 0 }, address, timeout.Token);
        Assert.Equal(139, await result);
    }

    [Fact]
    public async Task Transaction_WritesDataAndWaitsForAcknowledgement()
    {
        await using var hub = new NetSioHub(0);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        var transaction = new NetSioTransaction(hub) { SynchronizationTimeout = Patient };

        Task<int> result = transaction.ExecuteAsync(0x31, 0x57, 2, 0, 0x80, [255, 2], Patient, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A', 2, 0 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0x02, 255, 2, 3 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        Assert.Equal(new byte[] { 0x09, 2, 1, 4 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        await client.SendAsync(new byte[] { 0x81, 1, 1, (byte)'A', 0, 0 }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0x01, (byte)'C' }, address, timeout.Token);

        Assert.Equal(1, await result);
    }

    [Fact]
    public async Task Transaction_TimesOutWithoutAcknowledgement()
    {
        await using var hub = new NetSioHub(0);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        var transaction = new NetSioTransaction(hub);

        int result = await transaction.ExecuteAsync(0x31, 0x53, 0, 0, 0x40, new byte[4], TimeSpan.FromSeconds(2), timeout.Token);

        Assert.Equal(138, result);
    }

    [Fact]
    public void FujiNetStatus_RecordsCommandAndDeviceTimeout()
    {
        using var fujinet = new FujiNetSio(0);
        var bus = new FlatBus();
        int status = fujinet.Execute(0x31, 0x52, 1, 0, 0x40, 0x400, 4, 1, bus, CancellationToken.None);
        Assert.Equal(138, status);
        Assert.Equal("31 52 01 00", fujinet.LastFrame);
        Assert.Equal(1, fujinet.Timeouts);
    }

    [Fact]
    public async Task Transaction_WriteDataNakReturnsDeviceNak()
    {
        await using var hub = new NetSioHub(0);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        var transaction = new NetSioTransaction(hub) { SynchronizationTimeout = Patient };
        Task<int> result = transaction.ExecuteAsync(0x31, 0x57, 2, 0, 0x80, [1, 2], Patient, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A', 2, 0 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 1, 1, (byte)'N', 0, 0 }, address, timeout.Token);
        Assert.Equal(139, await result);
    }

    [Fact]
    public async Task SioTrap_TransfersDataAndSetsAtariStatus()
    {
        using var fujinet = new FujiNetSio(0) { SynchronizationTimeout = Patient };
        var drive = new AtariSioDiskDrive(1_773_447) { FujiNet = fujinet };
        var bus = new FlatBus();
        var cpu = new Cpu6502(bus);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, fujinet.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        bus.Write(0x300, 0x31); bus.Write(0x301, 2); bus.Write(0x302, 0x53); bus.Write(0x303, 0x40);
        bus.Write(0x304, 0); bus.Write(0x305, 4); bus.Write(0x306, 5); bus.Write(0x308, 2);

        var result = Task.Run(() => drive.HandleSio(cpu, bus), timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        Assert.Equal(new byte[] { 0x02, 0x32, 0x53, 0, 0, 0x85, 1 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A', 0, 0 }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0x02, (byte)'C', 0x12, 0x34, 0x46 }, address, timeout.Token);
        await result;

        Assert.Equal(1, bus.Read(0x303));
        Assert.Equal(1, cpu.GetRegister("Y"));
        Assert.Equal(0x12, bus.Read(0x400));
        Assert.Equal(0x34, bus.Read(0x401));
    }

    [Fact]
    public async Task SioTrap_ForwardsPrinterDeviceToFujiNetWhenLocalPrinterIsAbsent()
    {
        using var fujinet = new FujiNetSio(0) { SynchronizationTimeout = Patient };
        var drive = new AtariSioDiskDrive(1_773_447) { FujiNet = fujinet };
        var bus = new FlatBus();
        var cpu = new Cpu6502(bus);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var address = new IPEndPoint(IPAddress.Loopback, fujinet.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        bus.Write(0x300, 0x40); bus.Write(0x301, 1); bus.Write(0x302, 0x53); bus.Write(0x303, 0x40);
        bus.Write(0x304, 0); bus.Write(0x305, 4); bus.Write(0x306, 5); bus.Write(0x308, 2);

        var result = Task.Run(() => drive.HandleSio(cpu, bus), timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        Assert.Equal(new byte[] { 0x02, 0x40, 0x53, 0, 0, 0x93, 1 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A', 0, 0 }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0x02, (byte)'C', 0x12, 0x34, 0x46 }, address, timeout.Token);
        await result;

        Assert.Equal(1, bus.Read(0x303));
        Assert.Equal(0x12, bus.Read(0x400));
        Assert.Equal(0x34, bus.Read(0x401));
    }

    [Fact]
    public async Task SioTrap_BadReadChecksumLeavesBufferUnchanged()
    {
        using var fujinet = new FujiNetSio(0) { SynchronizationTimeout = Patient };
        var drive = new AtariSioDiskDrive(1_773_447) { FujiNet = fujinet };
        var bus = new FlatBus();
        var cpu = new Cpu6502(bus);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, fujinet.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        bus.Write(0x300, 0x31); bus.Write(0x301, 1); bus.Write(0x302, 0x52); bus.Write(0x303, 0x40);
        bus.Write(0x304, 0); bus.Write(0x305, 4); bus.Write(0x306, 5); bus.Write(0x308, 2);
        bus.Write(0x400, 0xAA); bus.Write(0x401, 0xBB);
        var result = Task.Run(() => drive.HandleSio(cpu, bus), timeout.Token);
        await client.ReceiveAsync(timeout.Token); await client.ReceiveAsync(timeout.Token); await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A', 0, 0 }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0x02, (byte)'C', 0x12, 0x34, 0 }, address, timeout.Token);
        await result;
        Assert.Equal(143, bus.Read(0x303));
        Assert.Equal(143, cpu.GetRegister("Y"));
        Assert.Equal(0xAA, bus.Read(0x400));
        Assert.Equal(0xBB, bus.Read(0x401));
    }

    [Fact]
    public async Task SioTrap_WriteSendsBytesFromAtariMemory()
    {
        using var fujinet = new FujiNetSio(0) { SynchronizationTimeout = Patient };
        var drive = new AtariSioDiskDrive(1_773_447) { FujiNet = fujinet };
        var bus = new FlatBus();
        var cpu = new Cpu6502(bus);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, fujinet.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        bus.Write(0x300, 0x31); bus.Write(0x301, 1); bus.Write(0x302, 0x57); bus.Write(0x303, 0x80);
        bus.Write(0x304, 0); bus.Write(0x305, 4); bus.Write(0x306, 5); bus.Write(0x308, 2);
        bus.Write(0x400, 0x12); bus.Write(0x401, 0x34);
        var result = Task.Run(() => drive.HandleSio(cpu, bus), timeout.Token);
        await client.ReceiveAsync(timeout.Token); await client.ReceiveAsync(timeout.Token); await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A', 2, 0 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0x02, 0x12, 0x34, 3 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        Assert.Equal(new byte[] { 0x09, 0x46, 1, 4 }, (await client.ReceiveAsync(timeout.Token)).Buffer);
        await client.SendAsync(new byte[] { 0x81, 1, 1, (byte)'A', 0, 0 }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0x01, (byte)'C' }, address, timeout.Token);
        await result;
        Assert.Equal(1, bus.Read(0x303));
        Assert.Equal(1, cpu.GetRegister("Y"));
    }

    [Fact]
    public async Task Transaction_CanBeCancelledWhileWaitingForData()
    {
        await using var hub = new NetSioHub(0);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var cancel = new CancellationTokenSource();
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        var transaction = new NetSioTransaction(hub) { SynchronizationTimeout = Patient };
        Task<int> result = transaction.ExecuteAsync(0x31, 0x53, 0, 0, 0x40, new byte[4], TimeSpan.FromSeconds(10), cancel.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 1, (byte)'A', 0, 0 }, address, timeout.Token);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await result);
    }

    [Fact]
    public void Session_DetachesFujiNetAndReleasesPort()
    {
        using var session = new Atari800EmulatorSession();
        session.SetFujiNet(true, 0);
        int port = Assert.IsType<int>(session.FujiNetPort);
        Assert.True(session.FujiNetAttached);
        Assert.Throws<InvalidOperationException>(() => session.CaptureSaveState());
        session.SetFujiNet(false);
        Assert.False(session.FujiNetAttached);
        using var socket = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
    }

    /// <summary>Windows reports the ICMP "port unreachable" of a client that went away on the next receive.</summary>
    [Fact]
    public async Task Hub_KeepsWorkingAfterItsClientDisappeared()
    {
        var hub = new NetSioHub(0);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        using (var gone = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
        {
            await gone.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
            await gone.ReceiveAsync(timeout.Token);
        }

        Assert.True(hub.Send(0x11, []));
        await Task.Delay(200, timeout.Token);

        using var next = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        await next.SendAsync(new byte[] { 0xC2 }, address, timeout.Token);
        Assert.Equal(new byte[] { 0xC3 }, (await next.ReceiveAsync(timeout.Token)).Buffer);
        await hub.DisposeAsync();
    }

    /// <summary>The present tick reads these on the UI thread while the emulation thread may wait for the network under the session lock.</summary>
    [Fact]
    public async Task Session_FujiNetStatus_DoesNotWaitForTheSessionLock()
    {
        using var session = new Atari800EmulatorSession();
        session.SetFujiNet(true, 0);
        Lock gate = (Lock)typeof(Atari800EmulatorSession)
            .GetField("_sync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(session)!;
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() => { lock (gate) { held.Set(); release.Wait(TimeSpan.FromSeconds(10)); } });
        holder.Start();
        Assert.True(held.Wait(TimeSpan.FromSeconds(5)));
        try
        {
            Task read = Task.Run(() => (session.FujiNetAttached, session.FujiNetConnected, session.FujiNetStatus, session.FujiNetPort));
            await read.WaitAsync(TimeSpan.FromSeconds(2)); // throws TimeoutException when it blocks
        }
        finally
        {
            release.Set();
            holder.Join();
        }
    }

    /// <summary>
    /// FujiNet-PC ignores the first status command of the CONFIG boot (status_wait). The OS SIO routine, which the
    /// $E459 trap replaces, sends the command frame again (XL OS, CRETRI = 13 command frame retries).
    /// </summary>
    [Fact]
    public async Task Transaction_SendsTheCommandFrameAgain_WhenNobodyAcknowledgesIt()
    {
        await using var hub = new NetSioHub(0);
        using var client = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var address = new IPEndPoint(IPAddress.Loopback, hub.Port);
        await client.SendAsync(new byte[] { 0xC1 }, address, timeout.Token);
        await client.ReceiveAsync(timeout.Token);
        var transaction = new NetSioTransaction(hub) { SynchronizationTimeout = Patient };
        Task<int> result = transaction.ExecuteAsync(0x31, 0x53, 0, 0, 0, [], TimeSpan.FromSeconds(5), timeout.Token);

        await client.ReceiveAsync(timeout.Token); await client.ReceiveAsync(timeout.Token); await client.ReceiveAsync(timeout.Token);
        await client.SendAsync(new byte[] { 0x81, 0, 0, 0, 0, 0 }, address, timeout.Token); // "not for me"
        await client.ReceiveAsync(timeout.Token);
        byte[] again = (await client.ReceiveAsync(timeout.Token)).Buffer;
        Assert.Equal(new byte[] { 0x02, 0x31, 0x53, 0, 0, 0x84 }, again[..6]);
        byte[] off = (await client.ReceiveAsync(timeout.Token)).Buffer;
        Assert.Equal(1, off[1]); // a new synchronization number
        await client.SendAsync(new byte[] { 0x81, 1, 1, (byte)'A', 0, 0 }, address, timeout.Token);
        await client.SendAsync(new byte[] { 0x01, (byte)'C' }, address, timeout.Token);

        Assert.Equal(1, await result);
    }

    private sealed class FlatBus : IBus
    {
        private readonly byte[] _memory = new byte[65536];
        public byte Read(uint address) => _memory[address & 0xFFFF];
        public void Write(uint address, byte value) => _memory[address & 0xFFFF] = value;
    }
}
