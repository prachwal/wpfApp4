using WpfApp4.Emu.Machines.Commodore;
using System.Text;
using WpfApp4.Emu.Machines.C64;

namespace WpfApp4.Emu.Tests.Machines;

public sealed class C64IecDeviceTests
{
    [Fact]
    public void DirectChannelAndKeyboardResumeFromSerializedState()
    {
        string path = Path.Combine(Path.GetTempPath(), $"cbm-state-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: false);
            OpenForRead(drive, 8, "#");
            SendCommand(drive, "U1:8 0 18 0");
            drive.OpenForHostRead(8, openCommand: false);
            Assert.True(drive.TryRead(out _));
            var saved = System.Text.Json.JsonSerializer.Deserialize<C64DiskDrive.DriveState>(
                System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(drive.CaptureState()))!;
            Assert.True(drive.TryRead(out byte expected));
            drive.RestoreState(saved);
            Assert.True(drive.TryRead(out byte actual));
            Assert.Equal(expected, actual);
            File.AppendAllText(path, "changed");
            Assert.Throws<ArgumentException>(() => drive.RestoreState(saved));

            var keyboard = new C64Keyboard();
            Assert.True(keyboard.TryEnqueueText("ABC"u8));
            keyboard.Advance(256);
            keyboard.SetKey(2, 3, true);
            var keys = keyboard.CaptureState();
            keyboard.Reset();
            keyboard.RestoreState(keys);
            Assert.Equal(keys.Pending, keyboard.CaptureState().Pending);
            Assert.Equal(keys.Held, keyboard.CaptureState().Held);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void DirectChannelReadsSectorsAndHonorsBufferPointer()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-block-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: false);
            OpenForRead(drive, 8, "#");
            SendCommand(drive, "U1:8 0 18 0");
            AssertStatus(drive, "00, OK,00,00\r");
            Assert.Equal(image.ReadSector(18, 0), ReadAll(drive, 8));
            SendCommand(drive, "B-P:8 254");
            Assert.Equal(image.ReadSector(18, 0)[254..], ReadAll(drive, 8));
            SendCommand(drive, "U1:8 0 36 0");
            AssertStatus(drive, "66, ILLEGAL TRACK OR SECTOR,36,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void CommandChannelRunsScratchRenameCopyValidateInitializeAndNew()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-dos-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("OLD", [1, 2, 3], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            SendCommand(drive, "R0:NEW=0:OLD");
            AssertFile(path, "NEW", exists: true);
            AssertFile(path, "OLD", exists: false);

            SendCommand(drive, "C0:COPY=0:NEW");
            AssertFile(path, "COPY", exists: true);
            SendCommand(drive, "S0:COPY");
            AssertFile(path, "COPY", exists: false);

            SendCommand(drive, "V0");
            AssertStatus(drive, "00, OK,00,00\r");
            SendCommand(drive, "I0");
            AssertStatus(drive, "00, OK,00,00\r");
            SendCommand(drive, "N0:BLANK,01");
            Assert.Empty(D64Image.Open(path).DirectoryEntries());
            AssertStatus(drive, "00, OK,00,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void RelativeFileReadsRecordsAndHonorsPositionCommand()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-rel-{Guid.NewGuid():N}.d64");
        try
        {
            File.WriteAllBytes(path, RelativeImage());
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: false);

            OpenForRead(drive, 2, "RECORDS,L," + (char)4);
            Assert.Equal(new byte[] { 0, 1, 2, 3 }, ReadAll(drive, 2));

            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { (byte)'P', 2, 64, 0, 2 }) drive.Write(value);
            drive.CloseChannel();
            Assert.Equal(new byte[] { 253, 254, 255 }, ReadAll(drive, 2));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void UserFileUsesTheSameReadAndWriteStreamAsSeq()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-usr-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            OpenForRead(drive, 3, "USERDATA,U,W");
            drive.OpenForHostWrite(3, openCommand: false);
            foreach (var value in new byte[] { 0x10, 0x20, 0x30 }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary(3);

            var entry = Assert.Single(D64Image.Open(path).DirectoryEntries());
            Assert.Equal(D64Image.FileType.Usr, entry.Type);
            Assert.Equal(new byte[] { 0x10, 0x20, 0x30 }, D64Image.Open(path).ReadFile(entry));

            OpenForRead(drive, 3, "USERDATA,U,R");
            Assert.Equal(new byte[] { 0x10, 0x20, 0x30 }, ReadAll(drive, 3));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// CCGMS Future scratches the target (S0:NAME), opens it, and aborts unless channel 15 starts with "0". As on the 1541,
    /// a successful OPEN replaces whatever the previous command left in the error channel.
    /// </summary>
    [Theory]
    [InlineData("NEW,S,W")]
    [InlineData("OLD,S,R")]
    public void SuccessfulOpenReplacesTheErrorLeftByAnEarlierCommand(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-status-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("OLD", [1, 2, 3], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            SendCommand(drive, "R0:A=0:MISSING");
            AssertStatus(drive, "62, FILE NOT FOUND,00,00\r");

            OpenForRead(drive, 2, name);

            AssertStatus(drive, "00, OK,00,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A program writes an open file in many CHKOUT ... CLRCHN sessions (CCGMS: one per XMODEM block), each ending with
    /// UNLISTEN. The file is closed only by CLOSE, so every session appends to it.
    /// </summary>
    [Fact]
    public void WriteChannelAppendsAcrossListenSessions()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-append-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            OpenForRead(drive, 2, "BLOCKS,S,W");
            foreach (var session in new byte[][] { [1, 2], [3], [4, 5] })
            {
                drive.OpenForHostWrite(2, openCommand: false);
                foreach (var value in session) drive.Write(value);
                drive.CloseChannel();
                SendStatusRead(drive);
            }
            drive.CloseSecondary(2);

            var image = D64Image.Open(path);
            Assert.Equal(new byte[] { 1, 2, 3, 4, 5 }, image.ReadFile(Assert.Single(image.DirectoryEntries())));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// 1541 DOS: OPEN for write of a name that exists answers 63 FILE EXISTS unless the name starts with "@". The failed
    /// OPEN takes no data, so CLOSE leaves the image untouched.
    /// </summary>
    [Fact]
    public void OpeningAnExistingNameForWriteWithoutAtReportsFileExists()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-exists-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("NAME", [0x01, 0x08, 0xAA], D64Image.FileType.Prg);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 2, "NAME,P,W");
            AssertStatus(drive, "63, FILE EXISTS,00,00\r");
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 0x05, 0x06 }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary(2);

            var stored = D64Image.Open(path);
            var entry = Assert.Single(stored.DirectoryEntries());
            Assert.Equal(new byte[] { 0x01, 0x08, 0xAA }, stored.ReadFile(entry));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>"@0:NAME" and "@:NAME" replace an existing file on OPEN for write, leaving exactly one entry of that name.</summary>
    [Theory]
    [InlineData("@0:NAME,P,W")]
    [InlineData("@:NAME,P,W")]
    public void AtSignReplacesAnExistingFileOnOpenForWrite(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-replace-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("NAME", [1, 2, 3], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 2, name);
            AssertStatus(drive, "00, OK,00,00\r");
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 0x01, 0x08, 0xAA }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary(2);

            var stored = D64Image.Open(path);
            var entry = Assert.Single(stored.DirectoryEntries());
            Assert.Equal("NAME", Encoding.ASCII.GetString(entry.Name));
            Assert.Equal(D64Image.FileType.Prg, entry.Type);
            Assert.Equal(new byte[] { 0x01, 0x08, 0xAA }, stored.ReadFile(entry));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A failed OPEN on a secondary address that still has an unclosed write channel must drop that channel. Otherwise the
    /// bytes written after the failure are appended to the old buffer, and CLOSE replaces the old file with mixed data.
    /// </summary>
    [Fact]
    public void FailedOpenDropsTheUnclosedWriteChannelOnThatSecondaryAddress()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-stale-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("A", [1, 2, 3], D64Image.FileType.Seq);
            image.WriteFile("B", [4, 5], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 2, "@0:A,S,W");
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 9, 9, 9 }) drive.Write(value);
            // no CLOSE: the program reuses secondary address 2

            OpenForRead(drive, 2, "B,S,W");
            AssertStatus(drive, "63, FILE EXISTS,00,00\r");
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 7 }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary(2);

            var stored = D64Image.Open(path);
            Assert.Equal(new byte[] { 1, 2, 3 }, stored.ReadFile(stored.DirectoryEntries().Single(entry => Encoding.ASCII.GetString(entry.Name) == "A")));
            Assert.Equal(new byte[] { 4, 5 }, stored.ReadFile(stored.DirectoryEntries().Single(entry => Encoding.ASCII.GetString(entry.Name) == "B")));
            AssertStatus(drive, "00, OK,00,00\r"); // the 63 above was read to the end, so the 1541 has cleared it
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A name that CBM DOS would store differently (characters outside A-Z 0-9 space - . , or past 16 characters) is a
    /// SYNTAX ERROR at OPEN. Replacing with "@" must not quietly overwrite the file that the stored name would hit.
    /// </summary>
    [Theory]
    [InlineData("@0:HI_SCORE,S,W", "HISCORE")]
    [InlineData("@:GAME?,P,W", "GAME")]
    public void OpenForWriteWithANameThatIsNotStoredAsWrittenReportsSyntaxError(string name, string existing)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-name-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile(existing, [1, 2, 3], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 2, name);
            AssertStatus(drive, "33, SYNTAX ERROR,00,00\r");
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 9 }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary(2);

            var stored = D64Image.Open(path);
            var entry = Assert.Single(stored.DirectoryEntries());
            Assert.Equal(existing, Encoding.ASCII.GetString(entry.Name));
            Assert.Equal(new byte[] { 1, 2, 3 }, stored.ReadFile(entry));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>A name longer than 16 characters is stored as its first 16; if that matches a file, OPEN for write says FILE EXISTS.</summary>
    [Fact]
    public void LongNameIsCheckedAgainstTheFileItIsStoredAs()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-long-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("ABCDEFGHIJKLMNOP", [1, 2, 3], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 2, "ABCDEFGHIJKLMNOPQ,S,W");

            AssertStatus(drive, "63, FILE EXISTS,00,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Lower-case names are stored in upper case, as on the 1541, and open as usual.</summary>
    [Fact]
    public void LowerCaseNameIsStoredInUpperCase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-case-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 2, "notes,s,w");
            AssertStatus(drive, "00, OK,00,00\r");
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 1 }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary(2);

            Assert.Equal("NOTES", Encoding.ASCII.GetString(Assert.Single(D64Image.Open(path).DirectoryEntries()).Name));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>"0:NAME" is drive 0 and then NAME, for writing and for reading.</summary>
    [Fact]
    public void DrivePrefixNamesAFileForWriteAndReadLikeAPlainName()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-drive0-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 2, "0:NAME,S,W");
            AssertStatus(drive, "00, OK,00,00\r");
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 1, 2, 3 }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary(2);

            var entry = Assert.Single(D64Image.Open(path).DirectoryEntries());
            Assert.Equal("NAME", Encoding.ASCII.GetString(entry.Name));

            OpenForRead(drive, 3, "0:NAME,S,R");
            AssertStatus(drive, "00, OK,00,00\r");
            Assert.Equal(new byte[] { 1, 2, 3 }, ReadAll(drive, 3));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void SendStatusRead(C64DiskDrive drive)
    {
        drive.OpenForHostRead(15, openCommand: false);
        drive.CloseChannel();
    }

    /// <summary>1541 DOS takes S, P, U or L as the type in an OPEN name, for writing as well as reading.</summary>
    [Fact]
    public void PrgFileCanBeWrittenAndReadThroughOpen()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-prg-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            OpenForRead(drive, 2, "PROGRAM,P,W");
            AssertStatus(drive, "00, OK,00,00\r");
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 0x01, 0x08, 0xAA }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary(2);

            var entry = Assert.Single(D64Image.Open(path).DirectoryEntries());
            Assert.Equal(D64Image.FileType.Prg, entry.Type);
            Assert.Equal(new byte[] { 0x01, 0x08, 0xAA }, D64Image.Open(path).ReadFile(entry));

            OpenForRead(drive, 3, "PROGRAM,P,R");
            Assert.Equal(new byte[] { 0x01, 0x08, 0xAA }, ReadAll(drive, 3));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A transfer aborted before the load address leaves a PRG the D64 writer rejects. CLOSE runs inside a bus cycle, so
    /// that must end as a drive error, not as an exception in the emulator.
    /// </summary>
    [Fact]
    public void ClosingAPrgTooShortToStoreReportsADriveError()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-short-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            OpenForRead(drive, 2, "EMPTY,P,W");

            drive.CloseSecondary(2);

            AssertStatus(drive, "25, WRITE ERROR,00,00\r");
            Assert.Empty(D64Image.Open(path).DirectoryEntries());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A file name that is empty, or that PETSCII conversion removes entirely, has no name to store. CLOSE runs inside a
    /// bus cycle, so that must end as the 1541's SYNTAX ERROR (33), not as an exception, and nothing may be stored.
    /// </summary>
    [Theory]
    [InlineData(",S,W")]
    [InlineData("%%%,S,W")]
    public void ClosingAWriteWithoutAUsableFileNameReportsSyntaxError(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-noname-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            OpenForRead(drive, 2, name);
            drive.OpenForHostWrite(2, openCommand: false);
            foreach (var value in new byte[] { 0x01, 0x08, 0xAA }) drive.Write(value);
            drive.CloseChannel();

            var error = Record.Exception(() => drive.CloseSecondary(2));

            Assert.Null(error);
            AssertStatus(drive, "33, SYNTAX ERROR,00,00\r");
            Assert.Empty(D64Image.Open(path).DirectoryEntries());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>On the 1541, SCRATCH is no error when nothing matches: message 01 carries the number of files removed.</summary>
    [Fact]
    public void ScratchReportsHowManyFilesItRemoved()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-scratch-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("OLD", [1, 2, 3], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            SendCommand(drive, "S0:OLD");
            AssertStatus(drive, "01, FILES SCRATCHED,01,00\r");
            SendCommand(drive, "S0:OLD");
            AssertStatus(drive, "01, FILES SCRATCHED,00,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// 1541 DOS clears the error channel once its message has been read to the end: the next read gives 00, OK,00,00 and
    /// does not repeat the old message.
    /// </summary>
    [Fact]
    public void ErrorChannelIsClearedOnceItsMessageHasBeenReadToTheEnd()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-clear-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            SendCommand(drive, "R0:A=0:MISSING");

            AssertStatus(drive, "62, FILE NOT FOUND,00,00\r");
            AssertStatus(drive, "00, OK,00,00\r");
            Assert.False(drive.TryRead(out _)); // nothing is repeated without a new OPEN
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>BASIC GET#15 sends a TALK for every character: each TALK must give the next byte of the message, not its first.</summary>
    [Fact]
    public void StatusIsReadOneBytePerTalkAndTheNextReadAfterTheEndStartsOver()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-talk-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            SendCommand(drive, "R0:A=0:MISSING");
            const string message = "62, FILE NOT FOUND,00,00\r";

            var received = new StringBuilder();
            for (var i = 0; i < message.Length; i++)
            {
                drive.OpenForHostRead(15, openCommand: false);
                Assert.True(drive.TryRead(out var value));
                received.Append((char)value);
            }

            Assert.Equal(message, received.ToString());
            AssertStatus(drive, "00, OK,00,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>A new error replaces a message that was only partly read: the next TALK gives the new message from its start.</summary>
    [Fact]
    public void NewStatusRestartsAPartlyReadMessage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-restart-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            SendCommand(drive, "R0:A=0:MISSING");
            drive.OpenForHostRead(15, openCommand: false);
            for (var i = 0; i < 5; i++) Assert.True(drive.TryRead(out _));

            SendCommand(drive, "S0:*");

            AssertStatus(drive, "33, SYNTAX ERROR,00,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Without a type field a read matches a file of any type, as on the 1541.</summary>
    [Fact]
    public void OpenWithoutTypeFieldReadsAFileOfAnyType()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-notype-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("OLD", [1, 2, 3], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 2, "OLD");

            Assert.Equal(new byte[] { 1, 2, 3 }, ReadAll(drive, 2));
            AssertStatus(drive, "00, OK,00,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Secondary address 0 is LOAD: without a type field it reads a PRG only.</summary>
    [Fact]
    public void OpenWithoutTypeFieldOnSecondaryZeroReadsOnlyAPrg()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-load-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("OLD", [1, 2, 3], D64Image.FileType.Seq);
            image.WriteFile("PROG", [0x01, 0x08, 0xAA]);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            OpenForRead(drive, 0, "OLD");
            AssertStatus(drive, "62, FILE NOT FOUND,00,00\r");
            OpenForRead(drive, 0, "PROG");
            Assert.Equal(new byte[] { 0x01, 0x08, 0xAA }, ReadAll(drive, 0));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>Without a type field a write creates SEQ; secondary address 1 (SAVE) creates PRG.</summary>
    [Theory]
    [InlineData(2, "NEW,,W", D64Image.FileType.Seq)]
    [InlineData(1, "NEW", D64Image.FileType.Prg)]
    public void OpenWithoutTypeFieldForWritingCreatesTheDefaultType(int secondary, string name, D64Image.FileType expected)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-wtype-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            drive.OpenForHostWrite((byte)secondary, openCommand: true);
            foreach (var value in Encoding.ASCII.GetBytes(name + "\r")) drive.Write(value);
            drive.CloseChannel();
            drive.OpenForHostWrite((byte)secondary, openCommand: false);
            foreach (var value in new byte[] { 0x01, 0x08, 0xAA }) drive.Write(value);
            drive.CloseChannel();
            drive.CloseSecondary((byte)secondary);

            var entry = Assert.Single(D64Image.Open(path).DirectoryEntries());
            Assert.Equal(expected, entry.Type);
            AssertStatus(drive, "00, OK,00,00\r");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// SCRATCH, RENAME and COPY must act only on the file that is named. A name that the DOS would store differently (a
    /// wildcard or any other character outside A-Z 0-9 space - .) is a SYNTAX ERROR, and no file may change.
    /// </summary>
    [Theory]
    [InlineData("S0:GAME?")]
    [InlineData("S0:G*")]
    [InlineData("S0:")]
    [InlineData("R0:NEW?=0:GAME")]
    [InlineData("R0:NEW=0:GAME*")]
    [InlineData("C0:NEW=0:GAME?")]
    public void CommandsRefuseANameThatWouldActOnAnotherFile(string command)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-wild-{Guid.NewGuid():N}.d64");
        try
        {
            var image = D64Image.CreateBlank();
            image.WriteFile("GAME", [1, 2, 3], D64Image.FileType.Seq);
            image.WriteFile("G", [4, 5, 6], D64Image.FileType.Seq);
            image.Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);

            SendCommand(drive, command);

            AssertStatus(drive, "33, SYNTAX ERROR,00,00\r");
            var stored = D64Image.Open(path).DirectoryEntries().Select(entry => System.Text.Encoding.ASCII.GetString(entry.Name)).ToArray();
            Assert.Equal(["GAME", "G"], stored);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    /// <summary>
    /// A write channel holds no more than a disk can store. Past that the drive reports 72 DISK FULL at once, so the host does
    /// not keep growing the buffer until CLOSE. A 35-track disk has 664 data blocks of 254 bytes: 168 656 bytes.
    /// </summary>
    [Fact]
    public void WriteChannelRefusesMoreDataThanTheDiskCanHold()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cbm-iec-cap-{Guid.NewGuid():N}.d64");
        try
        {
            D64Image.CreateBlank().Save(path);
            var drive = new C64DiskDrive();
            drive.Insert(path, writable: true);
            OpenForRead(drive, 2, "BIG,S,W");

            drive.OpenForHostWrite(2, openCommand: false);
            for (var i = 0; i < 170_000; i++) drive.Write(1);
            drive.CloseChannel();

            AssertStatus(drive, "72, DISK FULL,00,00\r");
            drive.CloseSecondary(2);
            Assert.Empty(D64Image.Open(path).DirectoryEntries());
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void SendCommand(C64DiskDrive drive, string command)
    {
        drive.OpenForHostWrite(15, openCommand: true);
        foreach (var value in Encoding.ASCII.GetBytes(command + "\r")) drive.Write(value);
        drive.CloseChannel();
    }

    private static void AssertStatus(C64DiskDrive drive, string expected)
    {
        drive.OpenForHostRead(15, openCommand: false);
        Assert.Equal(expected, Encoding.ASCII.GetString(ReadAll(drive, 15)));
    }

    private static void AssertFile(string path, string name, bool exists)
    {
        var present = D64Image.Open(path).DirectoryEntries()
            .Any(entry => Encoding.ASCII.GetString(entry.Name).Equals(name, StringComparison.OrdinalIgnoreCase));
        Assert.Equal(exists, present);
    }

    private static void OpenForRead(C64DiskDrive drive, byte secondary, string name)
    {
        drive.OpenForHostWrite(secondary, openCommand: true);
        foreach (var value in Encoding.ASCII.GetBytes(name + "\r")) drive.Write(value);
        drive.CloseChannel();
        drive.OpenForHostRead(secondary, openCommand: false);
    }

    private static byte[] ReadAll(C64DiskDrive drive, byte secondary)
    {
        OpenReadMode(drive, secondary);
        var bytes = new List<byte>();
        while (drive.TryRead(out var value)) bytes.Add(value);
        return bytes.ToArray();
    }

    private static void OpenReadMode(C64DiskDrive drive, byte secondary) => drive.OpenForHostRead(secondary, openCommand: false);

    internal static byte[] RelativeImage(byte[]? firstRecord = null)
    {
        var path = Path.GetTempFileName();
        try
        {
            D64Image.CreateBlank().Save(path);
            var bytes = File.ReadAllBytes(path);
            var directory = SectorOffset(18, 1);
            bytes[directory + 2] = 0x84;
            bytes[directory + 3] = 17;
            bytes[directory + 4] = 0;
            bytes.AsSpan(directory + 5, 16).Fill(0xA0);
            "RECORDS"u8.CopyTo(bytes.AsSpan(directory + 5));
            bytes[directory + 21] = 18;
            bytes[directory + 22] = 2;
            bytes[directory + 23] = 4;
            var side = SectorOffset(18, 2);
            bytes[side + 16] = 17;
            bytes[side + 17] = 0;
            bytes[side + 18] = 17;
            bytes[side + 19] = 1;
            var firstData = SectorOffset(17, 0);
            var secondData = SectorOffset(17, 1);
            for (var i = 0; i < 254; i++) bytes[firstData + 2 + i] = (byte)i;
            if (firstRecord is not null) firstRecord.CopyTo(bytes, firstData + 2);
            bytes[secondData + 2] = 0xFE;
            bytes[secondData + 3] = 0xFF;
            File.WriteAllBytes(path, bytes);
            return bytes;
        }
        finally { File.Delete(path); }
    }

    private static int SectorOffset(int track, int sector)
    {
        var precedingSectors = 0;
        for (var current = 1; current < track; current++) precedingSectors += D64Image.SectorsIn(current);
        return (precedingSectors + sector) * D64Image.SectorSize;
    }
}
