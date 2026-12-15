using System.IO;
using WpfApp4.Modules.Pc.Services;
using Xunit;

namespace WpfApp4.Modules.Pc.Tests;

public sealed class PcDisassemblerDefaultSizeTests
{
    [Fact]
    public void Default32BitCodeUses16BitOverridesOnlyOnce()
    {
        byte[] code = [0xB8, 0x78, 0x56, 0x34, 0x12,
            0x66, 0x66, 0xB8, 0x34, 0x12,
            0x8B, 0x44, 0x8D, 0xF0,
            0x67, 0x67, 0x8B, 0x46, 0xFE,
            0x66, 0x67, 0x8B, 0x46, 0xFE, 0xF4];

        string listing = Pc386Disassembler.Disassemble(0, 6, address => code[address], default32: true);

        Assert.Contains("MOV EAX,#$12345678", listing, StringComparison.Ordinal);
        Assert.Contains("MOV AX,#$1234", listing, StringComparison.Ordinal);
        Assert.Contains("MOV EAX,[EBP+ECX*4-$10]", listing, StringComparison.Ordinal);
        Assert.Contains("MOV EAX,[BP-$2]", listing, StringComparison.Ordinal);
        Assert.Contains("MOV AX,[BP-$2]", listing, StringComparison.Ordinal);
        Assert.Contains("$00000018:", listing, StringComparison.Ordinal);
        Assert.Contains("HLT", listing, StringComparison.Ordinal);
    }

    [Fact]
    public void SessionUsesCodeSegmentSizeOnlyAtCurrentUnpagedPc()
    {
        string folder = Directory.CreateTempSubdirectory("pc386-code-size").FullName;
        try
        {
            string biosPath = Path.Combine(folder, "bios.bin");
            string romPath = Path.Combine(folder, "vga.bin");
            byte[] bios = new byte[0x10000];
            Array.Fill(bios, (byte)0xF4);
            // Load a GDT, enable protected mode, and jump to a 32-bit code segment based at F0000h.
            byte[] setup = [0xB8, 0x00, 0xF0, 0x8E, 0xD8, 0x0F, 0x01, 0x16, 0x80, 0xE0,
                0x0F, 0x20, 0xC0, 0x0D, 0x01, 0x00, 0x0F, 0x22, 0xC0, 0xEA, 0x30, 0xE0, 0x08, 0x00];
            setup.CopyTo(bios, 0xE000);
            byte[] instruction = [0xB8, 0x78, 0x56, 0x34, 0x12];
            instruction.CopyTo(bios, 0xE030);
            instruction.CopyTo(bios, 0xE040);
            new byte[] { 0x0F, 0x00, 0x90, 0xE0, 0x0F, 0x00 }.CopyTo(bios, 0xE080);
            new byte[] { 0xFF, 0xFF, 0x00, 0x00, 0x0F, 0x9A, 0xCF, 0x00 }.CopyTo(bios, 0xE098);
            new byte[] { 0xEA, 0x00, 0xE0, 0x00, 0xF0 }.CopyTo(bios, 0xFFF0);
            File.WriteAllBytes(biosPath, bios);
            byte[] rom = new byte[512];
            rom[0] = 0x55; rom[1] = 0xAA;
            File.WriteAllBytes(romPath, rom);

            using PcEmulatorSession session = new(name => name == PcEmulatorSession.Bios386File ? biosPath
                : name == PcEmulatorSession.VgaOptionRomFile ? romPath : null);
            Assert.True(session.SelectProfile("pc486dx2-vga"));
            session.PowerCycle();
            for (int i = 0; i < 8; i++) session.StepInstruction();

            Assert.Contains("MOV EAX,#$12345678", session.DisassembleAt(0xFE030, 1), StringComparison.Ordinal);
            Assert.Contains("MOV AX,#$5678", session.DisassembleAt(0xFE040, 1), StringComparison.Ordinal);
            Assert.Contains("MOV EAX,#$12345678", session.DisassembleAt(0xFE040, 1, 32), StringComparison.Ordinal);
            Assert.Contains("MOV AX,#$5678", session.DisassembleAt(0xFE030, 1, 16), StringComparison.Ordinal);
            Assert.Throws<ArgumentOutOfRangeException>(() => session.DisassembleAt(0xFE030, 1, 64));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
