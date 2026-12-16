namespace WpfApp4.Modules.Apple2.Services;

using WpfApp4.Emu.Machines.Apple2;

internal static class Apple2DiagnosticRom
{
    public static byte[] Create()
    {
        byte[] rom = new byte[Apple2Machine.RomLength];
        Array.Fill(rom, (byte)0xEA);
        List<byte> program = [];
        program.AddRange([0xA9, 0xA0, 0xA2, 0x00]);
        program.AddRange([0x9D, 0x00, 0x04, 0x9D, 0x00, 0x05, 0x9D, 0x00, 0x06, 0x9D, 0x00, 0x07, 0xE8, 0xD0, 0xF1]);
        const string banner = "APPLE II READY 48K";
        for (int i = 0; i < banner.Length; i++)
        {
            program.Add(0xA9);
            program.Add((byte)(banner[i] | 0x80));
            program.Add(0x8D);
            program.Add((byte)(0x00 + i));
            program.Add(0x04);
        }

        ushort loopAddress = (ushort)(0xE000 + program.Count);
        program.AddRange([0xAD, 0x00, 0xC0, 0x10, 0xFB, 0x29, 0x7F, 0x8D, 0x80, 0x04, 0xAD, 0x10, 0xC0, 0x4C,
            (byte)loopAddress, (byte)(loopAddress >> 8)]);
        program.CopyTo(rom, 0);
        rom[0x1FFC] = 0x00;
        rom[0x1FFD] = 0xE0;
        rom[0x1FFE] = 0x00;
        rom[0x1FFF] = 0xE0;
        return rom;
    }
}
