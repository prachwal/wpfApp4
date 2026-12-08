namespace WpfApp4.Emu.Machines.Console68000;

/// <summary>Generated MC68000 reset ROM with a prompt, help command, fixed memory dump and character echo.</summary>
public static class Console68000Firmware
{
    private const uint Output = 0x00FF0000;
    private const uint Status = 0x00FF0002;
    private const uint Input = 0x00FF0004;

    public static byte[] BuildRom()
    {
        byte[] rom = new byte[0x10000];
        for (int i = 0; i < rom.Length; i += 2) { rom[i] = 0x4E; rom[i + 1] = 0x72; }
        WriteLong(rom, 0, 0x000FFFF0);
        WriteLong(rom, 4, 0x00F00008);

        List<byte> code = [];
        List<(int Offset, string Label, bool IsWord)> branches = [];
        Dictionary<string, int> labels = [];
        void Word(ushort value) { code.Add((byte)(value >> 8)); code.Add((byte)value); }
        void Long(uint value) { Word((ushort)(value >> 16)); Word((ushort)value); }
        int Branch(ushort opcode, string label) { int offset = code.Count; Word(opcode); branches.Add((offset, label, false)); return offset; }
        int BranchWord(ushort opcode, string label) { int offset = code.Count; Word(opcode); Word(0); branches.Add((offset, label, true)); return offset; }
        void Mark(string label) => labels.Add(label, code.Count);
        void MoveImmediateToOutput(byte value) { Word(0x13FC); Word(value); Long(Output); }
        void Print(string value) { foreach (byte valueByte in System.Text.Encoding.ASCII.GetBytes(value)) MoveImmediateToOutput(valueByte); }

        Print("68000> ");
        Mark("poll");
        Word(0x1039); Long(Status); // MOVE.B status,D0
        Branch(0x6700, "poll");
        Word(0x1239); Long(Input); // MOVE.B input,D1
        Word(0x0C01); Word('?'); // CMPI.B #'?',D1
        BranchWord(0x6600, "check-dump");
        Print("D dump 001000-00100F; G runs 001000; M writes next byte to 001000\r\n");
        BranchWord(0x6000, "poll");

        Mark("check-dump");
        Word(0x0C01); Word('D'); // CMPI.B #'D',D1
        BranchWord(0x6600, "check-modify");
        Print("001000: ");
        for (uint address = 0x1000; address < 0x1010; address++)
        {
            Word(0x1439); Long(address); // MOVE.B absolute-long,D2
            Word(0x13C2); Long(Output);  // MOVE.B D2,output
        }
        Print("\r\n");
        BranchWord(0x6000, "poll");

        Mark("check-modify");
        Word(0x0C01); Word('M'); // CMPI.B #'M',D1
        BranchWord(0x6600, "check-go");
        Print("M: type one byte for 001000\r\n");
        Mark("modify-poll");
        Word(0x1039); Long(Status);
        Branch(0x6700, "modify-poll");
        Word(0x1239); Long(Input); // MOVE.B input,D1
        Word(0x13C1); Long(0x00001000); // MOVE.B D1,$001000
        Word(0x13C1); Long(Output);
        BranchWord(0x6000, "poll");

        Mark("check-go");
        Word(0x0C01); Word('G'); // CMPI.B #'G',D1
        BranchWord(0x6600, "echo");
        Word(0x4EF9); Long(0x00001000); // JMP $001000

        Mark("echo");
        Word(0x13C1); Long(Output); // MOVE.B D1,output
        BranchWord(0x6000, "poll");

        foreach ((int offset, string label, bool isWord) in branches)
        {
            int displacement = labels[label] - (offset + 2);
            if (isWord)
            {
                if (displacement is < short.MinValue or > short.MaxValue) throw new InvalidOperationException($"Firmware branch to {label} is out of range.");
                code[offset + 2] = (byte)(displacement >> 8);
                code[offset + 3] = (byte)displacement;
            }
            else
            {
                if (displacement is < sbyte.MinValue or > sbyte.MaxValue) throw new InvalidOperationException($"Firmware branch to {label} is out of range.");
                code[offset + 1] = unchecked((byte)(sbyte)displacement);
            }
        }

        code.CopyTo(rom, 8);
        return rom;
    }

    private static void WriteLong(byte[] bytes, int offset, uint value)
    {
        bytes[offset] = (byte)(value >> 24); bytes[offset + 1] = (byte)(value >> 16);
        bytes[offset + 2] = (byte)(value >> 8); bytes[offset + 3] = (byte)value;
    }
}
