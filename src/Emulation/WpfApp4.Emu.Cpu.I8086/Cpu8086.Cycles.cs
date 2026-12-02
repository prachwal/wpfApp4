using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086;

/// <summary>Base cycle cost table.</summary>
public sealed partial class Cpu8086
{
    // --- base cycle costs (docs/emulation/archive/tasks/E24-cpu-8086.md) — fixed-cost / no-ModR/M
    // instructions only; everything whose cost depends on register-vs-memory (only knowable after
    // decoding ModR/M) is handled inline where that's decoded — see the BaseCycles property doc
    // comment and each such handler above.

    private void RegisterBaseCycles()
    {
        BaseCycles.Register(0xC7, 0x04, 4); // ALU AL,Ib (all 8 ops)
        BaseCycles.Register(0xC7, 0x05, 4); // ALU eAX,Iv
        BaseCycles.Register(0xFE, (byte)0xA8, 4); // TEST AL,Ib / TEST eAX,Iv

        // Segment-register PUSH/POP, BCD adjusts (the ALU family's "special slots")
        BaseCycles.Register(0xFF, (byte)0x06, 10); // PUSH ES
        BaseCycles.Register(0xFF, (byte)0x07, 8);  // POP ES
        BaseCycles.Register(0xFF, (byte)0x0E, 10); // PUSH CS
        BaseCycles.Register(0xFF, (byte)0x0F, 8);  // POP CS
        BaseCycles.Register(0xFF, (byte)0x16, 10); // PUSH SS
        BaseCycles.Register(0xFF, (byte)0x17, 8);  // POP SS
        BaseCycles.Register(0xFF, (byte)0x1E, 10); // PUSH DS
        BaseCycles.Register(0xFF, (byte)0x1F, 8);  // POP DS
        BaseCycles.Register(0xFF, (byte)0x27, 4);  // DAA
        BaseCycles.Register(0xFF, (byte)0x2F, 4);  // DAS
        BaseCycles.Register(0xFF, (byte)0x37, 4);  // AAA
        BaseCycles.Register(0xFF, (byte)0x3F, 4);  // AAS

        BaseCycles.Register(0xF8, (byte)0x90, 3);  // XCHG eXX,eAX (reg=0/opcode=0x90 is NOP, also 3 — matches the documented NOP cost)
        BaseCycles.Register(0xF8, (byte)0xB0, 4);  // MOV reg8,Ib
        BaseCycles.Register(0xF8, (byte)0xB8, 4);  // MOV reg16,Iv
        BaseCycles.Register(0xFF, (byte)0xA0, 10); // MOV AL,[addr]
        BaseCycles.Register(0xFF, (byte)0xA1, 10); // MOV AX,[addr]
        BaseCycles.Register(0xFF, (byte)0xA2, 10); // MOV [addr],AL
        BaseCycles.Register(0xFF, (byte)0xA3, 10); // MOV [addr],AX
        BaseCycles.Register(0xFF, (byte)0x98, 2);  // CBW
        BaseCycles.Register(0xFF, (byte)0x99, 5);  // CWD
        BaseCycles.Register(0xFF, (byte)0x9B, 3);  // WAIT — no-op here, but real hardware still spent time polling
        BaseCycles.Register(0xFF, (byte)0x9C, 10); // PUSHF
        BaseCycles.Register(0xFF, (byte)0x9D, 8);  // POPF
        BaseCycles.Register(0xFF, (byte)0x9E, 4);  // SAHF
        BaseCycles.Register(0xFF, (byte)0x9F, 4);  // LAHF
        BaseCycles.Register(0xFF, (byte)0xD7, 11); // XLAT
        BaseCycles.Register(0xFF, (byte)0xD6, 4);  // SALC (undocumented)

        BaseCycles.Register(0xF8, (byte)0x40, 2); // INC reg16 (8086 manual: 2 clocks; the 8-bit form FE /0 is 3)
        BaseCycles.Register(0xF8, (byte)0x48, 2); // DEC reg16
        BaseCycles.Register(0xF8, (byte)0x50, 11); // PUSH reg16
        BaseCycles.Register(0xF8, (byte)0x58, 8);  // POP reg16

        BaseCycles.Register(0xFF, (byte)0xE4, 10); // IN AL,Ib
        BaseCycles.Register(0xFF, (byte)0xE5, 10); // IN eAX,Ib
        BaseCycles.Register(0xFF, (byte)0xE6, 10); // OUT Ib,AL
        BaseCycles.Register(0xFF, (byte)0xE7, 10); // OUT Ib,eAX
        BaseCycles.Register(0xFF, (byte)0xEC, 8);  // IN AL,DX
        BaseCycles.Register(0xFF, (byte)0xED, 8);  // IN eAX,DX
        BaseCycles.Register(0xFF, (byte)0xEE, 8);  // OUT DX,AL
        BaseCycles.Register(0xFF, (byte)0xEF, 8);  // OUT DX,eAX

        BaseCycles.Register(0xFF, (byte)0xE9, 15); // JMP near
        BaseCycles.Register(0xFF, (byte)0xEB, 15); // JMP short
        BaseCycles.Register(0xFF, (byte)0xEA, 15); // JMP far
        BaseCycles.Register(0xE0, (byte)0x60, 4);  // Jcc — not-taken base; +12 if taken
        BaseCycles.Register(0xFF, (byte)0xE8, 19); // CALL near
        BaseCycles.Register(0xFF, (byte)0x9A, 28); // CALL far
        BaseCycles.Register(0xFD, (byte)0xC0, 20); // RET Iw
        BaseCycles.Register(0xFD, (byte)0xC1, 16); // RET (near; the pop of IP is part of the 16 clocks)
        BaseCycles.Register(0xFD, (byte)0xC8, 25); // RETF Iw
        BaseCycles.Register(0xFD, (byte)0xC9, 26); // RETF
        BaseCycles.Register(0xFF, (byte)0xE0, 5);  // LOOPNZ — not-taken base; +12 if taken
        BaseCycles.Register(0xFF, (byte)0xE1, 6);  // LOOPZ — not-taken base; +12 if taken
        BaseCycles.Register(0xFF, (byte)0xE2, 5);  // LOOP
        BaseCycles.Register(0xFF, (byte)0xE3, 6);  // JCXZ — not taken; handler adds 12 when taken

        BaseCycles.Register(0xFF, (byte)0xCC, 52); // INT 3
        BaseCycles.Register(0xFF, (byte)0xCD, 51); // INT Ib
        BaseCycles.Register(0xFF, (byte)0xCE, 4);  // INTO — not-taken; handler adds 49 cycles when taken
        BaseCycles.Register(0xFF, (byte)0xCF, 32); // IRET

        BaseCycles.Register(0xFF, (byte)0xF4, 2); // HLT
        BaseCycles.Register(0xFF, (byte)0xF5, 2); // CMC
        BaseCycles.Register(0xFF, (byte)0xF8, 2); // CLC
        BaseCycles.Register(0xFF, (byte)0xF9, 2); // STC
        BaseCycles.Register(0xFF, (byte)0xFA, 2); // CLI
        BaseCycles.Register(0xFF, (byte)0xFB, 2); // STI
        BaseCycles.Register(0xFF, (byte)0xFC, 2); // CLD
        BaseCycles.Register(0xFF, (byte)0xFD, 2); // STD
        BaseCycles.Register(0xFF, (byte)0xD4, 83); // AAM
        BaseCycles.Register(0xFF, (byte)0xD5, 60); // AAD
    }
}
