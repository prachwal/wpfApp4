using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace WpfApp4.Emu.Devices.Network;

/// <summary>Sparsowane żądanie DHCP wyodrębnione z pakietu BOOTP/DHCP.</summary>
internal readonly record struct DhcpRequestInfo(
    uint TransactionId,
    ushort Flags,
    uint ClientIp,
    uint RequestedIp,
    uint ServerId,
    byte MessageType,
    bool BroadcastReply);

/// <summary>Sparsowane zapytanie DNS (pierwszy rekord pytania).</summary>
internal readonly record struct DnsQueryInfo(
    ushort TransactionId,
    ushort Flags,
    string QName,
    ushort QType,
    ushort QClass,
    int QuestionEndOffset);

/// <summary>Parsery, generatory ramek L2–L4/L7 oraz sumy kontrolne RFC 1071 dla stosu SLIRP.</summary>
internal static class SlirpPacket
{
    public const int EthernetHeaderLength = 14;
    public const ushort EtherTypeIpv4 = 0x0800;
    public const ushort EtherTypeArp = 0x0806;

    public const int ArpPayloadLength = 28;
    public const ushort ArpHardwareEthernet = 1;
    public const ushort ArpOperationRequest = 1;
    public const ushort ArpOperationReply = 2;

    public const int Ipv4MinHeaderLength = 20;
    public const byte DefaultTtl = 64;
    public const byte ProtoIcmp = 1;
    public const byte ProtoTcp = 6;
    public const byte ProtoUdp = 17;

    public const int IcmpHeaderLength = 8;
    public const byte IcmpTypeEchoReply = 0;
    public const byte IcmpTypeEchoRequest = 8;

    public const int UdpHeaderLength = 8;

    public const int TcpMinHeaderLength = 20;
    public const byte TcpFlagFin = 0x01;
    public const byte TcpFlagSyn = 0x02;
    public const byte TcpFlagRst = 0x04;
    public const byte TcpFlagPsh = 0x08;
    public const byte TcpFlagAck = 0x10;
    public const byte TcpFlagUrg = 0x20;

    public const ushort DhcpServerPort = 67;
    public const ushort DhcpClientPort = 68;
    public const int BootpFixedHeaderLength = 236;
    public const int MinBootpDhcpPayloadLength = 300;
    public const uint DhcpMagicCookie = 0x63825363;

    public const byte DhcpOptionPad = 0;
    public const byte DhcpOptionSubnetMask = 1;
    public const byte DhcpOptionRouter = 3;
    public const byte DhcpOptionDns = 6;
    public const byte DhcpOptionRequestedIp = 50;
    public const byte DhcpOptionLeaseTime = 51;
    public const byte DhcpOptionMessageType = 53;
    public const byte DhcpOptionServerId = 54;
    public const byte DhcpOptionParamRequestList = 55;
    public const byte DhcpOptionEnd = 255;

    public const byte DhcpDiscover = 1;
    public const byte DhcpOffer = 2;
    public const byte DhcpRequest = 3;
    public const byte DhcpDecline = 4;
    public const byte DhcpAck = 5;
    public const byte DhcpNak = 6;
    public const byte DhcpRelease = 7;

    public const ushort DnsPort = 53;
    public const int DnsHeaderLength = 12;
    public const ushort DnsTypeA = 1;
    public const ushort DnsClassIn = 1;
    public const byte DnsRcodeNoError = 0;
    public const byte DnsRcodeFormatError = 1;
    public const byte DnsRcodeServerFailure = 2;
    public const byte DnsRcodeNxDomain = 3;
    public const byte DnsRcodeNotImplemented = 4;

    public static ushort ComputeChecksum(ReadOnlySpan<byte> data)
    {
        uint sum = SumWords(0, data);
        return FoldChecksum(sum);
    }

    public static ushort ComputePseudoHeaderChecksum(
        uint srcIp,
        uint dstIp,
        byte protocol,
        ReadOnlySpan<byte> payload)
    {
        uint sum = 0;
        sum += srcIp >> 16;
        sum += srcIp & 0xFFFF;
        sum += dstIp >> 16;
        sum += dstIp & 0xFFFF;
        sum += protocol;
        sum += (uint)payload.Length;
        sum = SumWords(sum, payload);
        return FoldChecksum(sum);
    }

    public static IPAddress UInt32ToIPAddress(uint ip)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, ip);
        return new IPAddress(bytes);
    }

    public static bool TryIPAddressToUInt32(IPAddress address, out uint ip)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            ip = 0;
            return false;
        }

        Span<byte> bytes = stackalloc byte[4];
        if (!address.TryWriteBytes(bytes, out int written) || written != 4)
        {
            ip = 0;
            return false;
        }

        ip = BinaryPrimitives.ReadUInt32BigEndian(bytes);
        return true;
    }

    public static bool IsBroadcastMac(ReadOnlySpan<byte> mac) =>
        mac.Length == 6
        && mac[0] == 0xFF
        && mac[1] == 0xFF
        && mac[2] == 0xFF
        && mac[3] == 0xFF
        && mac[4] == 0xFF
        && mac[5] == 0xFF;

    public static bool IsZeroMac(ReadOnlySpan<byte> mac) =>
        mac.Length == 6
        && mac[0] == 0
        && mac[1] == 0
        && mac[2] == 0
        && mac[3] == 0
        && mac[4] == 0
        && mac[5] == 0;

    public static bool TryParseEthernet(
        ReadOnlySpan<byte> frame,
        out ReadOnlySpan<byte> dstMac,
        out ReadOnlySpan<byte> srcMac,
        out ushort etherType,
        out ReadOnlySpan<byte> payload)
    {
        if (frame.Length < EthernetHeaderLength)
        {
            dstMac = default;
            srcMac = default;
            etherType = 0;
            payload = default;
            return false;
        }

        dstMac = frame[..6];
        srcMac = frame.Slice(6, 6);
        etherType = BinaryPrimitives.ReadUInt16BigEndian(frame.Slice(12, 2));
        payload = frame[EthernetHeaderLength..];
        return true;
    }

    public static void WriteEthernetHeader(
        Span<byte> destination,
        ReadOnlySpan<byte> dstMac,
        ReadOnlySpan<byte> srcMac,
        ushort etherType)
    {
        dstMac.CopyTo(destination[..6]);
        srcMac.CopyTo(destination.Slice(6, 6));
        BinaryPrimitives.WriteUInt16BigEndian(destination.Slice(12, 2), etherType);
    }

    public static bool TryParseArp(
        ReadOnlySpan<byte> payload,
        out ushort operation,
        out ReadOnlySpan<byte> senderMac,
        out uint senderIp,
        out ReadOnlySpan<byte> targetMac,
        out uint targetIp)
    {
        if (payload.Length < ArpPayloadLength)
        {
            operation = 0;
            senderMac = default;
            senderIp = 0;
            targetMac = default;
            targetIp = 0;
            return false;
        }

        ushort htype = BinaryPrimitives.ReadUInt16BigEndian(payload[..2]);
        ushort ptype = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(2, 2));
        byte hlen = payload[4];
        byte plen = payload[5];

        if (htype != ArpHardwareEthernet || ptype != EtherTypeIpv4 || hlen != 6 || plen != 4)
        {
            operation = 0;
            senderMac = default;
            senderIp = 0;
            targetMac = default;
            targetIp = 0;
            return false;
        }

        operation = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(6, 2));
        senderMac = payload.Slice(8, 6);
        senderIp = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(14, 4));
        targetMac = payload.Slice(18, 6);
        targetIp = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(24, 4));
        return true;
    }

    public static byte[] BuildArpReply(
        ReadOnlySpan<byte> dstMac,
        ReadOnlySpan<byte> srcMac,
        uint senderIp,
        ReadOnlySpan<byte> targetMac,
        uint targetIp)
    {
        byte[] frame = new byte[EthernetHeaderLength + ArpPayloadLength];
        WriteEthernetHeader(frame, dstMac, srcMac, EtherTypeArp);

        Span<byte> arp = frame.AsSpan(EthernetHeaderLength, ArpPayloadLength);
        BinaryPrimitives.WriteUInt16BigEndian(arp[..2], ArpHardwareEthernet);
        BinaryPrimitives.WriteUInt16BigEndian(arp.Slice(2, 2), EtherTypeIpv4);
        arp[4] = 6;
        arp[5] = 4;
        BinaryPrimitives.WriteUInt16BigEndian(arp.Slice(6, 2), ArpOperationReply);
        srcMac.CopyTo(arp.Slice(8, 6));
        BinaryPrimitives.WriteUInt32BigEndian(arp.Slice(14, 4), senderIp);
        targetMac.CopyTo(arp.Slice(18, 6));
        BinaryPrimitives.WriteUInt32BigEndian(arp.Slice(24, 4), targetIp);
        return frame;
    }

    public static bool TryParseIpv4(
        ReadOnlySpan<byte> payload,
        out byte protocol,
        out uint srcIp,
        out uint dstIp,
        out ReadOnlySpan<byte> ipPayload)
    {
        if (payload.Length < Ipv4MinHeaderLength)
        {
            protocol = 0;
            srcIp = 0;
            dstIp = 0;
            ipPayload = default;
            return false;
        }

        byte verIhl = payload[0];
        if ((verIhl >> 4) != 4)
        {
            protocol = 0;
            srcIp = 0;
            dstIp = 0;
            ipPayload = default;
            return false;
        }

        int ihl = (verIhl & 0x0F) * 4;
        if (ihl < Ipv4MinHeaderLength || ihl > payload.Length)
        {
            protocol = 0;
            srcIp = 0;
            dstIp = 0;
            ipPayload = default;
            return false;
        }

        ushort totalLength = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(2, 2));
        if (totalLength < ihl || totalLength > payload.Length)
        {
            protocol = 0;
            srcIp = 0;
            dstIp = 0;
            ipPayload = default;
            return false;
        }

        // Odrzuć pofragmentowane datagramy (MF lub niezerowy offset fragmentu).
        ushort flagsFrag = BinaryPrimitives.ReadUInt16BigEndian(payload.Slice(6, 2));
        if ((flagsFrag & 0x3FFF) != 0)
        {
            protocol = 0;
            srcIp = 0;
            dstIp = 0;
            ipPayload = default;
            return false;
        }

        if (ComputeChecksum(payload[..ihl]) != 0)
        {
            protocol = 0;
            srcIp = 0;
            dstIp = 0;
            ipPayload = default;
            return false;
        }

        protocol = payload[9];
        srcIp = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(12, 4));
        dstIp = BinaryPrimitives.ReadUInt32BigEndian(payload.Slice(16, 4));
        ipPayload = payload[ihl..totalLength];
        return true;
    }

    public static void WriteIpv4Header(
        Span<byte> destination,
        int payloadLength,
        byte protocol,
        ushort ipId,
        uint srcIp,
        uint dstIp)
    {
        Span<byte> ip = destination[..Ipv4MinHeaderLength];
        ip[0] = 0x45;
        ip[1] = 0x00;
        BinaryPrimitives.WriteUInt16BigEndian(ip.Slice(2, 2), (ushort)(Ipv4MinHeaderLength + payloadLength));
        BinaryPrimitives.WriteUInt16BigEndian(ip.Slice(4, 2), ipId);
        BinaryPrimitives.WriteUInt16BigEndian(ip.Slice(6, 2), 0x0000);
        ip[8] = DefaultTtl;
        ip[9] = protocol;
        ip[10] = 0;
        ip[11] = 0;
        BinaryPrimitives.WriteUInt32BigEndian(ip.Slice(12, 4), srcIp);
        BinaryPrimitives.WriteUInt32BigEndian(ip.Slice(16, 4), dstIp);
        ushort checksum = ComputeChecksum(ip);
        BinaryPrimitives.WriteUInt16BigEndian(ip.Slice(10, 2), checksum);
    }

    public static bool TryParseIcmpEcho(
        ReadOnlySpan<byte> ipPayload,
        out byte type,
        out byte code,
        out ushort identifier,
        out ushort sequence,
        out ReadOnlySpan<byte> echoData)
    {
        if (ipPayload.Length < IcmpHeaderLength || ComputeChecksum(ipPayload) != 0)
        {
            type = 0;
            code = 0;
            identifier = 0;
            sequence = 0;
            echoData = default;
            return false;
        }

        type = ipPayload[0];
        code = ipPayload[1];
        identifier = BinaryPrimitives.ReadUInt16BigEndian(ipPayload.Slice(4, 2));
        sequence = BinaryPrimitives.ReadUInt16BigEndian(ipPayload.Slice(6, 2));
        echoData = ipPayload[IcmpHeaderLength..];
        return true;
    }

    public static byte[] BuildIcmpEchoReplyFrame(
        ReadOnlySpan<byte> dstMac,
        ReadOnlySpan<byte> srcMac,
        uint srcIp,
        uint dstIp,
        ushort ipId,
        ushort identifier,
        ushort sequence,
        ReadOnlySpan<byte> echoData)
    {
        int icmpLength = IcmpHeaderLength + echoData.Length;
        byte[] frame = new byte[EthernetHeaderLength + Ipv4MinHeaderLength + icmpLength];
        WriteEthernetHeader(frame, dstMac, srcMac, EtherTypeIpv4);
        WriteIpv4Header(frame.AsSpan(EthernetHeaderLength), icmpLength, ProtoIcmp, ipId, srcIp, dstIp);

        Span<byte> icmp = frame.AsSpan(EthernetHeaderLength + Ipv4MinHeaderLength, icmpLength);
        icmp[0] = IcmpTypeEchoReply;
        icmp[1] = 0;
        icmp[2] = 0;
        icmp[3] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(icmp.Slice(4, 2), identifier);
        BinaryPrimitives.WriteUInt16BigEndian(icmp.Slice(6, 2), sequence);
        echoData.CopyTo(icmp[IcmpHeaderLength..]);
        ushort checksum = ComputeChecksum(icmp);
        BinaryPrimitives.WriteUInt16BigEndian(icmp.Slice(2, 2), checksum);
        return frame;
    }

    public static bool TryParseUdp(
        ReadOnlySpan<byte> ipPayload,
        uint srcIp,
        uint dstIp,
        out ushort srcPort,
        out ushort dstPort,
        out ReadOnlySpan<byte> udpPayload)
    {
        if (ipPayload.Length < UdpHeaderLength)
        {
            srcPort = 0;
            dstPort = 0;
            udpPayload = default;
            return false;
        }

        ushort udpLength = BinaryPrimitives.ReadUInt16BigEndian(ipPayload.Slice(4, 2));
        if (udpLength < UdpHeaderLength || udpLength > ipPayload.Length)
        {
            srcPort = 0;
            dstPort = 0;
            udpPayload = default;
            return false;
        }

        ushort checksum = BinaryPrimitives.ReadUInt16BigEndian(ipPayload.Slice(6, 2));
        if (checksum != 0 && ComputePseudoHeaderChecksum(srcIp, dstIp, ProtoUdp, ipPayload[..udpLength]) != 0)
        {
            srcPort = 0;
            dstPort = 0;
            udpPayload = default;
            return false;
        }

        srcPort = BinaryPrimitives.ReadUInt16BigEndian(ipPayload[..2]);
        dstPort = BinaryPrimitives.ReadUInt16BigEndian(ipPayload.Slice(2, 2));
        udpPayload = ipPayload[UdpHeaderLength..udpLength];
        return true;
    }

    public static byte[] BuildUdpFrame(
        ReadOnlySpan<byte> dstMac,
        ReadOnlySpan<byte> srcMac,
        uint srcIp,
        uint dstIp,
        ushort ipId,
        ushort srcPort,
        ushort dstPort,
        ReadOnlySpan<byte> udpPayload)
    {
        int udpLength = UdpHeaderLength + udpPayload.Length;
        byte[] frame = new byte[EthernetHeaderLength + Ipv4MinHeaderLength + udpLength];
        WriteEthernetHeader(frame, dstMac, srcMac, EtherTypeIpv4);
        WriteIpv4Header(frame.AsSpan(EthernetHeaderLength), udpLength, ProtoUdp, ipId, srcIp, dstIp);

        Span<byte> udp = frame.AsSpan(EthernetHeaderLength + Ipv4MinHeaderLength, udpLength);
        BinaryPrimitives.WriteUInt16BigEndian(udp[..2], srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(udp.Slice(2, 2), dstPort);
        BinaryPrimitives.WriteUInt16BigEndian(udp.Slice(4, 2), (ushort)udpLength);
        udp[6] = 0;
        udp[7] = 0;
        udpPayload.CopyTo(udp[UdpHeaderLength..]);

        ushort checksum = ComputePseudoHeaderChecksum(srcIp, dstIp, ProtoUdp, udp);
        if (checksum == 0)
            checksum = 0xFFFF;
        BinaryPrimitives.WriteUInt16BigEndian(udp.Slice(6, 2), checksum);
        return frame;
    }

    public static bool TryParseDhcpRequest(
        ReadOnlySpan<byte> udpPayload,
        out ReadOnlySpan<byte> clientMac,
        out DhcpRequestInfo info)
    {
        if (udpPayload.Length < BootpFixedHeaderLength + 4
            || udpPayload[0] != 1 // BOOTREQUEST
            || udpPayload[1] != 1 // Ethernet
            || udpPayload[2] != 6 // MAC length
            || BinaryPrimitives.ReadUInt32BigEndian(udpPayload.Slice(BootpFixedHeaderLength, 4)) != DhcpMagicCookie)
        {
            clientMac = default;
            info = default;
            return false;
        }

        uint xid = BinaryPrimitives.ReadUInt32BigEndian(udpPayload.Slice(4, 4));
        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(udpPayload.Slice(10, 2));
        uint ciaddr = BinaryPrimitives.ReadUInt32BigEndian(udpPayload.Slice(12, 4));
        clientMac = udpPayload.Slice(28, 6);

        byte messageType = 0;
        uint requestedIp = 0;
        uint serverId = 0;

        ReadOnlySpan<byte> options = udpPayload[(BootpFixedHeaderLength + 4)..];
        int i = 0;
        while (i < options.Length)
        {
            byte code = options[i++];
            if (code == DhcpOptionPad)
                continue;
            if (code == DhcpOptionEnd)
                break;
            if (i >= options.Length)
                break;

            byte len = options[i++];
            if (i + len > options.Length)
                break;

            ReadOnlySpan<byte> value = options.Slice(i, len);
            switch (code)
            {
                case DhcpOptionMessageType when len >= 1:
                    messageType = value[0];
                    break;
                case DhcpOptionRequestedIp when len == 4:
                    requestedIp = BinaryPrimitives.ReadUInt32BigEndian(value);
                    break;
                case DhcpOptionServerId when len == 4:
                    serverId = BinaryPrimitives.ReadUInt32BigEndian(value);
                    break;
            }

            i += len;
        }

        if (messageType == 0)
        {
            clientMac = default;
            info = default;
            return false;
        }

        bool broadcastReply = (flags & 0x8000) != 0;
        info = new DhcpRequestInfo(xid, flags, ciaddr, requestedIp, serverId, messageType, broadcastReply);
        return true;
    }

    public static byte[] BuildDhcpReplyFrame(
        ReadOnlySpan<byte> clientMac,
        ReadOnlySpan<byte> serverMac,
        ushort ipId,
        uint transactionId,
        ushort flags,
        byte messageType,
        uint assignedIp,
        uint serverIp,
        uint netmask,
        uint dnsIp,
        uint leaseSeconds = 86400)
    {
        Span<byte> dhcp = stackalloc byte[MinBootpDhcpPayloadLength];
        dhcp.Clear();

        dhcp[0] = 2; // BOOTREPLY
        dhcp[1] = 1; // Ethernet
        dhcp[2] = 6; // HLEN
        dhcp[3] = 0; // HOPS
        BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(4, 4), transactionId);
        BinaryPrimitives.WriteUInt16BigEndian(dhcp.Slice(10, 2), flags);
        if (messageType != DhcpNak)
            BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(16, 4), assignedIp); // yiaddr
        BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(20, 4), serverIp); // siaddr
        clientMac.CopyTo(dhcp.Slice(28, 6));
        BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(BootpFixedHeaderLength, 4), DhcpMagicCookie);

        int pos = BootpFixedHeaderLength + 4;

        // Option 53: DHCP Message Type
        dhcp[pos++] = DhcpOptionMessageType;
        dhcp[pos++] = 1;
        dhcp[pos++] = messageType;

        // Option 54: Server Identifier
        dhcp[pos++] = DhcpOptionServerId;
        dhcp[pos++] = 4;
        BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(pos, 4), serverIp);
        pos += 4;

        if (messageType != DhcpNak)
        {
            // Option 51: Lease Time
            dhcp[pos++] = DhcpOptionLeaseTime;
            dhcp[pos++] = 4;
            BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(pos, 4), leaseSeconds);
            pos += 4;

            // Option 1: Subnet Mask
            dhcp[pos++] = DhcpOptionSubnetMask;
            dhcp[pos++] = 4;
            BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(pos, 4), netmask);
            pos += 4;

            // Option 3: Router
            dhcp[pos++] = DhcpOptionRouter;
            dhcp[pos++] = 4;
            BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(pos, 4), serverIp);
            pos += 4;

            // Option 6: DNS Server
            dhcp[pos++] = DhcpOptionDns;
            dhcp[pos++] = 4;
            BinaryPrimitives.WriteUInt32BigEndian(dhcp.Slice(pos, 4), dnsIp);
            pos += 4;
        }

        dhcp[pos] = DhcpOptionEnd;

        bool broadcast = (flags & 0x8000) != 0 || messageType == DhcpNak;
        ReadOnlySpan<byte> broadcastMac = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];
        ReadOnlySpan<byte> dstMac = broadcast ? broadcastMac : clientMac;
        uint dstIp = broadcast ? 0xFFFFFFFFu : assignedIp;

        return BuildUdpFrame(
            dstMac,
            serverMac,
            serverIp,
            dstIp,
            ipId,
            DhcpServerPort,
            DhcpClientPort,
            dhcp);
    }

    public static bool TryParseDnsQuery(ReadOnlySpan<byte> udpPayload, out DnsQueryInfo query)
    {
        if (udpPayload.Length < DnsHeaderLength)
        {
            query = default;
            return false;
        }

        ushort id = BinaryPrimitives.ReadUInt16BigEndian(udpPayload[..2]);
        ushort flags = BinaryPrimitives.ReadUInt16BigEndian(udpPayload.Slice(2, 2));
        ushort qdCount = BinaryPrimitives.ReadUInt16BigEndian(udpPayload.Slice(4, 2));

        // Wymagane zapytanie standardowe (QR == 0, Opcode == 0) z co najmniej jednym pytaniem.
        if ((flags & 0xF800) != 0 || qdCount == 0)
        {
            query = default;
            return false;
        }

        int offset = DnsHeaderLength;
        if (!TryParseDnsName(udpPayload, ref offset, out string qname))
        {
            query = default;
            return false;
        }

        if (offset + 4 > udpPayload.Length)
        {
            query = default;
            return false;
        }

        ushort qtype = BinaryPrimitives.ReadUInt16BigEndian(udpPayload.Slice(offset, 2));
        ushort qclass = BinaryPrimitives.ReadUInt16BigEndian(udpPayload.Slice(offset + 2, 2));
        int questionEnd = offset + 4;

        query = new DnsQueryInfo(id, flags, qname, qtype, qclass, questionEnd);
        return true;
    }

    /// <summary>
    /// Reads the name of a question. The guest is not trusted: compression pointers are refused (a question has none), a name is at most 253 characters,
    /// a label at most 63 and only letters, digits, '-', '_' and '*' are accepted, so nothing odd reaches the resolver.
    /// </summary>
    public static bool TryParseDnsName(ReadOnlySpan<byte> packet, ref int offset, out string name)
    {
        var sb = new StringBuilder();
        int current = offset;
        while (true)
        {
            if ((uint)current >= (uint)packet.Length)
            {
                name = string.Empty;
                return false;
            }

            byte len = packet[current];
            if (len == 0)
            {
                offset = current + 1;
                name = sb.ToString();
                return sb.Length > 0;
            }

            if (len > 63 || current + 1 + len > packet.Length || sb.Length + len + 1 > 253)
            {
                name = string.Empty;
                return false;
            }

            if (sb.Length > 0)
                sb.Append('.');

            for (int i = 0; i < len; i++)
            {
                byte c = packet[current + 1 + i];
                bool ok = c is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z' or >= (byte)'0' and <= (byte)'9' or (byte)'-' or (byte)'_' or (byte)'*';
                if (!ok)
                {
                    name = string.Empty;
                    return false;
                }

                sb.Append((char)c);
            }

            current += 1 + len;
        }
    }

    public static byte[] BuildDnsResponseFrame(
        ReadOnlySpan<byte> dstMac,
        ReadOnlySpan<byte> srcMac,
        uint srcIp,
        uint dstIp,
        ushort ipId,
        ushort dstPort,
        ushort transactionId,
        ushort queryFlags,
        ReadOnlySpan<byte> questionSection,
        byte rcode,
        ReadOnlySpan<uint> ipv4Answers,
        uint ttlSeconds = 60)
    {
        const int answerRecordLength = 16; // 2 (ptr) + 2 (type) + 2 (class) + 4 (ttl) + 2 (rdlen) + 4 (ip)
        int dnsLength = DnsHeaderLength + questionSection.Length + (ipv4Answers.Length * answerRecordLength);
        byte[] dns = new byte[dnsLength];

        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(0, 2), transactionId);
        ushort respFlags = (ushort)(0x8000 | (queryFlags & 0x0100) | 0x0080 | (rcode & 0x0F));
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(2, 2), respFlags);
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(4, 2), 1); // QDCOUNT
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(6, 2), (ushort)ipv4Answers.Length); // ANCOUNT
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(8, 2), 0); // NSCOUNT
        BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(10, 2), 0); // ARCOUNT

        questionSection.CopyTo(dns.AsSpan(DnsHeaderLength));

        int pos = DnsHeaderLength + questionSection.Length;
        for (int i = 0; i < ipv4Answers.Length; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(pos, 2), 0xC00C); // wskaźnik do QNAME pod offsetem 12
            BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(pos + 2, 2), DnsTypeA);
            BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(pos + 4, 2), DnsClassIn);
            BinaryPrimitives.WriteUInt32BigEndian(dns.AsSpan(pos + 6, 4), ttlSeconds);
            BinaryPrimitives.WriteUInt16BigEndian(dns.AsSpan(pos + 10, 2), 4);
            BinaryPrimitives.WriteUInt32BigEndian(dns.AsSpan(pos + 12, 4), ipv4Answers[i]);
            pos += answerRecordLength;
        }

        return BuildUdpFrame(
            dstMac,
            srcMac,
            srcIp,
            dstIp,
            ipId,
            DnsPort,
            dstPort,
            dns);
    }

    public static bool TryParseTcp(
        ReadOnlySpan<byte> ipPayload,
        uint srcIp,
        uint dstIp,
        out ushort srcPort,
        out ushort dstPort,
        out uint sequenceNumber,
        out uint acknowledgmentNumber,
        out byte flags,
        out ushort window,
        out ReadOnlySpan<byte> tcpPayload)
    {
        if (ipPayload.Length < TcpMinHeaderLength)
        {
            srcPort = 0;
            dstPort = 0;
            sequenceNumber = 0;
            acknowledgmentNumber = 0;
            flags = 0;
            window = 0;
            tcpPayload = default;
            return false;
        }

        int dataOffset = (ipPayload[12] >> 4) * 4;
        if (dataOffset < TcpMinHeaderLength || dataOffset > ipPayload.Length)
        {
            srcPort = 0;
            dstPort = 0;
            sequenceNumber = 0;
            acknowledgmentNumber = 0;
            flags = 0;
            window = 0;
            tcpPayload = default;
            return false;
        }

        if (ComputePseudoHeaderChecksum(srcIp, dstIp, ProtoTcp, ipPayload) != 0)
        {
            srcPort = 0;
            dstPort = 0;
            sequenceNumber = 0;
            acknowledgmentNumber = 0;
            flags = 0;
            window = 0;
            tcpPayload = default;
            return false;
        }

        srcPort = BinaryPrimitives.ReadUInt16BigEndian(ipPayload[..2]);
        dstPort = BinaryPrimitives.ReadUInt16BigEndian(ipPayload.Slice(2, 2));
        sequenceNumber = BinaryPrimitives.ReadUInt32BigEndian(ipPayload.Slice(4, 4));
        acknowledgmentNumber = BinaryPrimitives.ReadUInt32BigEndian(ipPayload.Slice(8, 4));
        flags = (byte)(ipPayload[13] & 0x3F);
        window = BinaryPrimitives.ReadUInt16BigEndian(ipPayload.Slice(14, 2));
        tcpPayload = ipPayload[dataOffset..];
        return true;
    }

    public static byte[] BuildTcpFrame(
        ReadOnlySpan<byte> dstMac,
        ReadOnlySpan<byte> srcMac,
        uint srcIp,
        uint dstIp,
        ushort ipId,
        ushort srcPort,
        ushort dstPort,
        uint sequenceNumber,
        uint acknowledgmentNumber,
        byte flags,
        ushort window,
        ReadOnlySpan<byte> tcpPayload,
        ushort? mssOption = null)
    {
        int optionsLength = mssOption.HasValue ? 4 : 0;
        int tcpHeaderLength = TcpMinHeaderLength + optionsLength;
        int tcpLength = tcpHeaderLength + tcpPayload.Length;

        byte[] frame = new byte[EthernetHeaderLength + Ipv4MinHeaderLength + tcpLength];
        WriteEthernetHeader(frame, dstMac, srcMac, EtherTypeIpv4);
        WriteIpv4Header(frame.AsSpan(EthernetHeaderLength), tcpLength, ProtoTcp, ipId, srcIp, dstIp);

        Span<byte> tcp = frame.AsSpan(EthernetHeaderLength + Ipv4MinHeaderLength, tcpLength);
        BinaryPrimitives.WriteUInt16BigEndian(tcp[..2], srcPort);
        BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(2, 2), dstPort);
        BinaryPrimitives.WriteUInt32BigEndian(tcp.Slice(4, 4), sequenceNumber);
        BinaryPrimitives.WriteUInt32BigEndian(tcp.Slice(8, 4), acknowledgmentNumber);
        tcp[12] = (byte)((tcpHeaderLength / 4) << 4);
        tcp[13] = flags;
        BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(14, 2), window);
        tcp[16] = 0;
        tcp[17] = 0;
        tcp[18] = 0;
        tcp[19] = 0;

        if (mssOption.HasValue)
        {
            tcp[20] = 2; // MSS option kind
            tcp[21] = 4; // length
            BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(22, 2), mssOption.Value);
        }

        tcpPayload.CopyTo(tcp[tcpHeaderLength..]);
        ushort checksum = ComputePseudoHeaderChecksum(srcIp, dstIp, ProtoTcp, tcp);
        BinaryPrimitives.WriteUInt16BigEndian(tcp.Slice(16, 2), checksum);
        return frame;
    }

    private static uint SumWords(uint sum, ReadOnlySpan<byte> data)
    {
        int i = 0;
        int evenLen = data.Length & ~1;
        while (i < evenLen)
        {
            sum += (uint)((data[i] << 8) | data[i + 1]);
            i += 2;
        }

        if (i < data.Length)
            sum += (uint)(data[i] << 8);

        return sum;
    }

    private static ushort FoldChecksum(uint sum)
    {
        while ((sum >> 16) != 0)
            sum = (sum & 0xFFFF) + (sum >> 16);
        return (ushort)~sum;
    }
}
