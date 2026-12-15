#!/usr/bin/env python3
"""Documented Intel 80286 instructions in 16-bit Intel syntax."""
from __future__ import annotations

import re
import sys

from engine import AsmError, eval_expr, run_cli, tokenize
from i8086 import Intel8086, REG16, insert_opcode, operands, parse_operand


FIXED = {
    'PUSHA': (0x60,), 'POPA': (0x61,), 'PUSHAW': (0x60,), 'POPAW': (0x61,),
    'INSB': (0x6C,), 'INSW': (0x6D,), 'OUTSB': (0x6E,), 'OUTSW': (0x6F,),
    'LEAVE': (0xC9,), 'CLTS': (0x0F, 0x06),
}
SYSTEM0 = {'SLDT': 0, 'STR': 1, 'LLDT': 2, 'LTR': 3, 'VERR': 4, 'VERW': 5}
SYSTEM1 = {'SGDT': 0, 'SIDT': 1, 'LGDT': 2, 'LIDT': 3, 'SMSW': 4, 'LMSW': 6}
DESCRIPTORS = {'SGDT', 'SIDT', 'LGDT', 'LIDT'}


class Intel80286(Intel8086):
    name = 'Intel 80286'
    x87_level = 80287
    known_words = (Intel8086.known_words | set(FIXED) | set(SYSTEM0) | set(SYSTEM1) |
                   {'ENTER', 'BOUND', 'ARPL', 'LAR', 'LSL'})

    def encode(self, mnemonic, operand, symbols, pc, strict):
        def fail():
            raise AsmError(f'invalid operands for {mnemonic}: {operand}')

        def number(expr, low, high):
            if not expr.strip():
                fail()
            value = eval_expr(expr, symbols, pc, wrap=False) if strict else 0
            if strict and not low <= value <= high:
                raise AsmError(f'value out of range {low}..{high}: {value}')
            return value

        def data(expr, bits):
            value = number(expr, -(1 << (bits - 1)), (1 << bits) - 1)
            return (value & ((1 << bits) - 1)).to_bytes(bits // 8, 'little')

        def rm(text, field, opcode, width=16, memory_only=False):
            # LEA supplies the shared 16-bit effective-address encoding.
            op = parse_operand(text)
            if op.kind == 'reg' and not memory_only and op.width == width:
                return bytes(opcode) + bytes((0xC0 | field << 3 | op.code,))
            if op.kind != 'mem' or (op.width and op.width != width):
                fail()
            encoded = super(Intel80286, self).encode('LEA', 'AX,' + text, symbols, pc, strict)
            offset = 1 if op.segment else 0
            modrm = (encoded[offset + 1] & 0xC7) | field << 3
            return encoded[:offset] + bytes(opcode) + bytes((modrm,)) + encoded[offset + 2:]

        def short_immediate(op):
            if op.width == 16:
                return False
            if op.width == 8:
                if strict:
                    value = number(op.value, -32768, 65535)
                    if not (-128 <= value <= 127 or 0xFF80 <= value <= 0xFFFF):
                        fail()
                return True
            if any(re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', token) for token in tokenize(op.value)):
                return False
            value = eval_expr(op.value, {}, pc, wrap=False)
            return -128 <= value <= 127 or 0xFF80 <= value <= 0xFFFF

        if mnemonic in FIXED:
            if operand.strip():
                fail()
            return bytes(FIXED[mnemonic])

        if mnemonic in SYSTEM0 or mnemonic in SYSTEM1:
            args = operands(operand)
            if len(args) != 1:
                fail()
            if mnemonic in DESCRIPTORS:
                # FWORD is the six-byte pseudo-descriptor used by SGDT/LGDT.
                text = re.sub(r'^FWORD\s+(?:PTR\s+)?', '', operand.strip(), flags=re.I)
                op = parse_operand(text)
                if op.kind != 'mem' or op.width:
                    fail()
                return rm(text, SYSTEM1[mnemonic], (0x0F, 0x01), memory_only=True)
            field = SYSTEM0[mnemonic] if mnemonic in SYSTEM0 else SYSTEM1[mnemonic]
            return rm(operand, field, (0x0F, 0x00 if mnemonic in SYSTEM0 else 0x01))

        if mnemonic in ('LAR', 'LSL', 'BOUND', 'ARPL'):
            args = operands(operand)
            if len(args) != 2:
                fail()
            dst, src = (part.strip() for part in operand.split(','))
            if mnemonic == 'ARPL':
                reg = parse_operand(src)
                if reg.kind != 'reg' or reg.width != 16:
                    fail()
                return rm(dst, reg.code, (0x63,))
            reg = parse_operand(dst)
            if reg.kind != 'reg' or reg.width != 16:
                fail()
            if mnemonic == 'BOUND':
                return rm(src, reg.code, (0x62,), width=32, memory_only=True)
            return rm(src, reg.code, (0x0F, 0x02 if mnemonic == 'LAR' else 0x03))

        if mnemonic == 'ENTER':
            args = operands(operand)
            if len(args) != 2 or any(arg.kind != 'imm' for arg in args):
                fail()
            return b'\xC8' + data(args[0].value, 16) + data(args[1].value, 8)

        if mnemonic == 'PUSH':
            args = operands(operand)
            if len(args) == 1 and args[0].kind == 'imm':
                op = args[0]
                if op.width not in (0, 8, 16):
                    fail()
                if short_immediate(op):
                    return b'\x6A' + bytes((number(op.value, -32768, 65535) & 255,))
                return b'\x68' + data(op.value, 16)

        if mnemonic == 'IMUL':
            args = operands(operand)
            if len(args) in (2, 3):
                dst = args[0]
                if dst.kind != 'reg' or dst.width != 16 or args[-1].kind != 'imm':
                    fail()
                if len(args) == 2:
                    src_text = dst.value
                else:
                    src_text = re.split(',', operand)[1].strip()
                imm = args[-1]
                if imm.width not in (0, 8, 16):
                    fail()
                short = short_immediate(imm)
                return rm(src_text, dst.code, (0x6B if short else 0x69,)) + (
                    bytes((number(imm.value, -32768, 65535) & 255,)) if short else data(imm.value, 16))

        if mnemonic in ('ROL', 'ROR', 'RCL', 'RCR', 'SHL', 'SAL', 'SHR', 'SAR'):
            args = operands(operand)
            if len(args) == 2 and args[1].kind == 'imm':
                count = args[1]
                if count.width not in (0, 8):
                    fail()
                is_constant = not any(re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', token)
                                      for token in tokenize(count.value))
                if is_constant and eval_expr(count.value, {}, pc, wrap=False) == 1:
                    return super().encode(mnemonic, operand, symbols, pc, strict)
                from i8086 import SHIFT
                width = args[0].width
                if width not in (8, 16):
                    fail()
                text = operand.split(',')[0].strip()
                return rm(text, SHIFT[mnemonic], (0xC0 if width == 8 else 0xC1,), width=width) + data(count.value, 8)

        return super().encode(mnemonic, operand, symbols, pc, strict)


SPEC = Intel80286()


def assemble(source: str, source_name: str = 'source', base_dir: str = '', *, fpu=None):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir, fpu=fpu)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
