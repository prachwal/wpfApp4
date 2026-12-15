#!/usr/bin/env python3
"""Intel 80486 integer and system assembler."""
import sys

from engine import AsmError, run_cli
from i80386 import Intel80386, REG32, parse


class Intel80486(Intel80386):
    name = 'Intel 80486'
    x87_level = 80486
    known_words = Intel80386.known_words | {'BSWAP', 'XADD', 'CMPXCHG', 'INVD', 'WBINVD', 'INVLPG'}

    def encode(self, mnemonic, operand, symbols, pc, strict):
        def fail():
            raise AsmError(f'invalid operands for {mnemonic}: {operand}')

        if mnemonic == 'LOCK':
            parts = operand.strip().split(None, 1)
            lockable = {'ADD', 'ADC', 'AND', 'BTC', 'BTR', 'BTS', 'CMPXCHG', 'DEC',
                        'INC', 'NEG', 'NOT', 'OR', 'SBB', 'SUB', 'XADD', 'XCHG', 'XOR'}
            if len(parts) != 2 or parts[0].upper() not in lockable:
                fail()
            instruction, operands = parts[0].upper(), parts[1].split(',')
            expected = 1 if instruction in ('DEC', 'INC', 'NEG', 'NOT') else 2
            if len(operands) != expected:
                fail()
            args = [parse(arg) for arg in operands]
            if args[0].kind != 'mem' and not (instruction == 'XCHG' and args[1].kind == 'mem'):
                fail()
            encoded = super().encode(mnemonic, operand, symbols, pc, strict)
            pos = encoded.index(0xF0)
            encoded = encoded[:pos] + encoded[pos + 1:]
            pos = 0
            while encoded[pos] in (0x26, 0x2E, 0x36, 0x3E, 0x64, 0x65, 0x67):
                pos += 1
            return encoded[:pos] + b'\xF0' + encoded[pos:]

        if mnemonic in ('INVD', 'WBINVD'):
            if operand.strip():
                fail()
            return bytes((0x0F, 0x08 if mnemonic == 'INVD' else 0x09))
        if mnemonic == 'BSWAP':
            reg = operand.strip().upper()
            if reg not in REG32:
                fail()
            return (b'\x66' if self.bits == 16 else b'') + bytes((0x0F, 0xC8 + REG32[reg]))
        if mnemonic in ('XADD', 'CMPXCHG'):
            args = [parse(arg) for arg in operand.split(',')]
            if len(args) != 2:
                fail()
            dst, src = args
            if dst.kind not in ('reg', 'mem') or src.kind != 'reg' or src.width not in (8, 16, 32):
                fail()
            # ADD uses the same ModR/M and prefixes for r/m, register.
            encoded = super().encode('ADD', operand, symbols, pc, strict)
            pos = 0
            while encoded[pos] in (0x26, 0x2E, 0x36, 0x3E, 0x64, 0x65, 0x66, 0x67):
                pos += 1
            opcode = (0xC0 if mnemonic == 'XADD' else 0xB0) + (src.width != 8)
            return encoded[:pos] + bytes((0x0F, opcode)) + encoded[pos + 1:]
        if mnemonic == 'INVLPG':
            op = parse(operand)
            if op.kind != 'mem' or op.width not in (0, 8):
                fail()
            mem = (op.segment + ':' if op.segment else '') + '[' + op.value + ']'
            # SGDT shares the 0F 01 /r encoding with INVLPG.
            encoded = bytearray(super().encode('SGDT', mem, symbols, pc, strict))
            pos = encoded.index(0x0F) + 2
            encoded[pos] |= 7 << 3
            return bytes(encoded)
        return super().encode(mnemonic, operand, symbols, pc, strict)


SPEC = Intel80486()


def assemble(source: str, source_name: str = 'source', base_dir: str = '', bits: int = 32, *, fpu=None):
    from engine import assemble as engine_assemble
    return engine_assemble(source, Intel80486(bits), source_name, base_dir, fpu=fpu)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
