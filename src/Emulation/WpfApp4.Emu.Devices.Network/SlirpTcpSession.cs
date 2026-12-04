using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;

namespace WpfApp4.Emu.Devices.Network;

/// <summary>Klucz 4-krotki identyfikujący sesję NAT (UDP lub TCP) między gościem a hostem.</summary>
internal readonly record struct NatSessionKey(
    uint GuestIp,
    ushort GuestPort,
    uint RemoteIp,
    ushort RemotePort);

/// <summary>Pojedyncza sesja NAT TCP w przestrzeni użytkownika dla backendu SLIRP.</summary>
internal sealed class SlirpTcpSession : IDisposable
{
    private const int MaxSegmentSize = 1460;
    private const ushort HostWindowSize = 32768;
    private const int RetransmitIntervalMs = 500;
    private const int MaxRetransmits = 10;
    private const int FinWaitTimeoutMs = 2000;

    private enum TcpState
    {
        SynSent,
        SynReceived,
        Established,
        FinWaitGuestAck,
        Closed,
    }

    private sealed class UnackedSegment
    {
        public required uint SeqStart { get; set; }
        public required uint SeqEnd { get; init; }
        public required byte Flags { get; init; }
        public required byte[] Payload { get; set; }
        public required ushort? MssOption { get; init; }
        public required long LastSentTicks { get; set; }
        public int RetransmitCount { get; set; }
    }

    private readonly record struct SendWorkItem(byte[]? Data, bool ShutdownSend);

    private readonly SlirpNetworkBackend _owner;
    private readonly NatSessionKey _key;
    private readonly IPAddress _targetIp;
    private readonly long _generation;
    private readonly uint _initialGuestSynSeq;
    private const int MaxPendingSendBytes = 65536;

    private HostTcpConnection? _conn;
    private Socket? _socket;
    private int _pendingSendBytes;
    private long _lastActivityTicks = Environment.TickCount64;
    private readonly Lock _gate = new();
    private readonly List<UnackedSegment> _unackedSegments = [];
    private readonly Channel<SendWorkItem> _sendChannel =
        Channel.CreateUnbounded<SendWorkItem>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false,
        });
    private readonly SemaphoreSlim _rxResumeSignal = new(0);
    private readonly TaskCompletionSource _establishedTcs =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CancellationTokenSource _cts;

    private byte[] _guestMac;
    private TcpState _state;
    private uint _guestNextSeq;
    private uint _hostSeq;
    private uint _hostAckedSeq;
    private ushort _guestWindow;
    private bool _guestFinReceived;
    private bool _rxPaused;
    private long _finSentTicks;
    private int _disposed;

    public SlirpTcpSession(
        SlirpNetworkBackend owner,
        NatSessionKey key,
        IPAddress targetIp,
        ReadOnlySpan<byte> guestMac,
        uint initialGuestSeq,
        ushort initialWindow,
        long generation,
        CancellationToken backendCt)
    {
        _owner = owner;
        _key = key;
        _targetIp = targetIp;
        _guestMac = guestMac.ToArray();
        _initialGuestSynSeq = initialGuestSeq;
        _guestNextSeq = initialGuestSeq + 1;
        _guestWindow = initialWindow;
        _generation = generation;

        _hostSeq = (uint)Random.Shared.Next(0x10000, 0x40000000);
        _hostAckedSeq = _hostSeq;

        _state = TcpState.SynSent;
        _cts = CancellationTokenSource.CreateLinkedTokenSource(backendCt);
        _ = Task.Run(() => RunConnectAndIoAsync(_cts.Token), CancellationToken.None);
    }

    public bool IsClosed
    {
        get
        {
            lock (_gate)
            {
                return _state == TcpState.Closed || Volatile.Read(ref _disposed) != 0;
            }
        }
    }

    public bool IsSameSynSequence(uint synSeq) => synSeq == _initialGuestSynSeq;

    public void HandleSegment(
        ReadOnlySpan<byte> guestMac,
        uint seqNum,
        uint ackNum,
        byte flags,
        ushort window,
        ReadOnlySpan<byte> tcpPayload)
    {
        bool isRst = (flags & SlirpPacket.TcpFlagRst) != 0;
        bool isSyn = (flags & SlirpPacket.TcpFlagSyn) != 0;
        bool isAck = (flags & SlirpPacket.TcpFlagAck) != 0;
        bool isFin = (flags & SlirpPacket.TcpFlagFin) != 0;

        byte[]? frameToSend = null;
        bool closeAfterSend = false;

        lock (_gate)
        {
            if (_state == TcpState.Closed || Volatile.Read(ref _disposed) != 0)
                return;

            if (!guestMac.SequenceEqual(_guestMac))
                _guestMac = guestMac.ToArray();

            _lastActivityTicks = Environment.TickCount64;

            if (isRst)
            {
                closeAfterSend = true;
            }
            else if (_state == TcpState.SynSent)
            {
                return;
            }
            else if (_state == TcpState.SynReceived)
            {
                if (isSyn && !isAck && seqNum == _initialGuestSynSeq)
                {
                    frameToSend = BuildFrame(
                        _hostAckedSeq,
                        _guestNextSeq,
                        SlirpPacket.TcpFlagSyn | SlirpPacket.TcpFlagAck,
                        [],
                        MaxSegmentSize);
                }
                else if (isAck && ackNum == _hostSeq)
                {
                    _hostAckedSeq = _hostSeq;
                    _guestWindow = window;
                    _unackedSegments.Clear();
                    _state = TcpState.Established;
                    _establishedTcs.TrySetResult();

                    if (tcpPayload.Length > 0 || isFin)
                        ProcessEstablishedDataAndFinLocked(seqNum, isFin, tcpPayload, out frameToSend, out _);
                }
            }
            else
            {
                if (isAck)
                {
                    _guestWindow = window;
                    AdvanceHostAckedLocked(ackNum);
                    WakeReceiveIfWindowAvailableLocked();
                }

                if (_state == TcpState.FinWaitGuestAck
                    && _hostAckedSeq == _hostSeq
                    && tcpPayload.Length == 0
                    && !isFin)
                {
                    closeAfterSend = true;
                }
                else if (tcpPayload.Length > 0 || isFin)
                {
                    ProcessEstablishedDataAndFinLocked(
                        seqNum,
                        isFin,
                        tcpPayload,
                        out frameToSend,
                        out bool shouldCloseAfterAck);
                    closeAfterSend = shouldCloseAfterAck;
                }
            }
        }

        if (frameToSend is not null)
            _owner.EnqueueRx(frameToSend, _generation);

        if (closeAfterSend)
            CloseSession(sendRst: false);
    }

    public void CheckTimers(long nowTicks)
    {
        List<byte[]>? retransmits = null;
        bool closeWithRst = false;
        bool closeQuietly = false;

        lock (_gate)
        {
            if (_state == TcpState.Closed || Volatile.Read(ref _disposed) != 0)
                return;

            if (_state == TcpState.FinWaitGuestAck
                && nowTicks - _finSentTicks >= FinWaitTimeoutMs)
            {
                closeQuietly = true;
            }
            else if (nowTicks - _lastActivityTicks >= _owner.Gate.Options.TcpIdleSeconds * 1000L)
            {
                closeWithRst = true;
            }
            else
            {
                foreach (UnackedSegment seg in _unackedSegments)
                {
                    if (nowTicks - seg.LastSentTicks < RetransmitIntervalMs)
                        continue;

                    if (seg.RetransmitCount >= MaxRetransmits)
                    {
                        closeWithRst = true;
                        break;
                    }

                    seg.RetransmitCount++;
                    seg.LastSentTicks = nowTicks;
                    retransmits ??= [];
                    retransmits.Add(BuildFrame(
                        seg.SeqStart,
                        _guestNextSeq,
                        seg.Flags,
                        seg.Payload,
                        seg.MssOption));
                }
            }
        }

        if (closeWithRst)
        {
            CloseSession(sendRst: true);
            return;
        }

        if (closeQuietly)
        {
            CloseSession(sendRst: false);
            return;
        }

        if (retransmits is not null)
        {
            foreach (byte[] frame in retransmits)
                _owner.EnqueueRx(frame, _generation);
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        lock (_gate)
        {
            _state = TcpState.Closed;
            _unackedSegments.Clear();
        }

        _establishedTcs.TrySetCanceled();
        _sendChannel.Writer.TryComplete();

        try
        {
            _cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }

        try
        {
            _conn?.Dispose();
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

        try
        {
            _rxResumeSignal.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private void ProcessEstablishedDataAndFinLocked(
        uint seqNum,
        bool isFin,
        ReadOnlySpan<byte> tcpPayload,
        out byte[]? ackFrame,
        out bool closeAfterAck)
    {
        closeAfterAck = false;

        if (seqNum == _guestNextSeq)
        {
            // Data is taken (and acknowledged) only while the queue towards the host is under 64 KiB and the 4 Mb/s budget lasts; otherwise the
            // segment is left unacknowledged and the guest sends it again later.
            bool dataTaken = true;
            if (tcpPayload.Length > 0 && !_guestFinReceived)
            {
                if (Volatile.Read(ref _pendingSendBytes) + tcpPayload.Length <= MaxPendingSendBytes && _owner.Gate.TryTakeBandwidth(tcpPayload.Length))
                {
                    Interlocked.Add(ref _pendingSendBytes, tcpPayload.Length);
                    _sendChannel.Writer.TryWrite(new SendWorkItem(tcpPayload.ToArray(), ShutdownSend: false));
                    _guestNextSeq += (uint)tcpPayload.Length;
                    _owner.Gate.AddBytesOut(tcpPayload.Length);
                }
                else
                {
                    dataTaken = false;
                    _owner.Gate.NoteDenied(DenyReason.Bandwidth, "tcp");
                }
            }

            if (isFin && !_guestFinReceived && dataTaken)
            {
                _guestFinReceived = true;
                _guestNextSeq += 1;
                _sendChannel.Writer.TryWrite(new SendWorkItem(null, ShutdownSend: true));
            }

            ackFrame = BuildFrame(_hostSeq, _guestNextSeq, SlirpPacket.TcpFlagAck, []);
            if (_state == TcpState.FinWaitGuestAck && _hostAckedSeq == _hostSeq)
                closeAfterAck = true;
        }
        else
        {
            // Duplikat lub segment spoza kolejności: ponów ACK dla oczekiwanego numeru sekwencyjnego.
            ackFrame = BuildFrame(_hostSeq, _guestNextSeq, SlirpPacket.TcpFlagAck, []);
        }
    }

    private void AdvanceHostAckedLocked(uint ackNum)
    {
        if (!SeqAfter(ackNum, _hostAckedSeq) || !SeqBeforeOrEqual(ackNum, _hostSeq))
            return;

        _hostAckedSeq = ackNum;

        int i = 0;
        while (i < _unackedSegments.Count)
        {
            UnackedSegment seg = _unackedSegments[i];
            if (SeqBeforeOrEqual(seg.SeqEnd, _hostAckedSeq))
            {
                _unackedSegments.RemoveAt(i);
                continue;
            }

            if (SeqBefore(seg.SeqStart, _hostAckedSeq) && seg.Payload.Length > 0)
            {
                int ackedBytes = (int)(_hostAckedSeq - seg.SeqStart);
                if (ackedBytes > 0 && ackedBytes < seg.Payload.Length)
                {
                    seg.Payload = seg.Payload[ackedBytes..];
                    seg.SeqStart = _hostAckedSeq;
                }
            }

            i++;
        }
    }

    private void WakeReceiveIfWindowAvailableLocked()
    {
        if (_rxPaused && _guestWindow > 0 && (_hostSeq - _hostAckedSeq) < _guestWindow)
        {
            _rxPaused = false;
            try
            {
                _rxResumeSignal.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    private async Task RunConnectAndIoAsync(CancellationToken ct)
    {
        try
        {
            _conn = await _owner.Gate.ConnectTcpAsync(_targetIp, _key.RemotePort, ct).ConfigureAwait(false);
            if (_conn is null)
            {
                CloseSession(sendRst: true);
                return;
            }

            _socket = _conn.Socket;
            if (Volatile.Read(ref _disposed) != 0)
            {
                _conn.Dispose();
                return;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            CloseSession(sendRst: false);
            return;
        }
        catch (ObjectDisposedException)
        {
            CloseSession(sendRst: false);
            return;
        }
        catch (SocketException)
        {
            CloseSession(sendRst: true);
            return;
        }

        byte[]? synAckFrame = null;
        lock (_gate)
        {
            if (_state != TcpState.SynSent || Volatile.Read(ref _disposed) != 0)
                return;

            uint synSeq = _hostSeq;
            _hostSeq = synSeq + 1;
            _state = TcpState.SynReceived;

            _unackedSegments.Add(new UnackedSegment
            {
                SeqStart = synSeq,
                SeqEnd = _hostSeq,
                Flags = SlirpPacket.TcpFlagSyn | SlirpPacket.TcpFlagAck,
                Payload = [],
                MssOption = MaxSegmentSize,
                LastSentTicks = Environment.TickCount64,
            });

            synAckFrame = BuildFrame(
                synSeq,
                _guestNextSeq,
                SlirpPacket.TcpFlagSyn | SlirpPacket.TcpFlagAck,
                [],
                MaxSegmentSize);
        }

        if (synAckFrame is not null)
            _owner.EnqueueRx(synAckFrame, _generation);

        try
        {
            await _establishedTcs.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        Task sendTask = SendLoopAsync(ct);
        Task receiveTask = ReceiveLoopAsync(ct);
        await Task.WhenAll(sendTask, receiveTask).ConfigureAwait(false);
    }

    private async Task SendLoopAsync(CancellationToken ct)
    {
        try
        {
            await foreach (SendWorkItem item in _sendChannel.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                if (item.Data is { Length: > 0 } data)
                {
                    int sentTotal = 0;
                    while (sentTotal < data.Length)
                    {
                        int sent = await _socket!
                            .SendAsync(data.AsMemory(sentTotal), SocketFlags.None, ct)
                            .ConfigureAwait(false);
                        if (sent == 0)
                            break;
                        sentTotal += sent;
                    }

                    Interlocked.Add(ref _pendingSendBytes, -data.Length);
                }

                if (item.ShutdownSend)
                {
                    try
                    {
                        _socket!.Shutdown(SocketShutdown.Send);
                    }
                    catch (SocketException)
                    {
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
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
            CloseSession(sendRst: true);
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        byte[] recvBuffer = new byte[MaxSegmentSize * 4];
        try
        {
            while (!ct.IsCancellationRequested && Volatile.Read(ref _disposed) == 0)
            {
                int maxRead;
                lock (_gate)
                {
                    if (_state != TcpState.Established)
                        return;

                    uint inFlight = _hostSeq - _hostAckedSeq;
                    maxRead = _guestWindow > inFlight
                        ? (int)Math.Min(_guestWindow - inFlight, (uint)recvBuffer.Length)
                        : 0;

                    if (maxRead <= 0)
                        _rxPaused = true;
                }

                if (maxRead <= 0)
                {
                    await _rxResumeSignal.WaitAsync(ct).ConfigureAwait(false);
                    continue;
                }

                int bytesRead = await _socket!
                    .ReceiveAsync(recvBuffer.AsMemory(0, maxRead), SocketFlags.None, ct)
                    .ConfigureAwait(false);

                if (bytesRead > 0)
                {
                    _lastActivityTicks = Environment.TickCount64;
                    await _owner.Gate.WaitBandwidthAsync(bytesRead, ct).ConfigureAwait(false);
                    _owner.Gate.AddBytesIn(bytesRead);
                }

                if (bytesRead == 0)
                {
                    byte[]? finFrame = null;
                    lock (_gate)
                    {
                        if (_state != TcpState.Established || Volatile.Read(ref _disposed) != 0)
                            return;

                        uint finSeq = _hostSeq;
                        _hostSeq = finSeq + 1;
                        _state = TcpState.FinWaitGuestAck;
                        _finSentTicks = Environment.TickCount64;

                        _unackedSegments.Add(new UnackedSegment
                        {
                            SeqStart = finSeq,
                            SeqEnd = _hostSeq,
                            Flags = SlirpPacket.TcpFlagFin | SlirpPacket.TcpFlagAck,
                            Payload = [],
                            MssOption = null,
                            LastSentTicks = _finSentTicks,
                        });

                        finFrame = BuildFrame(
                            finSeq,
                            _guestNextSeq,
                            SlirpPacket.TcpFlagFin | SlirpPacket.TcpFlagAck,
                            []);
                    }

                    if (finFrame is not null)
                        _owner.EnqueueRx(finFrame, _generation);
                    return;
                }

                List<byte[]>? framesToSend = null;
                lock (_gate)
                {
                    if (_state != TcpState.Established || Volatile.Read(ref _disposed) != 0)
                        return;

                    int chunkLimit = Math.Min(MaxSegmentSize, Math.Max(1, (int)_guestWindow));
                    int offset = 0;
                    long now = Environment.TickCount64;

                    while (offset < bytesRead)
                    {
                        int chunkLen = Math.Min(chunkLimit, bytesRead - offset);
                        byte[] chunk = recvBuffer.AsSpan(offset, chunkLen).ToArray();
                        uint segSeq = _hostSeq;
                        _hostSeq = segSeq + (uint)chunkLen;

                        _unackedSegments.Add(new UnackedSegment
                        {
                            SeqStart = segSeq,
                            SeqEnd = _hostSeq,
                            Flags = SlirpPacket.TcpFlagPsh | SlirpPacket.TcpFlagAck,
                            Payload = chunk,
                            MssOption = null,
                            LastSentTicks = now,
                        });

                        framesToSend ??= [];
                        framesToSend.Add(BuildFrame(
                            segSeq,
                            _guestNextSeq,
                            SlirpPacket.TcpFlagPsh | SlirpPacket.TcpFlagAck,
                            chunk));
                        offset += chunkLen;
                    }
                }

                if (framesToSend is not null)
                {
                    foreach (byte[] frame in framesToSend)
                        _owner.EnqueueRx(frame, _generation);
                }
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
            CloseSession(sendRst: true);
        }
    }

    private void CloseSession(bool sendRst)
    {
        byte[]? rstFrame = null;
        lock (_gate)
        {
            if (_state == TcpState.Closed)
                return;

            if (sendRst && Volatile.Read(ref _disposed) == 0)
            {
                rstFrame = BuildFrame(
                    _hostSeq,
                    _guestNextSeq,
                    SlirpPacket.TcpFlagRst | SlirpPacket.TcpFlagAck,
                    []);
            }

            _state = TcpState.Closed;
            _unackedSegments.Clear();
        }

        if (rstFrame is not null)
            _owner.EnqueueRx(rstFrame, _generation);

        _owner.RemoveTcpSession(_key, this);
        Dispose();
    }

    private byte[] BuildFrame(
        uint seq,
        uint ack,
        byte flags,
        ReadOnlySpan<byte> payload,
        ushort? mssOption = null)
    {
        return SlirpPacket.BuildTcpFrame(
            _guestMac,
            SlirpNetworkBackend.GatewayMac,
            _key.RemoteIp,
            _key.GuestIp,
            _owner.NextIpId(),
            _key.RemotePort,
            _key.GuestPort,
            seq,
            ack,
            flags,
            HostWindowSize,
            payload,
            mssOption);
    }

    private static bool SeqBefore(uint a, uint b) => unchecked((int)(a - b)) < 0;

    private static bool SeqBeforeOrEqual(uint a, uint b) => unchecked((int)(a - b)) <= 0;

    private static bool SeqAfter(uint a, uint b) => unchecked((int)(a - b)) > 0;
}
