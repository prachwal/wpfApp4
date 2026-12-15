#!/usr/bin/env python3
"""Intel 80386 assembler in 16- or 32-bit Intel syntax."""
from __future__ import annotations

from dataclasses import dataclass
import re
import sys

from engine import AsmError, CpuSpec, eval_expr, run_cli, tokenize
from i8086 import ARITH, EA, FIXED, GROUP3, JCC, LOOP, PREFIX, REG8, REG16, SEG_PREFIX, SHIFT
from i80286 import FIXED as FIXED286, SYSTEM0, SYSTEM1, DESCRIPTORS

REG32 = {name: i for i, name in enumerate(('EAX', 'ECX', 'EDX', 'EBX', 'ESP', 'EBP', 'ESI', 'EDI'))}
SEG = {name: i for i, name in enumerate(('ES', 'CS', 'SS', 'DS', 'FS', 'GS'))}
SEG_PREFIX = {**SEG_PREFIX, 'FS': 0x64, 'GS': 0x65}
SPECIAL = {**{f'CR{i}': i for i in (0, 2, 3)}, **{f'DR{i}': i for i in (0, 1, 2, 3, 6, 7)},
           'TR6': 6, 'TR7': 7}
SETCC = {'SET' + name[1:]: code - 0x70 for name, code in JCC.items()}
BIT = {'BT': 4, 'BTS': 5, 'BTR': 6, 'BTC': 7}
NEW_FIXED = {'CWDE': (0x98, 32), 'CDQ': (0x99, 32), 'PUSHFD': (0x9C, 32),
             'POPFD': (0x9D, 32), 'IRETD': (0xCF, 32), 'PUSHAD': (0x60, 32),
             'POPAD': (0x61, 32), 'PUSHAW': (0x60, 16), 'POPAW': (0x61, 16),
             'MOVSD': (0xA5, 32), 'CMPSD': (0xA7, 32), 'STOSD': (0xAB, 32),
             'LODSD': (0xAD, 32), 'SCASD': (0xAF, 32), 'INSD': (0x6D, 32),
             'OUTSD': (0x6F, 32)}
NEW_OPS = {'MOVSX', 'MOVZX', 'BSF', 'BSR', 'SHLD', 'SHRD', 'LSS', 'LFS', 'LGS', 'JECXZ'}


@dataclass
class Op:
    kind: str
    value: str = ''
    width: int = 0
    code: int = 0
    segment: str = ''
    qualifier: str = ''


def parse(text):
    text = text.strip()
    qualifier = ''
    width = 0
    match = re.match(r'^(BYTE|WORD|DWORD|FWORD|QWORD|FAR|NEAR|SHORT)\s+(?:PTR\s+)?', text, re.I)
    if match:
        qualifier = match[1].upper()
        width = {'BYTE': 8, 'WORD': 16, 'DWORD': 32, 'FWORD': 48, 'QWORD': 64}.get(qualifier, 0)
        text = text[match.end():].strip()
    upper = text.upper()
    for table, bits, kind in ((REG8, 8, 'reg'), (REG16, 16, 'reg'), (REG32, 32, 'reg'),
                             (SEG, 16, 'seg'), (SPECIAL, 32, 'special')):
        if upper in table:
            if width and width != bits:
                raise AsmError('register size mismatch')
            return Op(kind, upper, bits, table[upper], qualifier=qualifier)
    segment = ''
    match = re.match(r'^(ES|CS|SS|DS|FS|GS)\s*:\s*', text, re.I)
    if match:
        segment = match[1].upper()
        text = text[match.end():].strip()
    if text.startswith('[') and text.endswith(']'):
        inner = text[1:-1].strip()
        match = re.match(r'^(ES|CS|SS|DS|FS|GS)\s*:\s*', inner, re.I)
        if match:
            if segment:
                raise AsmError('duplicate segment override')
            segment = match[1].upper()
            inner = inner[match.end():].strip()
        if not inner:
            raise AsmError('empty memory operand')
        return Op('mem', inner, width, segment=segment, qualifier=qualifier)
    if segment:
        raise AsmError('segment override requires memory operand')
    return Op('imm', text, width, qualifier=qualifier)


class Intel80386(CpuSpec):
    name = 'Intel 80386'
    word_endian = 'little'
    expression_wrap = False
    x87_level = 80387
    known_words = (set(FIXED) | set(FIXED286) | set(SYSTEM0) | set(SYSTEM1) | set(ARITH) |
                   set(GROUP3) | set(SHIFT) | set(JCC) | set(LOOP) | set(PREFIX) | set(NEW_FIXED) |
                   set(SETCC) | set(BIT) | NEW_OPS | {'MOV', 'XCHG', 'LEA', 'LDS', 'LES', 'PUSH',
                   'POP', 'INC', 'DEC', 'TEST', 'CALL', 'JMP', 'RET', 'RETF', 'INT', 'IN',
                   'OUT', 'AAM', 'AAD', 'ENTER', 'BOUND', 'ARPL', 'LAR', 'LSL'})

    def __init__(self, bits=32):
        if bits not in (16, 32):
            raise ValueError('bits must be 16 or 32')
        self.bits = bits

    def size(self, mnemonic, operand, symbols, pc):
        return len(self.encode(mnemonic, operand, symbols, pc, False))

    def emit(self, mnemonic, operand, symbols, pc, size_hint):
        return self.encode(mnemonic, operand, symbols, pc, True)

    def encode(self, mnemonic, operand, symbols, pc, strict):
        def fail():
            raise AsmError(f'invalid operands for {mnemonic}: {operand}')

        def number(expr, low, high):
            if not expr.strip():
                fail()
            n = eval_expr(expr, symbols, pc, wrap=False) if strict else 0
            if strict and not low <= n <= high:
                raise AsmError(f'value out of range {low}..{high}: {n}')
            return n

        def data(expr, bits):
            n = number(expr, -(1 << (bits - 1)), (1 << bits) - 1)
            return (n & ((1 << bits) - 1)).to_bytes(bits // 8, 'little')

        def constant(expr):
            return bool(expr) and not any(re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', t) for t in tokenize(expr))

        def prefixes(width=0, address=0, segment=''):
            p = bytes((SEG_PREFIX[segment],)) if segment else b''
            if address and address != self.bits:
                p += b'\x67'
            if width in (16, 32) and width != self.bits:
                p += b'\x66'
            return p

        def rm(op, field, opcode, width=0, memory_only=False, prefix_width=None):
            pw = width if prefix_width is None else prefix_width
            if op.kind == 'reg' and not memory_only:
                if width and op.width != width:
                    fail()
                return prefixes(pw) + bytes(opcode) + bytes((0xC0 | field << 3 | op.code,))
            if op.kind != 'mem' or (width and op.width and op.width != width):
                fail()
            terms = re.split(r'([+-])', op.value.replace(' ', ''))
            regs, expr = [], ''
            for i in range(0, len(terms), 2):
                sign = '+' if i == 0 else terms[i - 1]
                term = terms[i]
                if not term and i == 0:
                    continue
                if not term:
                    fail()
                match = re.fullmatch(r'([A-Za-z]+)(?:\*([1248]))?', term)
                reg = match[1].upper() if match else ''
                if reg in REG16 or reg in REG32 or reg in REG8:
                    if sign == '-' or reg in REG8:
                        fail()
                    regs.append((reg, int(match[2] or 1)))
                else:
                    expr += (sign if expr or sign == '-' else '') + term
            widths = {16 if r in REG16 else 32 for r, _ in regs}
            if len(widths) > 1:
                fail()
            address = next(iter(widths), self.bits)
            pre = prefixes(pw, address, op.segment) + bytes(opcode)
            dispbits = address
            if address == 16:
                if any(scale != 1 for _, scale in regs):
                    fail()
                key = tuple(sorted((r for r, _ in regs), key=lambda r: ('BX', 'BP', 'SI', 'DI').index(r))) if regs and all(r in ('BX', 'BP', 'SI', 'DI') for r, _ in regs) else ()
                if regs and key not in EA:
                    fail()
                if not regs:
                    return pre + bytes((field << 3 | 6,)) + data(expr, 16)
                base = EA[key]
                sib = b''
                force = base == 6
            else:
                if len(regs) > 2:
                    fail()
                base_reg, index, scale = None, None, 1
                for reg, mult in regs:
                    if mult != 1:
                        if index is not None or reg == 'ESP':
                            fail()
                        index, scale = reg, mult
                    elif base_reg is None:
                        base_reg = reg
                    elif index is None and reg != 'ESP':
                        index = reg
                    elif index is None and base_reg != 'ESP':
                        index, base_reg = base_reg, reg
                    else:
                        fail()
                if not regs:
                    return pre + bytes((field << 3 | 5,)) + data(expr, 32)
                if index == 'ESP':
                    fail()
                if base_reg is None:
                    sib = bytes((((scale.bit_length() - 1) << 6) | (REG32[index] << 3) | 5,))
                    return pre + bytes((field << 3 | 4,)) + sib + data(expr or '0', 32)
                base = REG32[base_reg]
                force = base == 5
                if index is not None or base == 4:
                    sib = bytes((((scale.bit_length() - 1) << 6) |
                                 ((REG32[index] if index else 4) << 3) | base,))
                    base = 4
                else:
                    sib = b''
            is_const = not expr or constant(expr)
            disp = eval_expr(expr, {}, pc, wrap=False) if expr and is_const else 0
            if (1 << dispbits) - 128 <= disp < (1 << dispbits):
                disp -= 1 << dispbits
            if is_const and disp == 0 and not force:
                mode, tail = 0, b''
            elif is_const and -128 <= disp <= 127:
                mode, tail = 1, bytes((disp & 255,))
            else:
                mode, tail = 2, data(expr, dispbits)
            return pre + bytes((mode << 6 | field << 3 | base,)) + sib + tail

        def width_of(*ops):
            widths = {op.width for op in ops if op.width}
            if len(widths) != 1 or not widths <= {8, 16, 32}:
                fail()
            return widths.pop()

        def short_imm(op, width):
            if op.width not in (0, 8, width):
                fail()
            if op.width == width:
                return False
            if not constant(op.value):
                return op.width == 8
            n = eval_expr(op.value, {}, pc, wrap=False)
            fits = -128 <= n <= 127 or (1 << width) - 128 <= n < (1 << width)
            if op.width == 8 and strict and not fits:
                fail()
            return fits or op.width == 8

        def rel(op, length, bits):
            target = number(op.value, 0, 0xFFFFFFFF)
            delta = target - (pc + length)
            if bits == 32:
                delta = ((delta + (1 << 31)) & 0xFFFFFFFF) - (1 << 31)
            elif bits == 16 or self.bits == 16:
                delta = ((delta + 0x8000) & 0xFFFF) - 0x8000
            if strict and not -(1 << (bits - 1)) <= delta < (1 << (bits - 1)):
                raise AsmError(f'relative branch out of range: {delta}')
            return (delta & ((1 << bits) - 1)).to_bytes(bits // 8, 'little')

        args = [parse(x) for x in operand.split(',')] if operand.strip() else []
        if mnemonic in NEW_FIXED:
            if args:
                fail()
            code, width = NEW_FIXED[mnemonic]
            return prefixes(width) + bytes((code,))
        if mnemonic in FIXED or mnemonic in FIXED286:
            if args:
                fail()
            if mnemonic in ('PUSHA', 'POPA'):
                return bytes((0x60 if mnemonic == 'PUSHA' else 0x61,))
            if mnemonic in ('PUSHF', 'POPF', 'IRET'):
                code = FIXED[mnemonic]
                return bytes((code,)) if isinstance(code, int) else bytes(code)
            if mnemonic in ('CBW', 'CWD', 'MOVSW', 'CMPSW', 'STOSW', 'LODSW', 'SCASW', 'INSW', 'OUTSW'):
                code = FIXED.get(mnemonic, FIXED286.get(mnemonic))
                return prefixes(16) + bytes((code,)) if isinstance(code, int) else prefixes(16) + bytes(code)
            code = FIXED.get(mnemonic, FIXED286.get(mnemonic))
            return bytes((code,)) if isinstance(code, int) else bytes(code)
        if mnemonic in PREFIX:
            parts = operand.strip().split(None, 1)
            if not parts or parts[0].upper() in PREFIX:
                fail()
            instruction = self.encode(parts[0].upper(), parts[1] if len(parts) > 1 else '',
                                      symbols, pc + 1, strict)
            prefix = bytes((PREFIX[mnemonic],))
            if instruction.startswith(b'\x67'):
                return instruction[:1] + prefix + instruction[1:]
            if instruction.startswith(b'\x66'):
                return instruction[:1] + prefix + instruction[1:]
            return prefix + instruction
        if mnemonic in JCC or mnemonic in LOOP or mnemonic == 'JECXZ':
            if len(args) != 1 or args[0].kind != 'imm':
                fail()
            op = args[0]
            if mnemonic in JCC and op.qualifier in ('NEAR', 'WORD', 'DWORD'):
                width = op.width or self.bits
                pre = prefixes(width)
                return pre + bytes((0x0F, JCC[mnemonic] + 0x10)) + rel(op, len(pre) + 2 + width // 8, width)
            if op.qualifier not in ('', 'SHORT'):
                fail()
            pre = prefixes(address=16 if mnemonic == 'JCXZ' else 32) if mnemonic in ('JCXZ', 'JECXZ') else b''
            code = JCC.get(mnemonic, LOOP.get(mnemonic, 0xE3))
            return pre + bytes((code,)) + rel(op, len(pre) + 2, 8)
        if mnemonic in ('CALL', 'JMP'):
            if len(args) != 1:
                fail()
            op = args[0]
            if op.kind == 'imm':
                if ':' in op.value or op.qualifier == 'FAR':
                    parts = op.value.split(':')
                    if len(parts) != 2:
                        fail()
                    return bytes((0x9A if mnemonic == 'CALL' else 0xEA,)) + data(parts[1], self.bits) + data(parts[0], 16)
                if op.qualifier == 'SHORT':
                    if mnemonic == 'CALL':
                        fail()
                    return b'\xEB' + rel(op, 2, 8)
                width = op.width or self.bits
                if width not in (16, 32):
                    fail()
                pre = prefixes(width)
                return pre + bytes((0xE8 if mnemonic == 'CALL' else 0xE9,)) + rel(op, len(pre) + 1 + width // 8, width)
            width = self.bits if op.qualifier == 'FAR' else op.width or self.bits
            if width not in (16, 32):
                fail()
            field = (3 if mnemonic == 'CALL' else 5) if op.qualifier == 'FAR' else (2 if mnemonic == 'CALL' else 4)
            return rm(op, field, (0xFF,), width)
        if mnemonic in SETCC:
            if len(args) != 1:
                fail()
            return rm(args[0], 0, (0x0F, 0x90 + SETCC[mnemonic]), 8)
        if mnemonic in ('MOVSX', 'MOVZX'):
            if len(args) != 2 or args[0].kind != 'reg' or args[0].width not in (16, 32):
                fail()
            dst, src = args
            if src.width not in (8, 16) or src.width >= dst.width:
                fail()
            code = (0xBE if mnemonic == 'MOVSX' else 0xB6) + (src.width == 16)
            return rm(src, dst.code, (0x0F, code), src.width, prefix_width=dst.width)
        if mnemonic in ('BSF', 'BSR', 'LAR', 'LSL', 'LEA', 'LDS', 'LES', 'LSS', 'LFS', 'LGS', 'BOUND'):
            if len(args) != 2 or args[0].kind != 'reg' or args[0].width not in (16, 32):
                fail()
            dst, src = args
            codes = {'BSF': (0x0F, 0xBC), 'BSR': (0x0F, 0xBD), 'LAR': (0x0F, 0x02),
                     'LSL': (0x0F, 0x03), 'LEA': (0x8D,), 'LDS': (0xC5,), 'LES': (0xC4,),
                     'LSS': (0x0F, 0xB2), 'LFS': (0x0F, 0xB4), 'LGS': (0x0F, 0xB5), 'BOUND': (0x62,)}
            memory_only = mnemonic in ('LEA', 'LDS', 'LES', 'LSS', 'LFS', 'LGS', 'BOUND')
            if mnemonic in ('LAR', 'LSL'):
                if src.kind == 'reg' and src.width in (16, 32):
                    src = Op('reg', src.value, dst.width, src.code)
                elif src.kind == 'mem' and src.width in (0, 16, dst.width):
                    src = Op('mem', src.value, 0, src.code, src.segment)
            if src.kind == 'reg' and src.width != dst.width and mnemonic not in ('LAR', 'LSL'):
                fail()
            if memory_only:
                src = Op(src.kind, src.value, 0, src.code, src.segment, src.qualifier)
            return rm(src, dst.code, codes[mnemonic], dst.width, memory_only)
        if mnemonic in BIT:
            if len(args) != 2:
                fail()
            dst, src = args
            width = dst.width or self.bits
            if width not in (16, 32):
                fail()
            if src.kind == 'reg' and src.width == width:
                return rm(dst, src.code, (0x0F, 0xA3 + (BIT[mnemonic] - 4) * 8), width)
            if src.kind == 'imm':
                return rm(dst, BIT[mnemonic], (0x0F, 0xBA), width) + data(src.value, 8)
            fail()
        if mnemonic in ('SHLD', 'SHRD'):
            if len(args) != 3 or args[1].kind != 'reg' or args[1].width not in (16, 32):
                fail()
            dst, src, count = args
            if count.kind == 'reg' and count.value == 'CL':
                return rm(dst, src.code, (0x0F, 0xA5 if mnemonic == 'SHLD' else 0xAD), src.width)
            if count.kind == 'imm':
                return rm(dst, src.code, (0x0F, 0xA4 if mnemonic == 'SHLD' else 0xAC), src.width) + data(count.value, 8)
            fail()
        if mnemonic in SYSTEM0 or mnemonic in SYSTEM1:
            if len(args) != 1:
                fail()
            op = args[0]
            if mnemonic in DESCRIPTORS:
                if op.kind != 'mem' or op.width not in (0, 48):
                    fail()
                op = Op(op.kind, op.value, 0, op.code, op.segment)
            field = SYSTEM0[mnemonic] if mnemonic in SYSTEM0 else SYSTEM1[mnemonic]
            if mnemonic in ('SLDT', 'STR', 'SMSW') and op.kind == 'reg' and op.width in (16, 32):
                pw = op.width if mnemonic != 'SMSW' or op.width == 32 else 0
                return rm(op, field, (0x0F, 0x00 if mnemonic in SYSTEM0 else 0x01), op.width, prefix_width=pw)
            return rm(op, field, (0x0F, 0x00 if mnemonic in SYSTEM0 else 0x01), 16, prefix_width=0)
        if mnemonic == 'ARPL':
            if len(args) != 2 or args[1].kind != 'reg' or args[1].width != 16:
                fail()
            return rm(args[0], args[1].code, (0x63,), 16, prefix_width=0)
        if mnemonic == 'MOV' and len(args) == 2 and any(op.kind == 'special' for op in args):
            dst, src = args
            special, general = (dst, src) if dst.kind == 'special' else (src, dst)
            if general.kind != 'reg' or general.width != 32:
                fail()
            group = special.value[:2]
            code = {'CR': 0x20, 'DR': 0x21, 'TR': 0x24}[group] + (2 if dst.kind == 'special' else 0)
            return bytes((0x0F, code, 0xC0 | special.code << 3 | general.code))
        if mnemonic in ('PUSH', 'POP'):
            if len(args) != 1:
                fail()
            op = args[0]
            push = mnemonic == 'PUSH'
            if op.kind == 'reg' and op.width in (16, 32):
                return prefixes(op.width) + bytes(((0x50 if push else 0x58) + op.code,))
            if op.kind == 'seg':
                if op.value in ('FS', 'GS'):
                    return bytes((0x0F, (0xA0 if op.value == 'FS' else 0xA8) + (not push),))
                if op.value == 'CS' and not push:
                    fail()
                return bytes(((0x06 if push else 0x07) + op.code * 8,))
            if op.kind == 'mem':
                width = op.width or self.bits
                if width not in (16, 32):
                    fail()
                return rm(op, 6 if push else 0, (0xFF if push else 0x8F,), width)
            if push and op.kind == 'imm':
                width = op.width if op.width in (16, 32) else self.bits
                if short_imm(op, width):
                    return prefixes(width) + b'\x6A' + bytes((number(op.value, -(1 << (width - 1)), (1 << width) - 1) & 255,))
                return prefixes(width) + b'\x68' + data(op.value, width)
            fail()
        if mnemonic in ('RET', 'RETF', 'INT', 'AAM', 'AAD', 'ENTER'):
            if mnemonic == 'ENTER':
                if len(args) != 2 or any(a.kind != 'imm' for a in args):
                    fail()
                return b'\xC8' + data(args[0].value, 16) + data(args[1].value, 8)
            if mnemonic in ('AAM', 'AAD'):
                if len(args) > 1 or (args and args[0].kind != 'imm'):
                    fail()
                return bytes((0xD4 if mnemonic == 'AAM' else 0xD5,)) + (data(args[0].value, 8) if args else b'\x0A')
            if mnemonic == 'INT':
                if len(args) != 1 or args[0].kind != 'imm':
                    fail()
                return b'\xCD' + data(args[0].value, 8)
            if not args:
                return bytes((0xC3 if mnemonic == 'RET' else 0xCB,))
            if len(args) != 1 or args[0].kind != 'imm':
                fail()
            return bytes((0xC2 if mnemonic == 'RET' else 0xCA,)) + data(args[0].value, 16)
        if mnemonic in ('IN', 'OUT'):
            if len(args) != 2:
                fail()
            acc, port = args if mnemonic == 'IN' else reversed(args)
            if acc.kind != 'reg' or acc.value not in ('AL', 'AX', 'EAX'):
                fail()
            width = acc.width
            if port.kind == 'reg' and port.value == 'DX':
                code = 0xEC if mnemonic == 'IN' else 0xEE
                tail = b''
            elif port.kind == 'imm':
                code = 0xE4 if mnemonic == 'IN' else 0xE6
                tail = data(port.value, 8)
            else:
                fail()
            return prefixes(width) + bytes((code + (width != 8),)) + tail
        if mnemonic == 'MOV':
            if len(args) != 2:
                fail()
            dst, src = args
            if dst.kind == 'seg' or src.kind == 'seg':
                seg, other = (dst, src) if dst.kind == 'seg' else (src, dst)
                if dst.kind == 'seg' and seg.value == 'CS':
                    fail()
                if other.kind == 'reg' and other.width not in (16, 32):
                    fail()
                width = other.width if other.kind == 'reg' else 16
                return rm(other, seg.code, (0x8E if dst.kind == 'seg' else 0x8C,), width,
                          prefix_width=width if src.kind == 'seg' and other.kind == 'reg' else 0)
            if dst.kind == 'reg' and src.kind == 'imm':
                return prefixes(dst.width) + bytes(((0xB0 if dst.width == 8 else 0xB8) + dst.code,)) + data(src.value, dst.width)
            if dst.kind == 'mem' and src.kind == 'imm':
                width = width_of(dst)
                return rm(dst, 0, (0xC6 if width == 8 else 0xC7,), width) + data(src.value, width)
            if dst.kind not in ('reg', 'mem') or src.kind not in ('reg', 'mem'):
                fail()
            width = width_of(dst, src)
            acc, mem = (dst, src) if dst.kind == 'reg' else (src, dst)
            if (acc.kind == 'reg' and acc.code == 0 and mem.kind == 'mem'
                    and not re.search(r'\b(?:EAX|ECX|EDX|EBX|ESP|EBP|ESI|EDI|AX|CX|DX|BX|SP|BP|SI|DI)\b', mem.value, re.I)):
                if mem.width and mem.width != width:
                    fail()
                return prefixes(width, self.bits, mem.segment) + bytes(((0xA0 if dst.kind == 'reg' else 0xA2) + (width != 8),)) + data(mem.value, self.bits)
            if src.kind == 'reg':
                return rm(dst, src.code, (0x88 if width == 8 else 0x89,), width)
            if dst.kind == 'reg':
                return rm(src, dst.code, (0x8A if width == 8 else 0x8B,), width)
            fail()
        if mnemonic == 'XCHG':
            if len(args) != 2:
                fail()
            dst, src = args
            width = width_of(dst, src)
            if dst.kind == 'reg' and src.kind == 'reg' and width != 8 and (dst.code == 0 or src.code == 0):
                return prefixes(width) + bytes((0x90 + (src.code if dst.code == 0 else dst.code),))
            if dst.kind == 'reg' and src.kind == 'reg':
                return rm(src, dst.code, (0x86 if width == 8 else 0x87,), width)
            if src.kind == 'reg':
                return rm(dst, src.code, (0x86 if width == 8 else 0x87,), width)
            if dst.kind == 'reg':
                return rm(src, dst.code, (0x86 if width == 8 else 0x87,), width)
            fail()
        if mnemonic in ARITH or mnemonic == 'TEST':
            if len(args) != 2:
                fail()
            dst, src = args
            width = width_of(dst, src if src.kind != 'imm' else Op('imm'))
            if src.kind == 'imm':
                use_short = mnemonic != 'TEST' and width != 8 and short_imm(src, width)
                if dst.kind == 'reg' and dst.code == 0 and src.width != 8 and not use_short:
                    code = (0xA8 if width == 8 else 0xA9) if mnemonic == 'TEST' else ARITH[mnemonic] * 8 + (4 if width == 8 else 5)
                    return prefixes(width) + bytes((code,)) + data(src.value, width)
                if mnemonic == 'TEST':
                    return rm(dst, 0, (0xF6 if width == 8 else 0xF7,), width) + data(src.value, width)
                short = use_short
                code = 0x80 if width == 8 else 0x83 if short else 0x81
                tail = bytes((number(src.value, -(1 << (width - 1)), (1 << width) - 1) & 255,)) if short else data(src.value, width)
                return rm(dst, ARITH[mnemonic], (code,), width) + tail
            if mnemonic == 'TEST':
                if src.kind == 'reg':
                    return rm(dst, src.code, (0x84 if width == 8 else 0x85,), width)
                if dst.kind == 'reg':
                    return rm(src, dst.code, (0x84 if width == 8 else 0x85,), width)
                fail()
            if src.kind == 'reg':
                return rm(dst, src.code, (ARITH[mnemonic] * 8 + (0 if width == 8 else 1),), width)
            if dst.kind == 'reg':
                return rm(src, dst.code, (ARITH[mnemonic] * 8 + (2 if width == 8 else 3),), width)
            fail()
        if mnemonic in ('INC', 'DEC'):
            if len(args) != 1:
                fail()
            op = args[0]
            width = width_of(op)
            field = int(mnemonic == 'DEC')
            if op.kind == 'reg' and width != 8:
                return prefixes(width) + bytes((0x40 + field * 8 + op.code,))
            return rm(op, field, (0xFE if width == 8 else 0xFF,), width)
        if mnemonic == 'IMUL' and len(args) in (2, 3):
            dst = args[0]
            if dst.kind != 'reg' or dst.width not in (16, 32):
                fail()
            if len(args) == 2 and args[1].kind != 'imm':
                return rm(args[1], dst.code, (0x0F, 0xAF), dst.width)
            src = dst if len(args) == 2 else args[1]
            imm = args[-1]
            if imm.kind != 'imm':
                fail()
            short = short_imm(imm, dst.width)
            tail = bytes((number(imm.value, -(1 << (dst.width - 1)), (1 << dst.width) - 1) & 255,)) if short else data(imm.value, dst.width)
            return rm(src, dst.code, (0x6B if short else 0x69,), dst.width) + tail
        if mnemonic in GROUP3:
            if len(args) != 1:
                fail()
            width = width_of(args[0])
            return rm(args[0], GROUP3[mnemonic], (0xF6 if width == 8 else 0xF7,), width)
        if mnemonic in SHIFT:
            if len(args) != 2:
                fail()
            dst, count = args
            width = width_of(dst)
            if count.kind == 'reg' and count.value == 'CL':
                return rm(dst, SHIFT[mnemonic], (0xD2 if width == 8 else 0xD3,), width)
            if count.kind == 'imm':
                if constant(count.value) and eval_expr(count.value, {}, pc, wrap=False) == 1:
                    return rm(dst, SHIFT[mnemonic], (0xD0 if width == 8 else 0xD1,), width)
                return rm(dst, SHIFT[mnemonic], (0xC0 if width == 8 else 0xC1,), width) + data(count.value, 8)
            fail()
        raise AsmError(f'unknown instruction: {mnemonic}')


SPEC = Intel80386()


def assemble(source: str, source_name: str = 'source', base_dir: str = '', bits: int = 32, *, fpu=None):
    from engine import assemble as engine_assemble
    return engine_assemble(source, Intel80386(bits), source_name, base_dir, fpu=fpu)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
