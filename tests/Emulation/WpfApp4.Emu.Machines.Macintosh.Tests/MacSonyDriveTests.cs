namespace WpfApp4.Emu.Machines.Macintosh.Tests;

/// <summary>Sony drive commands and sense lines, track bit stream, IWM read path and a boot with the local ROMs (MAME floppy.cpp / iwm.cpp, secondary sources).</summary>
public sealed class MacSonyDriveTests
{
    private static byte[] RawDisk(int size, int seed) { byte[] b = new byte[size]; for (int i = 0; i < b.Length; i++) b[i] = (byte)(i * 13 + seed + (i >> 9) * 5); return b; }
    private static MacDiskImage Disk800() => MacDiskImage.Load(RawDisk(819200, 3));
    private static MacDiskImage Disk400() => MacDiskImage.Load(RawDisk(409600, 7));

    /// <summary>Assembles disk bytes the way the IWM does: a byte is complete when its top bit is set.</summary>
    private static List<byte> ReadDiskBytes(MacSonyDrive drive, int side, int bits)
    {
        List<byte> bytes = new(); int rsh = 0;
        for (int i = 0; i < bits; i++)
        {
            rsh = ((rsh << 1) | (drive.NextBit(side) ? 1 : 0)) & 0xFF;
            if ((rsh & 0x80) != 0) { bytes.Add((byte)rsh); rsh = 0; }
        }
        return bytes;
    }

    private static int Find(List<byte> bytes, byte c, int from = 0)
    {
        for (int i = from; i + 2 < bytes.Count; i++) if (bytes[i] == 0xD5 && bytes[i + 1] == 0xAA && bytes[i + 2] == c) return i;
        return -1;
    }

    [Fact]
    public void Sense_lines_report_disk_sides_write_protect_and_track_zero()
    {
        MacSonyDrive drive = new(2);
        Assert.True(drive.Sense(0x8)); // no disk in place
        Assert.True(drive.Sense(0x6)); // two heads
        Assert.False(new MacSonyDrive(1).Sense(0x6));
        Assert.False(drive.Sense(0xA)); // on track 0
        drive.Insert(Disk800());
        Assert.False(drive.Sense(0x8));
        Assert.True(drive.Sense(0x9)); // high: no write-protect tab
        drive.Insert(Disk800(), writeProtected: true);
        Assert.False(drive.Sense(0x9)); // low: write protected
        Assert.True(drive.Sense(0x2)); // motor line high while off
    }

    [Fact]
    public void Commands_step_the_head_in_the_chosen_direction_within_0_to_79()
    {
        MacSonyDrive drive = new(2);
        drive.Command(0x0); drive.Command(0x1); drive.Command(0x1);
        Assert.Equal(2, drive.Cylinder); Assert.True(drive.Sense(0xA));
        drive.Command(0x4); Assert.True(drive.Sense(0x0)); drive.Command(0x1); drive.Command(0x1); drive.Command(0x1);
        Assert.Equal(0, drive.Cylinder); Assert.False(drive.Sense(0xA));
        drive.Command(0x0); for (int i = 0; i < 100; i++) drive.Command(0x1);
        Assert.Equal(79, drive.Cylinder);
    }

    [Fact]
    public void Motor_commands_drive_the_motor_sense_and_ready_lines()
    {
        MacSonyDrive drive = new(2); drive.Insert(Disk800());
        Assert.True(drive.Sense(0xE));
        drive.Command(0x2);
        Assert.False(drive.Sense(0x2)); Assert.False(drive.Sense(0xE)); Assert.True(drive.Spinning);
        drive.Command(0x6);
        Assert.True(drive.Sense(0x2)); Assert.False(drive.Spinning);
    }

    [Fact]
    public void Eject_command_removes_the_disk_and_raises_the_event_and_change_line()
    {
        MacSonyDrive drive = new(2); int events = 0; drive.DiskChanged += () => events++;
        drive.Insert(Disk800()); drive.Command(0xC);
        Assert.False(drive.Sense(0x3));
        drive.Command(0x7);
        Assert.Null(drive.Image); Assert.True(drive.Sense(0x8)); Assert.True(drive.Sense(0x3)); Assert.Equal(2, events);
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(30, 1)] [InlineData(70, 1)]
    public void Track_stream_holds_every_sector_in_two_to_one_interleave_and_decodes_back(int track, int side)
    {
        MacDiskImage image = Disk800();
        MacSonyDrive drive = new(2); drive.Insert(image);
        for (int i = 0; i < track; i++) { drive.Command(0x0); drive.Command(0x1); }
        int sectors = MacGcr.SectorsInTrack(track);
        List<byte> bytes = ReadDiskBytes(drive, side, MacTrack.BitCount(track) + 20_000);
        List<int> order = new();
        for (int pos = Find(bytes, 0x96); pos >= 0; pos = Find(bytes, 0x96, pos + 3))
        {
            if (pos + 10 > bytes.Count) break;
            Assert.True(MacGcr.TryDecodeAddressField(bytes.GetRange(pos, 10).ToArray(), out int t, out int s, out int sector, out byte format));
            Assert.Equal((track, side, (byte)0x22), (t, s, format));
            if (order.Contains(sector)) break;
            order.Add(sector);
            int data = Find(bytes, 0xAD, pos);
            Assert.InRange(data - pos, 10, 80); // a short sync gap between the two fields
            byte[] tag = new byte[12], payload = new byte[512];
            Assert.True(MacGcr.TryDecodeDataField(bytes.GetRange(data, 709).ToArray(), out int dataSector, tag, payload));
            Assert.Equal(sector, dataSector);
            Assert.Equal(image.GetSectorData(track, side, sector).ToArray(), payload);
        }
        // physical order of logical sectors: slot k holds the sector placed by the 2:1 interleave (MAME dc42 loader)
        int[] expected = sectors switch { 12 => [0, 6, 1, 7, 2, 8, 3, 9, 4, 10, 5, 11], 11 => [0, 6, 1, 7, 2, 8, 3, 9, 4, 10, 5], _ => [0, 4, 1, 5, 2, 6, 3, 7] };
        Assert.Equal(expected, order);
    }

    [Fact]
    public void Second_side_of_a_single_sided_image_and_missing_disk_carry_no_flux()
    {
        MacSonyDrive drive = new(1); drive.Insert(Disk400());
        Assert.DoesNotContain(true, Enumerable.Range(0, 5000).Select(_ => drive.NextBit(1)));
        MacSonyDrive empty = new(2);
        Assert.DoesNotContain(true, Enumerable.Range(0, 5000).Select(_ => empty.NextBit(0)));
    }

    private static void Strobe(MacIwm iwm, int reg)
    {
        // CA0-CA2 are lines 0-5 (clear = even, set = odd), LSTRB 6/7.
        for (int bit = 0; bit < 3; bit++) iwm.Read(bit * 2 + ((reg >> bit) & 1));
        iwm.Read(7); iwm.Read(6);
    }

    [Fact]
    public void Iwm_reads_address_marks_from_the_spinning_disk_in_async_latch_mode()
    {
        MacIwm iwm = new(new MacSonyDrive(2)); iwm.Drive.Insert(Disk800());
        iwm.Read(13); iwm.Write(15, 0x1F); iwm.Read(14); iwm.Read(12); // mode $1F while idle
        Strobe(iwm, 0x2); // motor on
        Assert.True(iwm.Drive.Spinning);
        iwm.Read(9); // enable, drive 1, read mode
        List<byte> seen = new();
        for (int i = 0; i < 40_000; i++)
        {
            iwm.Advance(20);
            byte value = iwm.Read(12);
            if ((value & 0x80) != 0) seen.Add(value);
        }
        int mark = Find(seen, 0x96);
        Assert.True(mark >= 0, "no D5 AA 96 address mark was read");
        Assert.True(MacGcr.TryDecodeAddressField(seen.GetRange(mark, 10).ToArray(), out int track, out _, out _, out _));
        Assert.Equal(0, track);
    }

    [Fact]
    public void Iwm_data_register_clears_14_clocks_after_a_read_and_status_shows_the_drive_answer()
    {
        MacIwm iwm = new(new MacSonyDrive(2)); iwm.Drive.Insert(Disk800());
        iwm.Read(13); iwm.Write(15, 0x1F); iwm.Read(14); iwm.Read(12);
        Strobe(iwm, 0x2); iwm.Read(9);
        byte value = 0;
        for (int i = 0; i < 2000 && (value & 0x80) == 0; i++) { iwm.Advance(5); value = iwm.Read(12); }
        Assert.NotEqual(0, value & 0x80);
        iwm.Advance(10); Assert.Equal(value, iwm.Read(12));
        iwm.Advance(20); Assert.Equal(0, iwm.Read(12));
        iwm.Read(13);
        Assert.Equal(0, iwm.Read(14) & 0x80); // register 0 (DIR) reads low
        iwm.Read(1); iwm.Read(13);
        Assert.Equal(0x80, iwm.Read(14) & 0x80); // CA0 set: register 1 (STEP done) reads high
    }

    private static byte[] BootDisk(int size)
    {
        byte[] disk = new byte[size];
        byte[] block = new byte[1024];
        "LK"u8.CopyTo(block); block[2] = 0x60; block[3] = 0x00; block[4] = 0x00; block[5] = 0x86; block[6] = 0x44; block[7] = 0x18;
        byte[] code = [0x23, 0xFC, 0xCA, 0xFE, 0xBA, 0xBE, 0x00, 0x00, 0x20, 0x00, 0x60, 0xFE]; // move.l #$CAFEBABE,$2000 ; bra.s *
        code.CopyTo(block, 0x8A);
        block.CopyTo(disk, 0);
        return disk;
    }

    [Theory]
    [InlineData("mac-128k", 409600)]
    [InlineData("mac-512k", 409600)]
    [InlineData("mac-plus", 819200)]
    public void Local_rom_boots_a_floppy_boot_block_from_the_drive(string id, int size)
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../roms/macintosh", id + ".rom"));
        if (!File.Exists(path)) return; // local ROMs are never in the repository
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All.First(p => p.Id == id), File.ReadAllBytes(path));
        machine.Drive.Insert(MacDiskImage.Load(BootDisk(size)));
        for (int i = 0; i < 1500; i++) machine.AdvanceFrame();
        byte[] ram = machine.Bus.Ram;
        Assert.Equal("CAFEBABE", Convert.ToHexString(ram, 0x2000, 4));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(6208 * 3 + 1000)]
    [InlineData(6208 * 11 + 4000)] // the last sector's data field crosses the index mark
    public void Track_decode_returns_every_sector_of_a_track_whatever_the_index_position(int rotate)
    {
        MacDiskImage source = Disk800(), target = MacDiskImage.Load(new byte[819200]);
        byte[] bits = MacTrack.Build(source, 20, 1);
        int count = MacTrack.BitCount(20);
        byte[] shifted = new byte[bits.Length];
        for (int i = 0; i < count; i++)
            if ((bits[((i + rotate) % count) >> 3] & (0x80 >> (((i + rotate) % count) & 7))) != 0) shifted[i >> 3] |= (byte)(0x80 >> (i & 7));
        Assert.Equal(MacGcr.SectorsInTrack(20), MacTrack.Decode(shifted, count, target, 20, 1));
        for (int sector = 0; sector < MacGcr.SectorsInTrack(20); sector++)
            Assert.Equal(source.GetSectorData(20, 1, sector).ToArray(), target.GetSectorData(20, 1, sector).ToArray());
        Assert.Equal(new byte[512], target.GetSectorData(20, 0, 0).ToArray()); // the other side is untouched
    }

    [Fact]
    public void Track_decode_ignores_a_data_field_with_a_wrong_checksum_and_other_tracks()
    {
        MacDiskImage source = Disk800(), target = MacDiskImage.Load(new byte[819200]);
        byte[] bits = MacTrack.Build(source, 3, 0);
        int count = MacTrack.BitCount(3);
        Assert.Equal(0, MacTrack.Decode(bits, count, target, 4, 0)); // address fields name track 3, not 4
        for (int i = 0; i < count; i += 53) bits[i >> 3] ^= (byte)(0x80 >> (i & 7)); // scatter flipped bits over the whole track
        Assert.True(MacTrack.Decode(bits, count, target, 3, 0) < MacGcr.SectorsInTrack(3));
    }

    /// <summary>Plays the part of the 68000: polls the handshake and hands over the next byte, one instruction (a few cycles) at a time.</summary>
    private static void WriteBytes(MacIwm iwm, byte[] bytes, int stepCycles)
    {
        int next = 0;
        iwm.Write(13, bytes[next++]); // first byte straight into the data register (Q6 and Q7 set)
        while (next < bytes.Length)
        {
            iwm.Advance(stepCycles);
            if ((iwm.Read(12) & 0x80) != 0) iwm.Write(13, bytes[next++]); // Q6 clear + Q7 set reads the handshake; bit 7: register empty
        }
        iwm.Advance(200); // let the last byte shift out
    }

    private static MacIwm SpinningIwm(MacDiskImage image, bool protect = false)
    {
        MacIwm iwm = new(new MacSonyDrive(2)); iwm.Drive.Insert(image, protect);
        iwm.Read(13); iwm.Write(15, 0x1F); iwm.Read(14); iwm.Read(12);
        Strobe(iwm, 0x2); iwm.Read(9);
        return iwm;
    }

    /// <summary>Reads until the address field of <paramref name="sector"/> has gone by; the head is then at the gap before its data field.</summary>
    private static void WaitPastAddressField(MacIwm iwm, int sector)
    {
        List<byte> seen = new();
        for (int i = 0; i < 200_000; i++)
        {
            iwm.Advance(16); // more than the 14 clocks after which a read byte clears, so none is seen twice
            byte value = iwm.Read(12);
            if ((value & 0x80) == 0) continue;
            seen.Add(value);
            if (seen.Count >= 10 && MacGcr.TryDecodeAddressField(seen.GetRange(seen.Count - 10, 10).ToArray(), out _, out _, out int found, out _) && found == sector) return;
        }
        throw new InvalidOperationException("address field not found");
    }

    private static byte[] GapAndDataField(int sector, byte[] data)
    {
        List<byte> bytes = [0xFF, 0xFF, 0x3F, 0xCF, 0xF3, 0xFC, 0xFF]; // gap byte, then the sync pattern
        bytes.AddRange(MacGcr.EncodeDataField(sector, new byte[12], data));
        bytes.AddRange(new byte[] { 0xFF, 0xFF });
        return [.. bytes];
    }

    [Theory]
    [InlineData(8)]
    [InlineData(14)]
    [InlineData(20)]
    public void Iwm_writes_a_data_field_that_the_drive_reads_back_into_the_image(int stepCycles)
    {
        MacDiskImage image = Disk800();
        byte[] before = image.GetSectorData(0, 0, 5).ToArray(), neighbour = image.GetSectorData(0, 0, 6).ToArray();
        MacIwm iwm = SpinningIwm(image);
        WaitPastAddressField(iwm, 5);
        iwm.Read(15); // write state
        byte[] fresh = new byte[512]; for (int i = 0; i < 512; i++) fresh[i] = (byte)(i ^ 0xA5);
        WriteBytes(iwm, GapAndDataField(5, fresh), stepCycles);
        Assert.Equal(0x40, iwm.Read(12) & 0x40); // still in write state: no underrun while the bytes kept coming
        iwm.Read(14); // Q7 clear: write ends, the track goes back into the image
        Assert.True(image.Dirty);
        Assert.Equal(fresh, image.GetSectorData(0, 0, 5).ToArray());
        Assert.NotEqual(before, image.GetSectorData(0, 0, 5).ToArray());
        Assert.Equal(neighbour, image.GetSectorData(0, 0, 6).ToArray());
    }

    [Fact]
    public void Iwm_write_underrun_clears_handshake_bit_6_and_stops_the_head()
    {
        MacDiskImage image = Disk800();
        MacIwm iwm = SpinningIwm(image);
        WaitPastAddressField(iwm, 2);
        iwm.Read(15);
        Assert.Equal(0xC0, iwm.Read(12) & 0xC0); // register empty, write state
        iwm.Write(13, 0xFF);
        iwm.Advance(2000); // no second byte
        Assert.Equal(0, iwm.Read(12) & 0x40);
        iwm.Read(14);
        Assert.False(image.Dirty);
    }

    [Fact]
    public void Iwm_cannot_change_a_write_protected_disk_but_the_handshake_runs_as_usual()
    {
        MacDiskImage image = Disk800();
        MacIwm iwm = SpinningIwm(image, protect: true);
        WaitPastAddressField(iwm, 5);
        iwm.Read(15);
        WriteBytes(iwm, GapAndDataField(5, new byte[512]), 12);
        iwm.Read(14);
        Assert.False(image.Dirty);
        Assert.NotEqual(new byte[512], image.GetSectorData(0, 0, 5).ToArray());
    }

    [Fact]
    public void Iwm_snapshot_keeps_the_write_state()
    {
        MacIwm iwm = SpinningIwm(Disk800());
        WaitPastAddressField(iwm, 1);
        iwm.Read(15); iwm.Write(13, 0x96); iwm.Advance(10);
        MacIwmSnapshot snapshot = iwm.Capture();
        Assert.True(snapshot.Writing);
        MacIwm other = new(new MacSonyDrive(2)); other.Restore(snapshot);
        Assert.Equal(snapshot.Whd, other.Capture().Whd);
        Assert.True(other.Capture().Writing);
    }

    /// <summary>
    /// A boot block that drives the IWM itself with real 68000 code (so the timing is that of instructions, not of the test):
    /// waits for the address field of one sector, writes the gap, sync and a data field behind it with the handshake loop, and
    /// ends write state. Hand-assembled; <c>lea</c> and branches are resolved here.
    /// </summary>
    private static byte[] WriterBootDisk(int size, int sector, byte[] fieldBytes)
    {
        List<byte> code = new();
        Dictionary<string, int> labels = new();
        List<(int At, string Label, bool Long)> fixups = new();
        void W(params byte[] b) => code.AddRange(b);
        void Word(int v) => W((byte)(v >> 8), (byte)v);
        void Label(string name) => labels[name] = code.Count;
        void Branch(byte opcode, string label) { W(opcode, 0); fixups.Add((code.Count - 1, label, false)); }
        void ReadByte(string name) { Label(name); W(0x10, 0x28); Word(0x1800); Branch(0x6A, name); } // move.b $1800(a0),d0 ; bpl.s name

        W(0x46, 0xFC); Word(0x2700);                       // move.w #$2700,sr   no interrupts
        W(0x41, 0xF9); W(0x00, 0xDF, 0xE1, 0xFF);          // lea $DFE1FF,a0
        W(0x10, 0x28); Word(0x1200);                       // read line 9: ENABLE
        W(0x10, 0x28); Word(0x1C00);                       // line 14: Q7 clear
        W(0x10, 0x28); Word(0x1800);                       // line 12: Q6 clear = read data
        Label("start");
        ReadByte("r1"); W(0x0C, 0x00); Word(0x00D5); Branch(0x66, "start");     // D5
        ReadByte("r2"); W(0x0C, 0x00); Word(0x00AA); Branch(0x66, "start");     // AA
        ReadByte("r3"); W(0x0C, 0x00); Word(0x0096); Branch(0x66, "start");     // 96
        ReadByte("r4");                                                          // track
        ReadByte("r5"); W(0x0C, 0x00); Word(MacGcr.EncodeNibble(sector)); Branch(0x66, "start"); // sector
        W(0x74, 0x04);                                     // moveq #4,d2: side/track high, format, checksum, DE, AA
        Label("skip"); ReadByte("r6"); W(0x51, 0xCA); fixups.Add((code.Count, "skip", true)); Word(0);
        W(0x10, 0x28); Word(0x1E00);                       // line 15: Q7 set = write state
        W(0x43, 0xFA); fixups.Add((code.Count, "table", true)); Word(0);        // lea table(pc),a1
        W(0x32, 0x3C); Word(fieldBytes.Length - 2);        // moveq-style counter: move.w #n-2,d1
        W(0x11, 0x59); Word(0x1A00);                       // move.b (a1)+,$1A00(a0): first byte, Q6 and Q7 set
        Label("wl"); W(0x10, 0x28); Word(0x1800); Branch(0x6A, "wl"); // handshake: wait for "register empty"
        W(0x11, 0x59); Word(0x1A00);                       // next byte
        W(0x51, 0xC9); fixups.Add((code.Count, "wl", true)); Word(0);
        Label("last"); W(0x10, 0x28); Word(0x1800); Branch(0x6A, "last");        // last byte loaded into the shift register
        W(0x10, 0x28); Word(0x1C00);                       // Q7 clear: write ends
        W(0x23, 0xFC); W(0xCA, 0xFE, 0xBA, 0xBE, 0x00, 0x00, 0x20, 0x00);        // move.l #$CAFEBABE,$2000
        W(0x60, 0xFE);                                     // bra.s *
        if (code.Count % 2 != 0) W(0);
        Label("table"); code.AddRange(fieldBytes);
        foreach ((int at, string label, bool isLong) in fixups)
        {
            int delta = labels[label] - at; // displacement is counted from the extension word / branch opcode + 2
            if (isLong) { code[at] = (byte)(delta >> 8); code[at + 1] = (byte)delta; }
            else code[at] = (byte)(delta - 1 + 0); // bcc.s: from the byte after the opcode word's start+2
        }
        byte[] disk = new byte[size];
        byte[] block = new byte[1024];
        "LK"u8.CopyTo(block); block[2] = 0x60; block[3] = 0x00; block[4] = 0x00; block[5] = 0x86; block[6] = 0x44; block[7] = 0x18;
        code.CopyTo(block, 0x8A);
        block.CopyTo(disk, 0);
        return disk;
    }

    [Fact]
    public void Local_rom_boot_block_writes_a_sector_with_real_68000_code()
    {
        string path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../../roms/macintosh/mac-plus.rom"));
        if (!File.Exists(path)) return; // local ROMs are never in the repository
        byte[] fresh = new byte[512]; for (int i = 0; i < 512; i++) fresh[i] = (byte)(i * 3 + 1);
        const int sector = 6;
        MacintoshMachine machine = MacintoshMachine.Create(MacintoshProfile.All.First(p => p.Id == "mac-plus"), File.ReadAllBytes(path));
        MacDiskImage image = MacDiskImage.Load(WriterBootDisk(819200, sector, GapAndDataField(sector, fresh)));
        machine.Drive.Insert(image);
        for (int i = 0; i < 3000 && Convert.ToHexString(machine.Bus.Ram, 0x2000, 4) != "CAFEBABE"; i++) machine.AdvanceFrame();
        Assert.Equal("CAFEBABE", Convert.ToHexString(machine.Bus.Ram, 0x2000, 4));
        machine.Drive.FlushWrites();
        Assert.True(image.Dirty);
        int cylinder = machine.Drive.Cylinder;
        Assert.True(Enumerable.Range(0, 2).Any(side => image.GetSectorData(cylinder, side, sector).SequenceEqual(fresh)), "the sector written by the program is not in the image");
    }

    [Fact]
    public void Iwm_select_line_five_chooses_between_the_internal_and_the_external_drive()
    {
        const int enableOn = 9, drive1 = 10, drive2 = 11, q6On = 13, q7Off = 14;
        MacIwm iwm = new(new MacSonyDrive(2), new MacSonyDrive(2));
        iwm.External!.Insert(Disk800());
        iwm.Sel = true;
        iwm.Read(enableOn);
        byte Sense() { iwm.Read(q6On); return (byte)(iwm.Read(q7Off) & 0x80); }

        iwm.Read(drive1);
        Assert.Same(iwm.Drive, iwm.ActiveDrive);
        Assert.Equal(0x80, Sense()); // sense 8 high: no disk in the internal drive
        iwm.Read(drive2);
        Assert.Same(iwm.External, iwm.ActiveDrive);
        Assert.Equal(0, Sense()); // low: a disk in the external one

        MacIwm alone = new(new MacSonyDrive(2));
        alone.Sel = true; alone.Read(enableOn); alone.Read(drive2);
        Assert.Null(alone.ActiveDrive);
        alone.Read(q6On);
        Assert.Equal(0x80, alone.Read(q7Off) & 0x80); // an absent drive reads high
    }

    [Fact]
    public void Iwm_commands_go_to_the_selected_drive_and_the_snapshot_carries_the_external_drive()
    {
        const int enableOn = 9, drive1 = 10, drive2 = 11;
        MacIwm iwm = new(new MacSonyDrive(2), new MacSonyDrive(2));
        iwm.Read(enableOn);
        iwm.Read(drive2);
        // command 1 (step) with SEL low: CA0 high, then LSTRB high; the external drive's head moves, the internal one stays put
        iwm.Sel = false;
        iwm.Read(1); iwm.Read(7); iwm.Read(6); // CA0 on, LSTRB on, LSTRB off
        Assert.Equal(1, iwm.External!.Cylinder);
        Assert.Equal(0, iwm.Drive.Cylinder);

        MacIwm restored = new(new MacSonyDrive(2), new MacSonyDrive(2));
        restored.Restore(iwm.Capture());
        Assert.Equal(1, restored.External!.Cylinder);
        Assert.Equal(0, restored.Drive.Cylinder);

        iwm.Read(drive1); // back to the internal drive: the same command steps that one
        iwm.Read(7); iwm.Read(6);
        Assert.Equal(1, iwm.Drive.Cylinder);
        Assert.Equal(1, iwm.External.Cylinder);
    }

    [Fact]
    public void A_raw_image_of_only_zero_bytes_is_blank_media_that_becomes_formatted_track_by_track_when_the_system_writes_it()
    {
        MacDiskImage blank = MacDiskImage.Load(new byte[MacDiskImage.RawSize800K]);
        Assert.False(blank.IsFormatted(0, 0));
        Assert.All(MacTrack.Build(blank, 0, 0), b => Assert.Equal(0, b)); // no flux changes: the head finds nothing to read

        MacDiskImage formatted = MacDiskImage.Load(RawDisk(MacDiskImage.RawSize800K, 5));
        byte[] written = MacTrack.Build(formatted, 3, 1); // what a formatting System would write onto track 3, side 1
        Assert.Equal(MacGcr.SectorsInTrack(3), MacTrack.Decode(written, MacTrack.BitCount(3), blank, 3, 1));
        Assert.True(blank.IsFormatted(3, 1));
        Assert.False(blank.IsFormatted(3, 0)); // the other side and track are still blank
        Assert.Contains(MacTrack.Build(blank, 3, 1), b => b != 0);
        Assert.True(blank.Dirty);

        MacDiskImage unmarked = MacDiskImage.Load(RawDisk(MacDiskImage.RawSize400K, 9));
        Assert.True(unmarked.IsFormatted(0, 0)); // any image with data is formatted
    }

    private static readonly int[] TachCylinders = [0, 16, 32, 48, 64, 79];
    private static readonly int[] ZoneRpm = [394, 429, 472, 525, 590];

    [Fact]
    public void The_800K_drive_follows_the_pulse_width_like_the_400K_drive_and_the_tachometer_runs_at_every_zone()
    {
        // The Plus ROM tunes the 800K drive per zone through the same pulse width; format fails with -79 (speed adjust) if the speed ignores it.
        MacSonyDrive slow = new(2), fast = new(2);
        fast.SetPwmRpm(MacDiskSpeed.IdleRpm * 1.2);
        Assert.True(fast.CellMilliCycles < slow.CellMilliCycles);
        foreach (int cylinder in TachCylinders)
        {
            MacSonyDrive drive = new(2);
            drive.Insert(MacDiskImage.Load(new byte[819200]));
            drive.Command(0x2);
            for (int i = 0; i < cylinder; i++) drive.Command(0x1);
            MacIwm iwm = new(drive);
            double nominal = ZoneRpm[Math.Min(cylinder / 16, 4)];
            drive.SetPwmRpm(nominal);
            int edges = 0; bool last = drive.Sense(0xB);
            for (long cycles = 0; cycles < 7_833_600; cycles += 50) { iwm.Advance(50); bool now = drive.Sense(0xB); if (now != last) { edges++; last = now; } }
            double rpm = edges / 2.0; // 60 tachometer periods a turn: one second of edges counts rpm
            Assert.InRange(rpm, nominal * 0.97, nominal * 1.03);
        }
    }
}
