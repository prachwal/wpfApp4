using System.Buffers.Binary;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Ay;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// Full ZX Spectrum snapshot persistence: native .zxstate JSON format plus standard .sna (48K/128K)
/// and .z80 (v1/v2/v3, 48K/128K) snapshot loaders.
/// </summary>
public sealed record ZxSaveState(
    int Version,
    string ModelId,
    long TotalCycles,
    CpuSnapshot Cpu,
    ZxMemoryStateSnapshot Memory,
    ZxUlaStateSnapshot Ula,
    Ay38910StateSnapshot? Ay,
    ZxInterface1State? Interface1 = null,
    string?[]? MicrodrivePaths = null)
{
    public const int CurrentVersion = 1;
    public const int SnaHeaderSize = 27;
    public const int Sna48Size = SnaHeaderSize + (3 * ZxMemory.BankSize); // 49,179 bytes
    public const int Sna128ShortSize = Sna48Size + 4 + (5 * ZxMemory.BankSize); // 131,103 bytes
    public const int Sna128LongSize = Sna48Size + 4 + (6 * ZxMemory.BankSize); // 147,487 bytes

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        PropertyNameCaseInsensitive = true
    };

    public byte[] Serialize() => JsonSerializer.SerializeToUtf8Bytes(this, JsonOptions);

    public static ZxSaveState Deserialize(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        ZxSaveState state = JsonSerializer.Deserialize<ZxSaveState>(data, JsonOptions)
            ?? throw new InvalidDataException("Invalid ZX Spectrum save state file.");
        if (state.Version != CurrentVersion)
        {
            throw new InvalidDataException($"Unsupported save state version {state.Version} (expected {CurrentVersion}).");
        }

        if (string.IsNullOrWhiteSpace(state.ModelId) || state.Cpu is null || state.Memory is null || state.Ula is null)
        {
            throw new InvalidDataException("Incomplete ZX Spectrum save state payload.");
        }

        return state;
    }

    public static ZxSaveState Capture(ZxBus bus, CpuZ80 cpu, long totalCycles = 0)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);

        return new ZxSaveState(
            CurrentVersion,
            bus.Model.Id,
            totalCycles,
            cpu.Capture(),
            bus.Memory.CaptureState(),
            bus.Ula.CaptureState(),
            bus.Ay?.CaptureState(),
            bus.Interface1?.CaptureState());
    }

    public void Restore(ZxBus bus, CpuZ80 cpu)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);

        if (!string.Equals(ModelId, bus.Model.Id, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Save state model '{ModelId}' does not match active model '{bus.Model.Id}'.");
        }

        bus.Memory.RestoreState(Memory);
        if (Interface1 is not null)
        {
            if (bus.Interface1 is null) throw new InvalidDataException("The save state requires Interface 1.");
            bus.Interface1.RestoreState(Interface1);
        }
        else bus.Interface1?.Reset();
        bus.Ula.RestoreState(Ula);
        bus.Keyboard.Reset();
        if (bus.Ay is not null && Ay is not null)
        {
            bus.Ay.RestoreState(Ay);
        }
        else
        {
            bus.Ay?.Reset();
        }

        cpu.Restore(Cpu);
        bus.RefreshFrame();
        cpu.SetIrq(bus.Ula.InterruptActive);
    }

    public static ZxSpectrumModel DetectSnaRequiredModel(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return data.Length switch
        {
            Sna48Size => ZxSpectrumModel.Spectrum48,
            Sna128ShortSize or Sna128LongSize => ZxSpectrumModel.Spectrum128,
            _ => throw new InvalidDataException($"Unsupported SNA snapshot size: {data.Length} bytes.")
        };
    }

    public static void LoadSna(byte[] data, ZxBus bus, CpuZ80 cpu)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);

        if (data.Length != Sna48Size && data.Length != Sna128ShortSize && data.Length != Sna128LongSize)
        {
            throw new InvalidDataException($"Unsupported SNA snapshot size: {data.Length} bytes.");
        }

        bool is128 = data.Length != Sna48Size;
        if (is128 && !bus.Model.Has128Paging)
        {
            throw new InvalidDataException("128K SNA snapshot requires a 128K, +2, or +3 ZX Spectrum model.");
        }

        bus.Reset();

        byte regI = data[0];
        ushort regHlAlt = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(1, 2));
        ushort regDeAlt = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(3, 2));
        ushort regBcAlt = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(5, 2));
        ushort regAfAlt = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(7, 2));
        ushort regHl = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(9, 2));
        ushort regDe = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(11, 2));
        ushort regBc = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(13, 2));
        ushort regIy = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(15, 2));
        ushort regIx = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(17, 2));
        bool iff2 = (data[19] & 0x04) != 0;
        byte regR = data[20];
        ushort regAf = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(21, 2));
        ushort regSp = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(23, 2));
        int regIm = NormalizeInterruptMode(data[25]);
        int border = data[26] & 0x07;

        ReadOnlySpan<byte> ram48 = data.AsSpan(SnaHeaderSize, 3 * ZxMemory.BankSize);
        ushort regPc;

        if (!is128)
        {
            if (bus.Model.Has128Paging)
            {
                bus.Memory.CopyToRamBank(5, ram48[..ZxMemory.BankSize]);
                bus.Memory.CopyToRamBank(2, ram48.Slice(ZxMemory.BankSize, ZxMemory.BankSize));
                bus.Memory.CopyToRamBank(0, ram48.Slice(2 * ZxMemory.BankSize, ZxMemory.BankSize));
                bus.Memory.RestorePaging(0x00, 0x00);
            }
            else
            {
                bus.Memory.CopyToRamBank(0, ram48[..ZxMemory.BankSize]);
                bus.Memory.CopyToRamBank(1, ram48.Slice(ZxMemory.BankSize, ZxMemory.BankSize));
                bus.Memory.CopyToRamBank(2, ram48.Slice(2 * ZxMemory.BankSize, ZxMemory.BankSize));
                bus.Memory.RestorePaging(0x00, 0x00);
            }

            // 48K SNA pushes PC onto the stack; POP PC and advance SP by 2.
            byte low = bus.Read(regSp);
            byte high = bus.Read((ushort)(regSp + 1));
            regPc = (ushort)(low | (high << 8));
            regSp = (ushort)(regSp + 2);
        }
        else
        {
            regPc = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(Sna48Size, 2));
            byte port7FFD = data[Sna48Size + 2];
            int pagedBank = port7FFD & 7;

            bus.Memory.CopyToRamBank(5, ram48[..ZxMemory.BankSize]);
            bus.Memory.CopyToRamBank(2, ram48.Slice(ZxMemory.BankSize, ZxMemory.BankSize));
            bus.Memory.CopyToRamBank(pagedBank, ram48.Slice(2 * ZxMemory.BankSize, ZxMemory.BankSize));

            int remainingOffset = Sna48Size + 4;
            int remainingBanks = (data.Length - remainingOffset) / ZxMemory.BankSize;
            int loaded = 0;
            for (int bank = 0; bank < 8 && loaded < remainingBanks; bank++)
            {
                if (bank is 5 or 2)
                {
                    continue;
                }

                if (remainingBanks == 5 && bank == pagedBank)
                {
                    continue;
                }

                bus.Memory.CopyToRamBank(bank, data.AsSpan(remainingOffset + (loaded * ZxMemory.BankSize), ZxMemory.BankSize));
                loaded++;
            }

            bus.Memory.RestorePaging(port7FFD, 0x00);
        }

        cpu.Reset();
        cpu.SetRegister("I", regI);
        cpu.SetRegister("HL'", regHlAlt);
        cpu.SetRegister("DE'", regDeAlt);
        cpu.SetRegister("BC'", regBcAlt);
        cpu.SetRegister("AF'", regAfAlt);
        cpu.SetRegister("HL", regHl);
        cpu.SetRegister("DE", regDe);
        cpu.SetRegister("BC", regBc);
        cpu.SetRegister("IY", regIy);
        cpu.SetRegister("IX", regIx);
        cpu.SetRegister("R", regR);
        cpu.SetRegister("AF", regAf);
        cpu.SetRegister("SP", regSp);
        cpu.SetRegister("PC", regPc);
        cpu.SetRegister("IFF1", iff2 ? 1 : 0);
        cpu.SetRegister("IFF2", iff2 ? 1 : 0);
        cpu.SetRegister("IM", regIm);

        bus.Ula.SetBorderColor(border);
        bus.RefreshFrame();
        cpu.SetIrq(bus.Ula.InterruptActive);
    }

    public static byte[] SaveSna(ZxBus bus, CpuZ80 cpu)
    {
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);

        ushort regSp = (ushort)cpu.GetRegister("SP");
        ushort regPc = (ushort)cpu.GetRegister("PC");
        bool is128 = bus.Model.Has128Paging;

        if (!is128)
        {
            byte[] output = new byte[Sna48Size];
            ushort pushedSp = (ushort)(regSp - 2);
            WriteSnaHeader(output, cpu, pushedSp, bus.Ula.BorderColor);

            Span<byte> ram48 = output.AsSpan(SnaHeaderSize, 3 * ZxMemory.BankSize);
            // Read through the memory map: on the 16K the missing upper RAM is saved as the $FF the CPU sees.
            for (int i = 0; i < ram48.Length; i++)
            {
                ram48[i] = bus.Memory.Read((ushort)(0x4000 + i));
            }

            // Push PC onto the saved 48K RAM image without mutating live memory.
            if (pushedSp >= 0x4000)
            {
                ram48[pushedSp - 0x4000] = (byte)(regPc & 0xFF);
            }

            ushort highAddr = (ushort)(pushedSp + 1);
            if (highAddr >= 0x4000)
            {
                ram48[highAddr - 0x4000] = (byte)(regPc >> 8);
            }

            return output;
        }
        else
        {
            int pagedBank = bus.Memory.RamPage & 7;
            bool includeSixRemaining = pagedBank is 2 or 5;
            byte[] output = new byte[includeSixRemaining ? Sna128LongSize : Sna128ShortSize];
            WriteSnaHeader(output, cpu, regSp, bus.Ula.BorderColor);

            Span<byte> ram48 = output.AsSpan(SnaHeaderSize, 3 * ZxMemory.BankSize);
            bus.Memory.GetRamBank(5).CopyTo(ram48[..ZxMemory.BankSize]);
            bus.Memory.GetRamBank(2).CopyTo(ram48.Slice(ZxMemory.BankSize, ZxMemory.BankSize));
            bus.Memory.GetRamBank(pagedBank).CopyTo(ram48.Slice(2 * ZxMemory.BankSize, ZxMemory.BankSize));

            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(Sna48Size, 2), regPc);
            output[Sna48Size + 2] = bus.Memory.Last7FFD;
            output[Sna48Size + 3] = 0; // TR-DOS not paged

            int writeOffset = Sna48Size + 4;
            for (int bank = 0; bank < 8; bank++)
            {
                if (bank is 5 or 2)
                {
                    continue;
                }

                if (!includeSixRemaining && bank == pagedBank)
                {
                    continue;
                }

                bus.Memory.GetRamBank(bank).CopyTo(output.AsSpan(writeOffset, ZxMemory.BankSize));
                writeOffset += ZxMemory.BankSize;
            }

            return output;
        }
    }

    public static ZxSpectrumModel DetectZ80RequiredModel(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length < 30)
        {
            throw new InvalidDataException("Z80 snapshot header is too short.");
        }

        ushort headerPc = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6, 2));
        if (headerPc != 0)
        {
            return ZxSpectrumModel.Spectrum48;
        }

        if (data.Length < 35)
        {
            throw new InvalidDataException("Extended Z80 v2/v3 header is truncated.");
        }

        int extLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(30, 2));
        if (extLen < 23 || 32 + extLen > data.Length)
        {
            throw new InvalidDataException($"Invalid Z80 extended header length: {extLen}.");
        }

        byte hwMode = data[34];
        if (extLen == 23)
        {
            return hwMode >= 3 ? ZxSpectrumModel.Spectrum128 : ZxSpectrumModel.Spectrum48;
        }

        return hwMode switch
        {
            0 or 1 or 2 or 3 => ZxSpectrumModel.Spectrum48,
            7 or 8 => ZxSpectrumModel.SpectrumPlus3,
            13 => ZxSpectrumModel.SpectrumPlus2A,
            9 => ZxSpectrumModel.Pentagon128,
            14 or 15 or 128 => throw new NotSupportedException("Timex .z80 snapshots are not supported."),
            12 => ZxSpectrumModel.SpectrumPlus2,
            _ => ZxSpectrumModel.Spectrum128
        };
    }

    public static void LoadZ80(byte[] data, ZxBus bus, CpuZ80 cpu)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(cpu);

        if (data.Length < 30)
        {
            throw new InvalidDataException("Z80 snapshot header is too short.");
        }

        bus.Reset();

        byte regA = data[0];
        byte regF = data[1];
        ushort regBc = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2, 2));
        ushort regHl = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4, 2));
        ushort regPc = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(6, 2));
        ushort regSp = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(8, 2));
        byte regI = data[10];
        byte flags1 = data[12] == 255 ? (byte)1 : data[12];
        byte regR = (byte)((data[11] & 0x7F) | ((flags1 & 0x01) << 7));
        int border = (flags1 >> 1) & 0x07;
        bool v1Compressed = (flags1 & 0x20) != 0;

        ushort regDe = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(13, 2));
        ushort regBcAlt = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(15, 2));
        ushort regDeAlt = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(17, 2));
        ushort regHlAlt = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(19, 2));
        ushort regAfAlt = (ushort)((data[21] << 8) | data[22]);
        ushort regIy = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(23, 2));
        ushort regIx = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(25, 2));
        bool iff1 = data[27] != 0;
        bool iff2 = data[28] != 0;
        int regIm = NormalizeInterruptMode(data[29]);

        if (regPc != 0)
        {
            // Version 1: 48K flat memory image at offset 30
            byte[] ram48 = new byte[3 * ZxMemory.BankSize];
            ReadOnlySpan<byte> payload = data.AsSpan(30);
            if (v1Compressed)
            {
                DecompressZ80Block(payload, ram48, stopAtV1Marker: true);
            }
            else
            {
                if (payload.Length < ram48.Length)
                {
                    throw new InvalidDataException("Truncated uncompressed Z80 v1 snapshot.");
                }

                payload[..ram48.Length].CopyTo(ram48);
            }

            Write48KImageToMemory(bus.Memory, ram48);
        }
        else
        {
            // Version 2 or 3: extended header + paged blocks
            if (data.Length < 34)
            {
                throw new InvalidDataException("Truncated Z80 v2/v3 extended header.");
            }

            int extLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(30, 2));
            if (extLen < 23 || 32 + extLen > data.Length)
            {
                throw new InvalidDataException($"Invalid Z80 extended header length: {extLen}.");
            }

            regPc = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(32, 2));
            byte hwMode = data[34];
            bool is128 = extLen == 23 ? hwMode >= 3 : hwMode >= 4;
            if (is128 && !bus.Model.Has128Paging)
            {
                throw new InvalidDataException("128K Z80 snapshot requires a 128K, +2, or +3 ZX Spectrum model.");
            }

            byte port7FFD = is128 ? data[35] : (byte)0;
            byte port1FFD = extLen >= 55 ? data[86] : (byte)0;

            if (bus.Ay is not null && is128)
            {
                byte selectedAyReg = (byte)(data[38] & 0x0F);
                for (int r = 0; r < 16; r++)
                {
                    bus.Ay.WriteRegister(r, data[39 + r]);
                }

                bus.Ay.Out(0, selectedAyReg);
            }

            byte[] pageBuffer = new byte[ZxMemory.BankSize];
            int offset = 32 + extLen;
            while (offset < data.Length)
            {
                if (offset + 3 > data.Length)
                {
                    throw new InvalidDataException("Truncated Z80 paged memory block header.");
                }

                int compressedLen = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(offset, 2));
                byte page = data[offset + 2];
                offset += 3;

                int rawLen = compressedLen == 0xFFFF ? ZxMemory.BankSize : compressedLen;
                if (offset + rawLen > data.Length)
                {
                    throw new InvalidDataException($"Truncated Z80 memory block for page {page}.");
                }

                ReadOnlySpan<byte> blockData = data.AsSpan(offset, rawLen);
                offset += rawLen;

                if (compressedLen == 0xFFFF)
                {
                    blockData.CopyTo(pageBuffer);
                }
                else
                {
                    Array.Clear(pageBuffer);
                    DecompressZ80Block(blockData, pageBuffer, stopAtV1Marker: false);
                }

                MapZ80Page(bus.Memory, is128, page, pageBuffer);
            }

            bus.Memory.RestorePaging(port7FFD, port1FFD);
        }

        cpu.Reset();
        cpu.SetRegister("AF", (regA << 8) | regF);
        cpu.SetRegister("BC", regBc);
        cpu.SetRegister("DE", regDe);
        cpu.SetRegister("HL", regHl);
        cpu.SetRegister("AF'", regAfAlt);
        cpu.SetRegister("BC'", regBcAlt);
        cpu.SetRegister("DE'", regDeAlt);
        cpu.SetRegister("HL'", regHlAlt);
        cpu.SetRegister("IX", regIx);
        cpu.SetRegister("IY", regIy);
        cpu.SetRegister("SP", regSp);
        cpu.SetRegister("PC", regPc);
        cpu.SetRegister("I", regI);
        cpu.SetRegister("R", regR);
        cpu.SetRegister("IFF1", iff1 ? 1 : 0);
        cpu.SetRegister("IFF2", iff2 ? 1 : 0);
        cpu.SetRegister("IM", regIm);

        bus.Ula.SetBorderColor(border);
        bus.RefreshFrame();
        cpu.SetIrq(bus.Ula.InterruptActive);
    }

    private static void WriteSnaHeader(byte[] output, CpuZ80 cpu, ushort sp, int borderColor)
    {
        output[0] = (byte)cpu.GetRegister("I");
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(1, 2), (ushort)cpu.GetRegister("HL'"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(3, 2), (ushort)cpu.GetRegister("DE'"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(5, 2), (ushort)cpu.GetRegister("BC'"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(7, 2), (ushort)cpu.GetRegister("AF'"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(9, 2), (ushort)cpu.GetRegister("HL"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(11, 2), (ushort)cpu.GetRegister("DE"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(13, 2), (ushort)cpu.GetRegister("BC"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(15, 2), (ushort)cpu.GetRegister("IY"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(17, 2), (ushort)cpu.GetRegister("IX"));
        output[19] = cpu.GetRegister("IFF2") != 0 ? (byte)0x04 : (byte)0x00;
        output[20] = (byte)cpu.GetRegister("R");
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(21, 2), (ushort)cpu.GetRegister("AF"));
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(23, 2), sp);
        output[25] = (byte)cpu.GetRegister("IM");
        output[26] = (byte)(borderColor & 0x07);
    }

    private static void Write48KImageToMemory(ZxMemory memory, ReadOnlySpan<byte> ram48)
    {
        if (memory.RamBankCount >= 8)
        {
            memory.CopyToRamBank(5, ram48[..ZxMemory.BankSize]);
            memory.CopyToRamBank(2, ram48.Slice(ZxMemory.BankSize, ZxMemory.BankSize));
            memory.CopyToRamBank(0, ram48.Slice(2 * ZxMemory.BankSize, ZxMemory.BankSize));
        }
        else
        {
            memory.CopyToRamBank(0, ram48[..ZxMemory.BankSize]);
            memory.CopyToRamBank(1, ram48.Slice(ZxMemory.BankSize, ZxMemory.BankSize));
            memory.CopyToRamBank(2, ram48.Slice(2 * ZxMemory.BankSize, ZxMemory.BankSize));
        }

        memory.RestorePaging(0x00, 0x00);
    }

    private static void MapZ80Page(ZxMemory memory, bool is128, byte page, ReadOnlySpan<byte> data)
    {
        if (!is128)
        {
            int targetBank = memory.RamBankCount >= 8
                ? page switch { 8 => 5, 4 => 2, 5 => 0, _ => -1 }
                : page switch { 8 => 0, 4 => 1, 5 => 2, _ => -1 };
            if (targetBank >= 0)
            {
                memory.CopyToRamBank(targetBank, data);
            }

            return;
        }

        if (page is >= 3 and <= 10)
        {
            memory.CopyToRamBank(page - 3, data);
        }
    }

    private static void DecompressZ80Block(ReadOnlySpan<byte> source, Span<byte> destination, bool stopAtV1Marker)
    {
        int src = 0;
        int dst = 0;

        while (src < source.Length && dst < destination.Length)
        {
            if (stopAtV1Marker
                && src + 3 < source.Length
                && source[src] == 0x00
                && source[src + 1] == 0xED
                && source[src + 2] == 0xED
                && source[src + 3] == 0x00)
            {
                break;
            }

            if (source[src] == 0xED && src + 1 < source.Length && source[src + 1] == 0xED)
            {
                if (src + 3 >= source.Length)
                {
                    throw new InvalidDataException("Truncated Z80 ED ED RLE sequence.");
                }

                int count = source[src + 2];
                byte value = source[src + 3];
                src += 4;
                if (count == 0)
                {
                    break;
                }

                int writeCount = Math.Min(count, destination.Length - dst);
                destination.Slice(dst, writeCount).Fill(value);
                dst += writeCount;
            }
            else
            {
                destination[dst++] = source[src++];
            }
        }
    }

    private static int NormalizeInterruptMode(byte raw)
    {
        int im = raw & 0x03;
        return im > 2 ? 1 : im;
    }
}
