namespace WpfApp4.Emu.Machines.Atari800;

/// <summary>Transakcja systemowego SIO przesyłana przez NetSIO.</summary>
internal sealed class NetSioTransaction(NetSioHub hub)
{
    // The XL OS SIO routine, which the $E459 trap replaces, sends an unanswered command frame again (CRETRI = 13,
    // "number of command frame retries" in the OS listing). FujiNet-PC relies on it: it ignores the first status
    // command of the CONFIG boot. Not emulated: the retry after a NAK and the device retry (DRETRI = 1).
    private const int CommandFrameRetries = 13;
    private byte _sequence;
    private int _writeSize;

    /// <summary>
    /// How long to wait for a synchronisation response (100 ms, as in netsiohub). Tests with a stand-in device raise it,
    /// so that a busy computer does not turn a late answer into a lost one.
    /// </summary>
    public TimeSpan SynchronizationTimeout { get; set; } = TimeSpan.FromMilliseconds(100);
    private readonly Queue<byte> _bytes = new();

    public async Task<int> ExecuteAsync(byte device, byte command, byte aux1, byte aux2,
        byte direction, byte[] data, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            _bytes.Clear();
            hub.ClearIncoming();
            // A program with its own SIO routine (level B) may have left another speed behind.
            if (!hub.SetSpeed(NetSioHub.StandardBaud)) return 138;
            byte[] frame = [device, command, aux1, aux2, 0];
            frame[4] = Checksum(frame.AsSpan(0, 4));
            byte ack = 0;
            for (int attempt = 0; attempt <= CommandFrameRetries && ack == 0; attempt++)
            {
                if (!hub.Send(0x11, []) || !hub.Send(0x02, frame)) return 138;
                byte commandSequence = _sequence++;
                if (!hub.Send(0x18, [commandSequence])) return 138;
                ack = await WaitForSyncAsync(commandSequence, limit.Token).ConfigureAwait(false);
            }

            if (ack != (byte)'A') return ack == (byte)'N' ? 139 : 138;

            if ((direction & 0x80) != 0 && data.Length > 0)
            {
                for (int offset = 0; offset < data.Length; offset += 512)
                    if (!hub.Send(0x02, data.AsSpan(offset, Math.Min(512, data.Length - offset)))) return 138;
                byte dataSequence = _sequence++;
                if (!hub.Send(0x09, [Checksum(data), dataSequence])) return 138;
                ack = await WaitForSyncAsync(dataSequence, limit.Token).ConfigureAwait(false);
                if (ack != (byte)'A') return ack == (byte)'N' ? 139 : 138;
            }

            byte completion = await ReadByteAsync(limit.Token).ConfigureAwait(false);
            if (completion != (byte)'C') return completion == (byte)'E' ? 144 : 138;
            if ((direction & 0x40) != 0 && data.Length > 0)
            {
                for (int index = 0; index < data.Length; index++)
                    data[index] = await ReadByteAsync(limit.Token).ConfigureAwait(false);
                if (await ReadByteAsync(limit.Token).ConfigureAwait(false) != Checksum(data)) return 143;
            }
            return 1;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return 138; }
    }

    /// <summary>
    /// Sends <paramref name="type"/> with <paramref name="prefix"/> and a new synchronisation number, and waits up to
    /// <see cref="SynchronizationTimeout"/> for the response. Ack is 0 when nobody takes the command. WriteSize is the number of bytes (data and
    /// checksum) after which the next synchronisation is due.
    /// </summary>
    public async Task<(byte Ack, int WriteSize)> SynchronizeAsync(byte type, byte[] prefix, CancellationToken cancellationToken)
    {
        byte sequence = _sequence++;
        if (!hub.Send(type, [.. prefix, sequence])) return (0, 0);
        byte ack = await WaitForSyncAsync(sequence, cancellationToken).ConfigureAwait(false);
        return (ack, ack == 0 ? 0 : _writeSize);
    }

    private async Task<byte> WaitForSyncAsync(byte sequence, CancellationToken cancellationToken)
    {
        using var syncTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        syncTimeout.CancelAfter(SynchronizationTimeout);
        try
        {
            while (true)
            {
                byte[] packet = await hub.ReceiveAsync(syncTimeout.Token).ConfigureAwait(false);
                if (packet.Length >= 6 && packet[0] == 0x81 && packet[1] == sequence)
                {
                    if (packet[2] != 1) return 0;
                    _writeSize = packet[4] | packet[5] << 8;
                    return packet[3];
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return 0; }
    }

    private async Task<byte> ReadByteAsync(CancellationToken cancellationToken)
    {
        while (_bytes.Count == 0)
        {
            byte[] packet = await hub.ReceiveAsync(cancellationToken).ConfigureAwait(false);
            if (packet[0] is not (0x01 or 0x02)) continue;
            for (int index = 1; index < packet.Length; index++) _bytes.Enqueue(packet[index]);
        }
        return _bytes.Dequeue();
    }

    private static byte Checksum(ReadOnlySpan<byte> data)
    {
        int checksum = 0;
        foreach (byte value in data)
        {
            checksum += value;
            checksum = (checksum & 0xFF) + (checksum >> 8);
        }
        return (byte)checksum;
    }
}
