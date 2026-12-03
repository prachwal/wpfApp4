using System.Numerics;
using System.Text.Json;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I80286;

/// <summary>Base cycle cost table.</summary>
public sealed partial class Cpu80286
{
    // --- base cycle costs (docs/emulation/archive/tasks/E24-cpu-80286.md) — fixed-cost / no-ModR/M
    // instructions only; everything whose cost depends on register-vs-memory (only knowable after
    // decoding ModR/M) is handled inline where that's decoded — see the BaseCycles property doc
    // comment and each such handler above.

    private void RegisterBaseCycles()
    {
        BaseCycles.Register(0xC7, 0x04, 3); // ALU AL,Ib (all 8 ops)
        BaseCycles.Register(0xC7, 0x05, 3); // ALU eAX,Iv
        BaseCycles.Register(0xFE, (byte)0xA8, 3); // TEST AL,Ib / TEST eAX,Iv

        // Segment-register PUSH/POP, BCD adjusts (the ALU family's "special slots")
        BaseCycles.Register(0xFF, (byte)0x06, 3); // PUSH ES
        BaseCycles.Register(0xFF, (byte)0x07, 5); // POP ES
        BaseCycles.Register(0xFF, (byte)0x0E, 3); // PUSH CS
        BaseCycles.Register(0xFF, (byte)0x16, 3); // PUSH SS
        BaseCycles.Register(0xFF, (byte)0x17, 5); // POP SS
        BaseCycles.Register(0xFF, (byte)0x1E, 3); // PUSH DS
        BaseCycles.Register(0xFF, (byte)0x1F, 5); // POP DS
        BaseCycles.Register(0xFF, (byte)0x27, 3); // DAA
        BaseCycles.Register(0xFF, (byte)0x2F, 3); // DAS
        BaseCycles.Register(0xFF, (byte)0x37, 3); // AAA
        BaseCycles.Register(0xFF, (byte)0x3F, 3); // AAS

        BaseCycles.Register(0xF8, (byte)0x90, 3);  // XCHG eXX,eAX (reg=0/opcode=0x90 is NOP, also 3 — matches the documented NOP cost)
        BaseCycles.Register(0xF8, (byte)0xB0, 2); // MOV reg8,Ib
        BaseCycles.Register(0xF8, (byte)0xB8, 2); // MOV reg16,Iv
        BaseCycles.Register(0xFF, (byte)0xA0, 5); // MOV AL,[addr]
        BaseCycles.Register(0xFF, (byte)0xA1, 5); // MOV AX,[addr]
        BaseCycles.Register(0xFF, (byte)0xA2, 3); // MOV [addr],AL
        BaseCycles.Register(0xFF, (byte)0xA3, 3); // MOV [addr],AX
        BaseCycles.Register(0xFF, (byte)0x98, 2);  // CBW
        BaseCycles.Register(0xFF, (byte)0x99, 2);  // CWD
        BaseCycles.Register(0xFF, (byte)0x9B, 3);  // WAIT — no-op here, but real hardware still spent time polling
        BaseCycles.Register(0xFF, (byte)0x9C, 3); // PUSHF
        BaseCycles.Register(0xFF, (byte)0x9D, 5); // POPF
        BaseCycles.Register(0xFF, (byte)0x9E, 2); // SAHF
        BaseCycles.Register(0xFF, (byte)0x9F, 2); // LAHF
        BaseCycles.Register(0xFF, (byte)0xD6, 2); // SALC (undocumented)
        BaseCycles.Register(0xFF, (byte)0xD7, 11); // XLAT

        BaseCycles.Register(0xF8, (byte)0x40, 2); // INC reg16 (80286 manual: 2 clocks; the 8-bit form FE /0 is 3)
        BaseCycles.Register(0xF8, (byte)0x48, 2); // DEC reg16
        BaseCycles.Register(0xF8, (byte)0x50, 3); // PUSH reg16
        BaseCycles.Register(0xF8, (byte)0x58, 5); // POP reg16

        BaseCycles.Register(0xFF, (byte)0xE4, 5); // IN AL,Ib
        BaseCycles.Register(0xFF, (byte)0xE5, 5); // IN eAX,Ib
        BaseCycles.Register(0xFF, (byte)0xE6, 3); // OUT Ib,AL
        BaseCycles.Register(0xFF, (byte)0xE7, 3); // OUT Ib,eAX
        BaseCycles.Register(0xFF, (byte)0xEC, 5); // IN AL,DX
        BaseCycles.Register(0xFF, (byte)0xED, 5); // IN eAX,DX
        BaseCycles.Register(0xFF, (byte)0xEE, 3); // OUT DX,AL
        BaseCycles.Register(0xFF, (byte)0xEF, 3); // OUT DX,eAX

        BaseCycles.Register(0xFF, (byte)0xE9, 7); // JMP near
        BaseCycles.Register(0xFF, (byte)0xEB, 7); // JMP short
        BaseCycles.Register(0xFF, (byte)0xEA, 11); // JMP far in real mode
        BaseCycles.Register(0xF0, (byte)0x70, 3);  // Jcc — not taken (Intel: 3; taken base: 7)
        BaseCycles.Register(0xFF, (byte)0xE8, 7); // CALL near
        BaseCycles.Register(0xFF, (byte)0x9A, 13); // CALL far in real mode
        BaseCycles.Register(0xFF, (byte)0xC2, 11); // RET Iw
        BaseCycles.Register(0xFF, (byte)0xC3, 11); // RET
        BaseCycles.Register(0xFF, (byte)0xCA, 15); // RETF Iw in real mode
        BaseCycles.Register(0xFF, (byte)0xCB, 15); // RETF in real mode
        BaseCycles.Register(0xFF, (byte)0xE0, 4);  // LOOPNZ — not taken; taken base: 8
        BaseCycles.Register(0xFF, (byte)0xE1, 4);  // LOOPE — not taken; taken base: 8
        BaseCycles.Register(0xFF, (byte)0xE2, 4);  // LOOP — not taken; taken base: 8
        BaseCycles.Register(0xFF, (byte)0xE3, 4);  // JCXZ — not taken; taken base: 8

        BaseCycles.Register(0xFF, (byte)0xCC, 23); // INT 3
        BaseCycles.Register(0xFF, (byte)0xCD, 23); // INT Ib
        BaseCycles.Register(0xFF, (byte)0xCE, 3);  // INTO — no-jump base
        BaseCycles.Register(0xFF, (byte)0xCF, 32); // IRET

        BaseCycles.Register(0xFF, (byte)0xF4, 2); // HLT
        BaseCycles.Register(0xFF, (byte)0xF5, 2); // CMC
        BaseCycles.Register(0xFF, (byte)0xF8, 2); // CLC
        BaseCycles.Register(0xFF, (byte)0xF9, 2); // STC
        BaseCycles.Register(0xFF, (byte)0xFA, 2); // CLI
        BaseCycles.Register(0xFF, (byte)0xFB, 2); // STI
        BaseCycles.Register(0xFF, (byte)0xFC, 2); // CLD
        BaseCycles.Register(0xFF, (byte)0xFD, 2); // STD
        BaseCycles.Register(0xFF, (byte)0xD4, 16); // AAM
        BaseCycles.Register(0xFF, (byte)0xD5, 14); // AAD
    }
}
