using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WpfApp4.Emu.Devices.Network;

/// <summary>
/// Own SLIRP/NAT (T16 stage 5, <c>net-slirp</c>): the guest gets 10.0.2.0/24 (DHCP, DNS, ping to the gateway) and its TCP, UDP and ICMP echo traffic is turned into
/// ordinary connections. Every socket, name lookup and ping goes through <see cref="HostNetworkGate"/> (consent, address, port and rate policy). The gateway
/// address is not an alias of this computer: it answers ARP, DHCP, DNS and ping only. IPv4 only; no listening sockets, no port forwarding.
/// Ported from wpf-app after the review in docs/emulation/network-security-review.md ("Przegląd kodu wpf-app").
/// </summary>
public sealed class SlirpNetworkBackend : INetworkBackend
{
    private const int MaxQueueDepth = 256;
    private const int MaxFrameLength = 1518;
    private const int MaxDnsAnswers = 8;
    private const int UdpReceiveBufferSize = 4096;
    private const int TcpMaintenanceIntervalMs = 100;
    private const int IdleMaintenanceIntervalMs = 5000;
    private const uint BroadcastIp = 0xFFFFFFFF;
    private const uint DefaultDhcpLeaseSeconds = 86400;

    private static readonly byte[] VirtualGatewayMac = [0x52, 0x54, 0x00, 0x12, 0x35, 0x02];
    private static readonly byte[] DefaultGuestMacBytes = [0x52, 0x54, 0x00, 0x12, 0x34, 0x56];

    private readonly SlirpOptions _options;
    private readonly HostNetworkGate _hostGate;
    private readonly byte[] _defaultGuestMac = new byte[6];
    private readonly byte[] _learnedGuestMac = new byte[6];
    private readonly Lock _stateGate = new();
    private readonly Lock _rxGate = new();
    private readonly Lock _sessionsGate = new();
    private readonly Dictionary<NatSessionKey, UdpSession> _udpSessions = [];
    private readonly Dictionary<NatSessionKey, SlirpTcpSession> _tcpSessions = [];
    private readonly Queue<byte[]> _rxQueue = new();
    private readonly ConcurrentQueue<byte[]> _txQueue = new();
    private readonly SemaphoreSlim _txSignal = new(0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _workerTask;

    private int _signalPending;
    private int _nextIpId = 1;
    private long _resetGeneration;
    private int _disposed;

    public SlirpNetworkBackend(HostNetworkGate gate, SlirpOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(gate);
        _hostGate = gate;
        _options = options ?? new SlirpOptions();

        if (_options.GuestMac is { } guestMac)
        {
            if (guestMac.Length != 6)
                throw new ArgumentException("Adres MAC gościa musi mieć dokładnie 6 bajtów.", nameof(options));

            guestMac.CopyTo(_defaultGuestMac, 0);
        }
        else
        {
            DefaultGuestMacBytes.CopyTo(_defaultGuestMac, 0);
        }

        _defaultGuestMac.CopyTo(_learnedGuestMac, 0);
        _workerTask = Task.Run(() => WorkerLoopAsync(_cts.Token));
    }

    public static ReadOnlySpan<byte> GatewayMac => VirtualGatewayMac;

    public string Name => NetworkBackendFactory.NetSlirp;

    public bool Connected => Volatile.Read(ref _disposed) == 0;

    /// <summary>What the gate counted (connections, bytes, refusals), for the panel and the MCP.</summary>
    public NetworkCounters Counters => _hostGate.Counters;

    internal HostNetworkGate Gate => _hostGate;

    public void SendFrame(ReadOnlySpan<byte> frame)
    {
        if (Volatile.Read(ref _disposed) != 0 || frame.IsEmpty)
            return;

        if (frame.Length > MaxFrameLength)
        {
            _hostGate.NoteParserError();
            return;
        }

        if (_txQueue.Count >= MaxQueueDepth)
            return;

        _txQueue.Enqueue(frame.ToArray());

        if (Interlocked.Exchange(ref _signalPending, 1) == 0)
        {
            try
            {
                _txSignal.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    public bool TryReceiveFrame(Span<byte> buffer, out int length)
    {
        lock (_rxGate)
        {
            if (Volatile.Read(ref _disposed) != 0
                || !_rxQueue.TryPeek(out byte[]? frame)
                || frame.Length > buffer.Length)
            {
                length = 0;
                return false;
            }

            frame.CopyTo(buffer);
            length = frame.Length;
            _rxQueue.Dequeue();
            return true;
        }
    }

    public void Reset()
    {
        while (_txQueue.TryDequeue(out _)) { }

        lock (_rxGate)
        {
            Interlocked.Increment(ref _resetGeneration);
            _rxQueue.Clear();
        }

        DisposeAllSessions();

        lock (_stateGate)
        {
            _defaultGuestMac.CopyTo(_learnedGuestMac, 0);
        }

        Volatile.Write(ref _nextIpId, 1);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _cts.Cancel();
        DisposeAllSessions();

        try
        {
            _workerTask.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
        }
        catch (OperationCanceledException)
        {
        }

        while (_txQueue.TryDequeue(out _)) { }

        lock (_rxGate)
        {
            _rxQueue.Clear();
        }

        _cts.Dispose();
        _txSignal.Dispose();
    }

    private async Task WorkerLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            int waitMs = HasActiveTcpSessions() ? TcpMaintenanceIntervalMs : IdleMaintenanceIntervalMs;
            try
            {
                await _txSignal.WaitAsync(waitMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            Interlocked.Exchange(ref _signalPending, 0);

            while (!ct.IsCancellationRequested && _txQueue.TryDequeue(out byte[]? frame))
            {
                ProcessTxFrame(frame, ct);
            }

            MaintainNatSessions();
        }
    }

    private void ProcessTxFrame(byte[] frame, CancellationToken ct)
    {
        if (!SlirpPacket.TryParseEthernet(
                frame,
                out ReadOnlySpan<byte> dstMac,
                out ReadOnlySpan<byte> srcMac,
                out ushort etherType,
                out ReadOnlySpan<byte> payload))
        {
            return;
        }

        // Ignoruj ramki nadane z własnego adresu MAC bramy (ochrona przed pętlą).
        if (srcMac.SequenceEqual(VirtualGatewayMac))
            return;

        // Naucz się adresu MAC gościa z napływających ramek unicast.
        if ((srcMac[0] & 0x01) == 0 && !SlirpPacket.IsZeroMac(srcMac))
        {
            lock (_stateGate)
            {
                srcMac.CopyTo(_learnedGuestMac);
            }
        }

        // Akceptuj ramki kierowane do bramy, broadcast lub multicast.
        if ((dstMac[0] & 0x01) == 0 && !dstMac.SequenceEqual(VirtualGatewayMac))
            return;

        switch (etherType)
        {
            case SlirpPacket.EtherTypeArp:
                HandleArp(payload);
                break;
            case SlirpPacket.EtherTypeIpv4:
                HandleIpv4(srcMac, payload, ct);
                break;
            case 0x86DD:
                _hostGate.NoteDenied(DenyReason.Ipv6, "ip6");
                break;
        }
    }

    private void HandleArp(ReadOnlySpan<byte> payload)
    {
        if (!SlirpPacket.TryParseArp(
                payload,
                out ushort operation,
                out ReadOnlySpan<byte> senderMac,
                out uint senderIp,
                out _,
                out uint targetIp))
        {
            return;
        }

        if (operation != SlirpPacket.ArpOperationRequest)
            return;

        if (targetIp != _options.GatewayIp && targetIp != _options.DnsIp)
            return;

        byte[] reply = SlirpPacket.BuildArpReply(
            senderMac,
            VirtualGatewayMac,
            targetIp,
            senderMac,
            senderIp);

        EnqueueRx(reply);
    }

    private void HandleIpv4(ReadOnlySpan<byte> guestMac, ReadOnlySpan<byte> payload, CancellationToken ct)
    {
        if (!SlirpPacket.TryParseIpv4(
                payload,
                out byte protocol,
                out uint srcIp,
                out uint dstIp,
                out ReadOnlySpan<byte> ipPayload))
        {
            _hostGate.NoteParserError();
            return;
        }

        switch (protocol)
        {
            case SlirpPacket.ProtoIcmp:
                HandleIcmp(guestMac, srcIp, dstIp, ipPayload, ct);
                break;
            case SlirpPacket.ProtoUdp:
                HandleUdp(guestMac, srcIp, dstIp, ipPayload, ct);
                break;
            case SlirpPacket.ProtoTcp:
                HandleTcp(guestMac, srcIp, dstIp, ipPayload, ct);
                break;
        }
    }

    private void HandleIcmp(
        ReadOnlySpan<byte> guestMac,
        uint srcIp,
        uint dstIp,
        ReadOnlySpan<byte> ipPayload,
        CancellationToken ct)
    {
        if (!SlirpPacket.TryParseIcmpEcho(
                ipPayload,
                out byte type,
                out byte code,
                out ushort identifier,
                out ushort sequence,
                out ReadOnlySpan<byte> echoData))
        {
            return;
        }

        if (type != SlirpPacket.IcmpTypeEchoRequest || code != 0)
            return;

        if (dstIp == _options.GatewayIp || dstIp == _options.DnsIp)
        {
            byte[] reply = SlirpPacket.BuildIcmpEchoReplyFrame(
                guestMac,
                VirtualGatewayMac,
                dstIp,
                srcIp,
                NextIpId(),
                identifier,
                sequence,
                echoData);
            EnqueueRx(reply);
            return;
        }

        if (IsGuestSubnet(dstIp))
            return;

        long generation = Volatile.Read(ref _resetGeneration);
        byte[] guestMacCopy = guestMac.ToArray();
        byte[] echoDataCopy = echoData.ToArray();
        _ = SendExternalPingAsync(dstIp, srcIp, guestMacCopy, identifier, sequence, echoDataCopy, generation, ct);
    }

    private bool IsGuestSubnet(uint ip) => (ip & _options.Netmask) == (_options.GatewayIp & _options.Netmask);

    private async Task SendExternalPingAsync(
        uint targetIp,
        uint guestSrcIp,
        byte[] guestMac,
        ushort identifier,
        ushort sequence,
        byte[] echoData,
        long generation,
        CancellationToken ct)
    {
        try
        {
            byte[]? responsePayload = await _hostGate
                .PingAsync(SlirpPacket.UInt32ToIPAddress(targetIp), echoData, ct)
                .ConfigureAwait(false);
            if (responsePayload is null)
                return;

            byte[] frame = SlirpPacket.BuildIcmpEchoReplyFrame(
                guestMac,
                VirtualGatewayMac,
                targetIp,
                guestSrcIp,
                NextIpId(),
                identifier,
                sequence,
                responsePayload);

            EnqueueRx(frame, generation);
        }
        catch (OperationCanceledException)
        {
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void HandleUdp(
        ReadOnlySpan<byte> guestMac,
        uint srcIp,
        uint dstIp,
        ReadOnlySpan<byte> ipPayload,
        CancellationToken ct)
    {
        if (!SlirpPacket.TryParseUdp(
                ipPayload,
                srcIp,
                dstIp,
                out ushort srcPort,
                out ushort dstPort,
                out ReadOnlySpan<byte> udpPayload))
        {
            _hostGate.NoteParserError();
            return;
        }

        if (srcPort == SlirpPacket.DhcpClientPort && dstPort == SlirpPacket.DhcpServerPort)
        {
            HandleDhcp(udpPayload);
            return;
        }

        if (dstPort == SlirpPacket.DnsPort && (dstIp == _options.DnsIp || dstIp == _options.GatewayIp))
        {
            HandleDns(guestMac, srcIp, dstIp, srcPort, udpPayload, ct);
            return;
        }

        HandleUdpNat(guestMac, srcIp, dstIp, srcPort, dstPort, udpPayload, ct);
    }

    private void HandleUdpNat(
        ReadOnlySpan<byte> guestMac,
        uint guestIp,
        uint remoteIp,
        ushort guestPort,
        ushort remotePort,
        ReadOnlySpan<byte> udpPayload,
        CancellationToken ct)
    {
        // The gateway and the DNS address are not hosts: nothing but DHCP and DNS (handled before) is served there.
        if (remoteIp == 0
            || remoteIp == BroadcastIp
            || IsGuestSubnet(remoteIp)
            || guestPort == 0
            || remotePort == 0)
        {
            return;
        }

        var key = new NatSessionKey(guestIp, guestPort, remoteIp, remotePort);
        UdpSession? session = null;
        List<UdpSession>? expired = null;

        lock (_sessionsGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            if (_udpSessions.TryGetValue(key, out UdpSession? existing))
            {
                if (!existing.IsDisposed)
                {
                    session = existing;
                }
                else
                {
                    _udpSessions.Remove(key);
                }
            }

            if (session is null)
            {
                if (_udpSessions.Count >= _hostGate.Options.MaxUdpFlows)
                    expired = PruneIdleUdpSessionsLocked(Environment.TickCount64);

                HostUdpFlow? flow = _hostGate.OpenUdp(SlirpPacket.UInt32ToIPAddress(remoteIp), remotePort);
                if (flow is not null)
                {
                    session = new UdpSession(
                        this,
                        key,
                        flow,
                        guestMac,
                        Volatile.Read(ref _resetGeneration),
                        ct);
                    _udpSessions[key] = session;
                }
            }
        }

        if (expired is not null)
        {
            foreach (UdpSession stale in expired)
                stale.Dispose();
        }

        if (session is not null)
        {
            if (_hostGate.TryTakeBandwidth(udpPayload.Length))
            {
                _hostGate.AddBytesOut(udpPayload.Length);
                session.Send(udpPayload, guestMac);
            }
            else
            {
                _hostGate.NoteDenied(DenyReason.Bandwidth, "udp");
            }
        }
    }

    private void HandleTcp(
        ReadOnlySpan<byte> guestMac,
        uint guestIp,
        uint remoteIp,
        ReadOnlySpan<byte> ipPayload,
        CancellationToken ct)
    {
        if (!SlirpPacket.TryParseTcp(
                ipPayload,
                guestIp,
                remoteIp,
                out ushort guestPort,
                out ushort remotePort,
                out uint sequenceNumber,
                out uint acknowledgmentNumber,
                out byte flags,
                out ushort window,
                out ReadOnlySpan<byte> tcpPayload))
        {
            _hostGate.NoteParserError();
            return;
        }

        if (guestPort == 0 || remotePort == 0 || remoteIp == 0 || remoteIp == BroadcastIp || IsGuestSubnet(remoteIp))
        {
            if ((flags & SlirpPacket.TcpFlagRst) == 0)
            {
                SendTcpResetReply(
                    guestMac,
                    remoteIp,
                    guestIp,
                    remotePort,
                    guestPort,
                    sequenceNumber,
                    acknowledgmentNumber,
                    flags,
                    tcpPayload.Length);
            }

            return;
        }

        var key = new NatSessionKey(guestIp, guestPort, remoteIp, remotePort);
        bool isSynOnly = (flags & (SlirpPacket.TcpFlagSyn | SlirpPacket.TcpFlagAck | SlirpPacket.TcpFlagRst))
            == SlirpPacket.TcpFlagSyn;

        SlirpTcpSession? session = null;
        SlirpTcpSession? staleToDispose = null;
        bool newlyCreated = false;
        bool sendRst = false;

        lock (_sessionsGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            if (_tcpSessions.TryGetValue(key, out SlirpTcpSession? existing))
            {
                if (existing.IsClosed)
                {
                    _tcpSessions.Remove(key);
                }
                else if (isSynOnly && !existing.IsSameSynSequence(sequenceNumber))
                {
                    // Nowe połączenie na tej samej 4-krotce: zamknij starą sesję i utwórz nową.
                    _tcpSessions.Remove(key);
                    staleToDispose = existing;
                }
                else
                {
                    session = existing;
                }
            }

            if (session is null && isSynOnly)
            {
                PruneClosedTcpSessionsLocked();
                if (_tcpSessions.Count >= _hostGate.Options.MaxTcpConnections)
                {
                    _hostGate.NoteDenied(DenyReason.TcpLimit, "tcp");
                    sendRst = true;
                }
                else
                {
                    long generation = Volatile.Read(ref _resetGeneration);
                    session = new SlirpTcpSession(
                        this,
                        key,
                        SlirpPacket.UInt32ToIPAddress(remoteIp),
                        guestMac,
                        sequenceNumber,
                        window,
                        generation,
                        ct);
                    _tcpSessions[key] = session;
                    newlyCreated = true;
                }
            }
        }

        staleToDispose?.Dispose();

        if (sendRst)
        {
            SendTcpResetReply(
                guestMac,
                remoteIp,
                guestIp,
                remotePort,
                guestPort,
                sequenceNumber,
                acknowledgmentNumber,
                flags,
                tcpPayload.Length);
            return;
        }

        if (session is null)
        {
            if ((flags & SlirpPacket.TcpFlagRst) == 0)
            {
                SendTcpResetReply(
                    guestMac,
                    remoteIp,
                    guestIp,
                    remotePort,
                    guestPort,
                    sequenceNumber,
                    acknowledgmentNumber,
                    flags,
                    tcpPayload.Length);
            }

            return;
        }

        if (!newlyCreated)
            session.HandleSegment(guestMac, sequenceNumber, acknowledgmentNumber, flags, window, tcpPayload);
    }

    private void SendTcpResetReply(
        ReadOnlySpan<byte> guestMac,
        uint remoteIp,
        uint guestIp,
        ushort remotePort,
        ushort guestPort,
        uint guestSeq,
        uint guestAck,
        byte guestFlags,
        int guestPayloadLength)
    {
        uint segLen = (uint)guestPayloadLength
            + ((guestFlags & (SlirpPacket.TcpFlagSyn | SlirpPacket.TcpFlagFin)) != 0 ? 1u : 0u);
        uint seq = (guestFlags & SlirpPacket.TcpFlagAck) != 0 ? guestAck : 0u;
        uint ack = guestSeq + segLen;

        byte[] frame = SlirpPacket.BuildTcpFrame(
            guestMac,
            VirtualGatewayMac,
            remoteIp,
            guestIp,
            NextIpId(),
            remotePort,
            guestPort,
            seq,
            ack,
            SlirpPacket.TcpFlagRst | SlirpPacket.TcpFlagAck,
            0,
            []);
        EnqueueRx(frame);
    }

    private void HandleDhcp(ReadOnlySpan<byte> udpPayload)
    {
        if (!SlirpPacket.TryParseDhcpRequest(udpPayload, out ReadOnlySpan<byte> clientMac, out DhcpRequestInfo request))
            return;

        byte replyType;
        if (request.MessageType == SlirpPacket.DhcpDiscover)
        {
            replyType = SlirpPacket.DhcpOffer;
        }
        else if (request.MessageType == SlirpPacket.DhcpRequest)
        {
            if (request.ServerId != 0 && request.ServerId != _options.GatewayIp)
                return;

            replyType = request.RequestedIp != 0 && request.RequestedIp != _options.GuestIp
                ? SlirpPacket.DhcpNak
                : SlirpPacket.DhcpAck;
        }
        else
        {
            return;
        }

        byte[] replyFrame = SlirpPacket.BuildDhcpReplyFrame(
            clientMac,
            VirtualGatewayMac,
            NextIpId(),
            request.TransactionId,
            request.Flags,
            replyType,
            _options.GuestIp,
            _options.GatewayIp,
            _options.Netmask,
            _options.DnsIp,
            DefaultDhcpLeaseSeconds);

        EnqueueRx(replyFrame);
    }

    private void HandleDns(
        ReadOnlySpan<byte> guestMac,
        uint guestSrcIp,
        uint dnsTargetIp,
        ushort guestSrcPort,
        ReadOnlySpan<byte> udpPayload,
        CancellationToken ct)
    {
        if (!SlirpPacket.TryParseDnsQuery(udpPayload, out DnsQueryInfo query))
            return;

        ReadOnlySpan<byte> questionSection = udpPayload[SlirpPacket.DnsHeaderLength..query.QuestionEndOffset];

        if (query.QType != SlirpPacket.DnsTypeA || query.QClass != SlirpPacket.DnsClassIn)
        {
            byte[] emptyReply = SlirpPacket.BuildDnsResponseFrame(
                guestMac,
                VirtualGatewayMac,
                dnsTargetIp,
                guestSrcIp,
                NextIpId(),
                guestSrcPort,
                query.TransactionId,
                query.Flags,
                questionSection,
                SlirpPacket.DnsRcodeNoError,
                []);
            EnqueueRx(emptyReply);
            return;
        }

        string normalizedName = query.QName.TrimEnd('.');
        if (TryResolveSyntheticDns(normalizedName, out uint syntheticIp))
        {
            byte[] syntheticReply = SlirpPacket.BuildDnsResponseFrame(
                guestMac,
                VirtualGatewayMac,
                dnsTargetIp,
                guestSrcIp,
                NextIpId(),
                guestSrcPort,
                query.TransactionId,
                query.Flags,
                questionSection,
                SlirpPacket.DnsRcodeNoError,
                [syntheticIp]);
            EnqueueRx(syntheticReply);
            return;
        }

        long generation = Volatile.Read(ref _resetGeneration);
        byte[] guestMacCopy = guestMac.ToArray();
        byte[] questionCopy = questionSection.ToArray();
        _ = ResolveDnsAndReplyAsync(
            query,
            normalizedName,
            questionCopy,
            guestSrcIp,
            dnsTargetIp,
            guestSrcPort,
            guestMacCopy,
            generation,
            ct);
    }

    private bool TryResolveSyntheticDns(string normalizedName, out uint ip)
    {
        if (normalizedName.Equals("gateway.slirp", StringComparison.OrdinalIgnoreCase))
        {
            ip = _options.GatewayIp;
            return true;
        }

        if (normalizedName.Equals("dns.slirp", StringComparison.OrdinalIgnoreCase))
        {
            ip = _options.DnsIp;
            return true;
        }

        ip = 0;
        return false;
    }

    private async Task ResolveDnsAndReplyAsync(
        DnsQueryInfo query,
        string normalizedName,
        byte[] questionSection,
        uint guestSrcIp,
        uint dnsTargetIp,
        ushort guestSrcPort,
        byte[] guestMac,
        long generation,
        CancellationToken ct)
    {
        try
        {
            // The gate resolves once and hands back only the addresses the policy allows (so a name that points at 127.0.0.1 or the home network is NXDOMAIN).
            IPAddress[] addresses = await _hostGate.ResolveAsync(normalizedName, ct).ConfigureAwait(false);

            List<uint>? ipv4 = null;
            foreach (IPAddress address in addresses)
            {
                if (address.AddressFamily == AddressFamily.InterNetwork
                    && SlirpPacket.TryIPAddressToUInt32(address, out uint ip))
                {
                    ipv4 ??= [];
                    if (!ipv4.Contains(ip))
                    {
                        ipv4.Add(ip);
                        if (ipv4.Count >= MaxDnsAnswers)
                            break;
                    }
                }
            }

            byte rcode = ipv4 is { Count: > 0 }
                ? SlirpPacket.DnsRcodeNoError
                : SlirpPacket.DnsRcodeNxDomain;
            ReadOnlySpan<uint> answers = ipv4 is { Count: > 0 }
                ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(ipv4)
                : [];

            byte[] frame = SlirpPacket.BuildDnsResponseFrame(
                guestMac,
                VirtualGatewayMac,
                dnsTargetIp,
                guestSrcIp,
                NextIpId(),
                guestSrcPort,
                query.TransactionId,
                query.Flags,
                questionSection,
                rcode,
                answers);

            EnqueueRx(frame, generation);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (ObjectDisposedException) when (Volatile.Read(ref _disposed) != 0)
        {
        }
        catch (Exception)
        {
            byte[] nxDomainFrame = SlirpPacket.BuildDnsResponseFrame(
                guestMac,
                VirtualGatewayMac,
                dnsTargetIp,
                guestSrcIp,
                NextIpId(),
                guestSrcPort,
                query.TransactionId,
                query.Flags,
                questionSection,
                SlirpPacket.DnsRcodeNxDomain,
                []);
            EnqueueRx(nxDomainFrame, generation);
        }
    }

    internal void EnqueueRx(byte[] frame, long? expectedGeneration = null)
    {
        if (Volatile.Read(ref _disposed) != 0)
            return;

        lock (_rxGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            if (expectedGeneration.HasValue && Volatile.Read(ref _resetGeneration) != expectedGeneration.Value)
                return;

            if (_rxQueue.Count >= MaxQueueDepth)
                return;

            _rxQueue.Enqueue(frame);
        }
    }

    internal ushort NextIpId() => (ushort)Interlocked.Increment(ref _nextIpId);

    internal void RemoveUdpSession(NatSessionKey key, UdpSession session)
    {
        lock (_sessionsGate)
        {
            if (_udpSessions.TryGetValue(key, out UdpSession? current) && ReferenceEquals(current, session))
                _udpSessions.Remove(key);
        }
    }

    internal void RemoveTcpSession(NatSessionKey key, SlirpTcpSession session)
    {
        lock (_sessionsGate)
        {
            if (_tcpSessions.TryGetValue(key, out SlirpTcpSession? current) && ReferenceEquals(current, session))
                _tcpSessions.Remove(key);
        }
    }

    private bool HasActiveTcpSessions()
    {
        lock (_sessionsGate)
        {
            return _tcpSessions.Count > 0;
        }
    }

    private void MaintainNatSessions()
    {
        long now = Environment.TickCount64;
        List<UdpSession>? expiredUdp = null;
        List<SlirpTcpSession>? tcpSnapshot = null;

        lock (_sessionsGate)
        {
            if (_udpSessions.Count > 0)
                expiredUdp = PruneIdleUdpSessionsLocked(now);

            if (_tcpSessions.Count > 0)
            {
                PruneClosedTcpSessionsLocked();
                if (_tcpSessions.Count > 0)
                {
                    tcpSnapshot = new List<SlirpTcpSession>(_tcpSessions.Count);
                    foreach (SlirpTcpSession session in _tcpSessions.Values)
                        tcpSnapshot.Add(session);
                }
            }
        }

        if (expiredUdp is not null)
        {
            foreach (UdpSession session in expiredUdp)
                session.Dispose();
        }

        if (tcpSnapshot is not null)
        {
            foreach (SlirpTcpSession session in tcpSnapshot)
                session.CheckTimers(now);
        }
    }

    private List<UdpSession>? PruneIdleUdpSessionsLocked(long nowTicks)
    {
        List<UdpSession>? expired = null;
        foreach ((NatSessionKey key, UdpSession session) in _udpSessions)
        {
            if (session.IsDisposed || session.IsIdle(nowTicks, _hostGate.Options.UdpIdleSeconds * 1000L))
            {
                expired ??= [];
                expired.Add(session);
            }
        }

        if (expired is not null)
        {
            foreach (UdpSession session in expired)
                _udpSessions.Remove(session.Key);
        }

        return expired;
    }

    private void PruneClosedTcpSessionsLocked()
    {
        List<NatSessionKey>? closedKeys = null;
        foreach ((NatSessionKey key, SlirpTcpSession session) in _tcpSessions)
        {
            if (session.IsClosed)
            {
                closedKeys ??= [];
                closedKeys.Add(key);
            }
        }

        if (closedKeys is not null)
        {
            foreach (NatSessionKey key in closedKeys)
                _tcpSessions.Remove(key);
        }
    }

    private void DisposeAllSessions()
    {
        List<UdpSession>? udpSnapshot = null;
        List<SlirpTcpSession>? tcpSnapshot = null;

        lock (_sessionsGate)
        {
            if (_udpSessions.Count > 0)
            {
                udpSnapshot = [.. _udpSessions.Values];
                _udpSessions.Clear();
            }

            if (_tcpSessions.Count > 0)
            {
                tcpSnapshot = [.. _tcpSessions.Values];
                _tcpSessions.Clear();
            }
        }

        if (udpSnapshot is not null)
        {
            foreach (UdpSession session in udpSnapshot)
                session.Dispose();
        }

        if (tcpSnapshot is not null)
        {
            foreach (SlirpTcpSession session in tcpSnapshot)
                session.Dispose();
        }
    }

    internal sealed class UdpSession : IDisposable
    {
        private readonly SlirpNetworkBackend _owner;
        private readonly HostUdpFlow _flow;
        private readonly Socket _socket;
        private readonly long _generation;
        private readonly CancellationTokenSource _cts;
        private volatile byte[] _guestMac;
        private long _lastActivityTicks;
        private int _disposed;

        public UdpSession(
            SlirpNetworkBackend owner,
            NatSessionKey key,
            HostUdpFlow flow,
            ReadOnlySpan<byte> guestMac,
            long generation,
            CancellationToken backendCt)
        {
            _owner = owner;
            Key = key;
            _flow = flow;
            _socket = flow.Socket;
            _guestMac = guestMac.ToArray();
            _generation = generation;
            _lastActivityTicks = Environment.TickCount64;
            _cts = CancellationTokenSource.CreateLinkedTokenSource(backendCt);
            _ = Task.Run(() => ReceiveLoopAsync(_cts.Token), CancellationToken.None);
        }

        public NatSessionKey Key { get; }

        public bool IsDisposed => Volatile.Read(ref _disposed) != 0;

        public bool IsIdle(long nowTicks, long timeoutMs) =>
            nowTicks - Volatile.Read(ref _lastActivityTicks) >= timeoutMs;

        public void Send(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> guestMac)
        {
            if (Volatile.Read(ref _disposed) != 0)
                return;

            if (!guestMac.SequenceEqual(_guestMac))
                _guestMac = guestMac.ToArray();

            Volatile.Write(ref _lastActivityTicks, Environment.TickCount64);
            try
            {
                _socket.Send(payload, SocketFlags.None);
            }
            catch (ObjectDisposedException)
            {
            }
            catch (SocketException)
            {
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;

            try
            {
                _cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                _flow.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                _cts.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            byte[] buffer = new byte[UdpReceiveBufferSize];
            try
            {
                while (!ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
                {
                    int received = await _socket
                        .ReceiveAsync(buffer.AsMemory(), SocketFlags.None, ct)
                        .ConfigureAwait(false);

                    Volatile.Write(ref _lastActivityTicks, Environment.TickCount64);

                    if (!_owner._hostGate.TryTakeBandwidth(received))
                    {
                        _owner._hostGate.NoteDenied(DenyReason.Bandwidth, "udp");
                        continue;
                    }

                    _owner._hostGate.AddBytesIn(received);
                    byte[] frame = SlirpPacket.BuildUdpFrame(
                        _guestMac,
                        VirtualGatewayMac,
                        Key.RemoteIp,
                        Key.GuestIp,
                        _owner.NextIpId(),
                        Key.RemotePort,
                        Key.GuestPort,
                        buffer.AsSpan(0, received));

                    _owner.EnqueueRx(frame, _generation);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (SocketException)
            {
            }
            finally
            {
                _owner.RemoveUdpSession(Key, this);
                Dispose();
            }
        }
    }
}
