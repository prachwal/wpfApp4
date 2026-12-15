#!/usr/bin/env python3
"""Documented Intel 8086 instructions, in 16-bit Intel syntax."""
from __future__ import annotations

from dataclasses import dataclass
import re
import sys

from engine import AsmError, CpuSpec, eval_expr, run_cli, tokenize

REG8 = {r: i for i, r in enumerate(('AL', 'CL', 'DL', 'BL', 'AH', 'CH', 'DH', 'BH'))}
REG16 = {r: i for i, r in enumerate(('AX', 'CX', 'DX', 'BX', 'SP', 'BP', 'SI', 'DI'))}
SEG = {r: i for i, r in enumerate(('ES', 'CS', 'SS', 'DS'))}
SEG_PREFIX = {'ES': 0x26, 'CS': 0x2E, 'SS': 0x36, 'DS': 0x3E}
EA = {('BX', 'SI'): 0, ('BX', 'DI'): 1, ('BP', 'SI'): 2, ('BP', 'DI'): 3,
      ('SI',): 4, ('DI',): 5, ('BP',): 6, ('BX',): 7}
ARITH = {name: i for i, name in enumerate(('ADD', 'OR', 'ADC', 'SBB', 'AND', 'SUB', 'XOR', 'CMP'))}
GROUP3 = {'NOT': 2, 'NEG': 3, 'MUL': 4, 'IMUL': 5, 'DIV': 6, 'IDIV': 7}
SHIFT = {'ROL': 0, 'ROR': 1, 'RCL': 2, 'RCR': 3, 'SHL': 4, 'SAL': 4, 'SHR': 5, 'SAR': 7}
JCC = {}
for i, names in enumerate(('JO', 'JNO', 'JB JC JNAE', 'JAE JNB JNC', 'JE JZ',
                           'JNE JNZ', 'JBE JNA', 'JA JNBE', 'JS', 'JNS',
                           'JP JPE', 'JNP JPO', 'JL JNGE', 'JGE JNL',
                           'JLE JNG', 'JG JNLE')):
    for name in names.split():
        JCC[name] = 0x70 + i
LOOP = {'LOOPNE': 0xE0, 'LOOPNZ': 0xE0, 'LOOPE': 0xE1, 'LOOPZ': 0xE1,
        'LOOP': 0xE2, 'JCXZ': 0xE3}
FIXED = {
    'NOP': 0x90, 'CBW': 0x98, 'CWD': 0x99, 'WAIT': 0x9B, 'PUSHF': 0x9C,
    'POPF': 0x9D, 'SAHF': 0x9E, 'LAHF': 0x9F, 'MOVSB': 0xA4, 'MOVSW': 0xA5,
    'CMPSB': 0xA6, 'CMPSW': 0xA7, 'STOSB': 0xAA, 'STOSW': 0xAB,
    'LODSB': 0xAC, 'LODSW': 0xAD, 'SCASB': 0xAE, 'SCASW': 0xAF,
    'XLAT': 0xD7, 'XLATB': 0xD7, 'AAA': 0x37, 'AAS': 0x3F, 'DAA': 0x27,
    'DAS': 0x2F, 'INT3': 0xCC, 'INTO': 0xCE, 'IRET': 0xCF, 'HLT': 0xF4,
    'CMC': 0xF5, 'CLC': 0xF8, 'STC': 0xF9, 'CLI': 0xFA, 'STI': 0xFB,
    'CLD': 0xFC, 'STD': 0xFD,
}
PREFIX = {'LOCK': 0xF0, 'REP': 0xF3, 'REPE': 0xF3, 'REPZ': 0xF3,
          'REPNE': 0xF2, 'REPNZ': 0xF2}


@dataclass
class Operand:
    kind: str
    value: str = ''
    width: int = 0
    code: int = 0
    segment: str = ''


def parse_operand(text: str) -> Operand:
    text = text.strip()
    width = 0
    match = re.match(r'^(BYTE|WORD|DWORD|FAR|NEAR|SHORT)\s+(?:PTR\s+)?', text, re.I)
    if match:
        width = {'BYTE': 8, 'WORD': 16, 'DWORD': 32, 'FAR': 32, 'NEAR': 16, 'SHORT': 8}[match[1].upper()]
        text = text[match.end():].strip()
    upper = text.upper()
    for table, bits in ((REG8, 8), (REG16, 16), (SEG, 16)):
        if upper in table:
            if width and width != bits:
                raise AsmError('register size mismatch')
            kind = 'seg' if table is SEG else 'reg'
            return Operand(kind, upper, bits, table[upper])
    segment = ''
    match = re.match(r'^(ES|CS|SS|DS)\s*:\s*', text, re.I)
    if match:
        segment = match[1].upper()
        text = text[match.end():].strip()
    if text.startswith('[') and text.endswith(']'):
        inner = text[1:-1].strip()
        match = re.match(r'^(ES|CS|SS|DS)\s*:\s*', inner, re.I)
        if match:
            if segment:
                raise AsmError('duplicate segment override')
            segment = match[1].upper()
            inner = inner[match.end():].strip()
        if not inner:
            raise AsmError('empty memory operand')
        return Operand('mem', inner, width, segment=segment)
    if segment:
        raise AsmError('segment override requires memory operand')
    return Operand('imm', text, width)


def operands(text: str) -> list[Operand]:
    if not text.strip():
        return []
    parts = [part.strip() for part in text.split(',')]
    if not all(parts):
        raise AsmError('empty operand')
    return [parse_operand(part) for part in parts]


class Intel8086(CpuSpec):
    name = 'Intel 8086'
    word_endian = 'little'
    x87_level = 8087
    known_words = (set(FIXED) | set(ARITH) | set(GROUP3) | set(SHIFT) | set(JCC) |
                   set(LOOP) | set(PREFIX) | {'MOV', 'XCHG', 'LEA', 'LDS', 'LES',
                   'PUSH', 'POP', 'INC', 'DEC', 'TEST', 'CALL', 'JMP', 'RET', 'RETF',
                   'INT', 'IN', 'OUT', 'AAM', 'AAD'})

    def size(self, mnemonic, operand, symbols, pc):
        return len(self.encode(mnemonic, operand, symbols, pc, False))

    def emit(self, mnemonic, operand, symbols, pc, size_hint):
        return self.encode(mnemonic, operand, symbols, pc, True)

    def encode(self, mnemonic, operand, symbols, pc, strict):
        def fail():
            raise AsmError(f'invalid operands for {mnemonic}: {operand}')

        def number(expr, lo, hi):
            if not expr.strip():
                raise AsmError('missing expression')
            n = eval_expr(expr, symbols, pc, wrap=False) if strict else 0
            if strict and not lo <= n <= hi:
                raise AsmError(f'value out of range {lo}..{hi}: {n}')
            return n

        def data(expr, width):
            n = number(expr, -(1 << (width - 1)), (1 << width) - 1)
            return (n & ((1 << width) - 1)).to_bytes(width // 8, 'little')

        def modrm(field, op, width=0):
            if width and op.width and op.width != width:
                fail()
            if op.kind == 'reg':
                return bytes((0xC0 | (field << 3) | op.code,))
            if op.kind != 'mem':
                fail()
            # Only BX/BP/SI/DI and the four legal pairs can form an 8086 EA.
            terms = re.split(r'([+-])', op.value.replace(' ', ''))
            regs, expr = [], ''
            for i in range(0, len(terms), 2):
                sign = '+' if i == 0 else terms[i - 1]
                term = terms[i]
                if i == 0 and not term:
                    continue
                if not term:
                    fail()
                if term.upper() in ('BX', 'BP', 'SI', 'DI'):
                    if sign == '-':
                        fail()
                    regs.append(term.upper())
                else:
                    expr += (sign if expr or sign == '-' else '') + term
            prefix = bytes((SEG_PREFIX[op.segment],)) if op.segment else b''
            if not regs:
                return prefix + bytes(((field << 3) | 6,)) + data(expr, 16)
            key = tuple(sorted(regs, key=('BX', 'BP', 'SI', 'DI').index))
            if key not in EA:
                fail()
            rm = EA[key]
            constant = True
            if expr:
                constant = all(not re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', t)
                               for t in tokenize(expr))
            if not expr:
                disp = 0
            elif constant:
                disp = eval_expr(expr, {}, pc, wrap=False)
            else:
                disp = number(expr, -32768, 65535) if strict else 0
            if constant and 0xFF80 <= disp <= 0xFFFF:
                disp -= 0x10000
            if constant and disp == 0 and rm != 6:
                mode, extra = 0, b''
            elif constant and -128 <= disp <= 127:
                mode, extra = 1, bytes((disp & 255,))
            else:
                mode, extra = 2, data(expr, 16)
            return prefix + bytes(((mode << 6) | (field << 3) | rm,)) + extra

        def width_of(*ops):
            widths = {op.width for op in ops if op.width}
            if len(widths) != 1 or not widths <= {8, 16}:
                fail()
            return widths.pop()

        def rm(op):
            return op.kind in ('reg', 'mem')

        def absolute(op):
            return op.kind == 'mem' and not re.search(r'\b(?:BX|BP|SI|DI)\b', op.value, re.I)

        def short_immediate(op):
            # Use 83 /n only when sign extension preserves the 16-bit value.
            if op.width == 16:
                return False
            if op.width == 8:
                if strict:
                    n = number(op.value, -32768, 65535)
                    if not (-128 <= n <= 127 or 65408 <= n <= 65535):
                        fail()
                return True
            tokens = tokenize(op.value)
            if any(re.fullmatch(r'[A-Za-z_][A-Za-z0-9_]*', t) for t in tokens):
                return False
            n = eval_expr(op.value, {}, pc, wrap=False)
            return -128 <= n <= 127 or 65408 <= n <= 65535

        def relative(op, bits):
            if op.kind != 'imm':
                fail()
            if not strict:
                return bytes(bits // 8)
            target = number(op.value, 0, 65535)
            delta = ((target - (pc + 1 + bits // 8) + 32768) & 65535) - 32768
            if bits == 8 and not -128 <= delta <= 127:
                raise AsmError(f'short branch out of range: {delta}')
            return (delta & ((1 << bits) - 1)).to_bytes(bits // 8, 'little')

        if mnemonic in PREFIX:
            parts = operand.strip().split(None, 1)
            if not parts:
                fail()
            return bytes((PREFIX[mnemonic],)) + self.encode(parts[0].upper(), parts[1] if len(parts) > 1 else '',
                                                           symbols, pc + 1, strict)
        if mnemonic in FIXED:
            if operand.strip():
                fail()
            return bytes((FIXED[mnemonic],))
        if mnemonic in ('CALL', 'JMP'):
            far = re.fullmatch(r'\s*(?:FAR\s+(?:PTR\s+)?)?([^:]+):([^:]+)\s*', operand, re.I)
            if far and '[' not in operand:
                return bytes((0x9A if mnemonic == 'CALL' else 0xEA,)) + data(far[2], 16) + data(far[1], 16)
        args = operands(operand)
        if mnemonic in JCC or mnemonic in LOOP:
            if len(args) != 1 or args[0].width not in (0, 8):
                fail()
            return bytes(((JCC | LOOP)[mnemonic],)) + relative(args[0], 8)
        if mnemonic in ('CALL', 'JMP') and len(args) == 1:
            op = args[0]
            if op.kind == 'imm':
                if op.width == 8 and mnemonic == 'JMP':
                    return b'\xEB' + relative(op, 8)
                if op.width not in (0, 16):
                    fail()
                return bytes((0xE8 if mnemonic == 'CALL' else 0xE9,)) + relative(op, 16)
            if op.kind in ('reg', 'mem') and op.width in (0, 16, 32):
                if op.kind == 'reg' and op.width != 16:
                    fail()
                field = (2 if mnemonic == 'CALL' else 4) + (1 if op.width == 32 else 0)
                encoded = modrm(field, op, 0 if op.width == 32 else 16)
                return insert_opcode(encoded, 0xFF, op.segment)
            fail()
        if mnemonic in ('RET', 'RETF') and len(args) <= 1:
            if args and args[0].kind != 'imm':
                fail()
            opcode = 0xC3 if mnemonic == 'RET' else 0xCB
            return bytes((opcode - 1,)) + data(args[0].value, 16) if args else bytes((opcode,))
        if mnemonic in ('AAM', 'AAD') and len(args) <= 1:
            if args and args[0].kind != 'imm':
                fail()
            return bytes((0xD4 if mnemonic == 'AAM' else 0xD5,)) + (data(args[0].value, 8) if args else b'\x0A')
        if mnemonic == 'INT' and len(args) == 1 and args[0].kind == 'imm':
            return b'\xCD' + data(args[0].value, 8)
        if mnemonic in ('PUSH', 'POP', 'INC', 'DEC') and len(args) == 1:
            op = args[0]
            if mnemonic in ('PUSH', 'POP'):
                if op.kind == 'seg':
                    if mnemonic == 'POP' and op.value == 'CS':
                        fail()
                    return bytes(((0x06 if mnemonic == 'PUSH' else 0x07) + 8 * op.code,))
                if op.kind == 'reg' and op.width == 16:
                    return bytes(((0x50 if mnemonic == 'PUSH' else 0x58) + op.code,))
                if op.kind == 'mem' and op.width in (0, 16):
                    encoded = modrm(6 if mnemonic == 'PUSH' else 0, op, 16)
                    return insert_opcode(encoded, 0xFF if mnemonic == 'PUSH' else 0x8F, op.segment)
                fail()
            if op.kind == 'reg' and op.width == 16:
                return bytes(((0x40 if mnemonic == 'INC' else 0x48) + op.code,))
            if rm(op):
                width = width_of(op)
                encoded = modrm(0 if mnemonic == 'INC' else 1, op, width)
                return insert_opcode(encoded, 0xFE + (width == 16), op.segment)
            fail()
        if mnemonic in GROUP3 or mnemonic in SHIFT:
            if mnemonic in GROUP3 and len(args) == 1:
                op = args[0]
                width = width_of(op)
                encoded = modrm(GROUP3[mnemonic], op, width)
                return insert_opcode(encoded, 0xF6 + (width == 16), op.segment)
            if mnemonic in SHIFT and len(args) == 2:
                op, count = args
                width = width_of(op)
                if count.kind == 'reg' and count.value == 'CL':
                    opcode = 0xD2
                elif count.kind == 'imm' and (not strict or number(count.value, 1, 1) == 1):
                    opcode = 0xD0
                else:
                    fail()
                return insert_opcode(modrm(SHIFT[mnemonic], op, width), opcode + (width == 16), op.segment)
            fail()
        if mnemonic in ('IN', 'OUT') and len(args) == 2:
            acc, port = args if mnemonic == 'IN' else args[::-1]
            if acc.kind != 'reg' or acc.value not in ('AL', 'AX'):
                fail()
            w = acc.width == 16
            if port.kind == 'reg' and port.value == 'DX':
                return bytes(((0xEC if mnemonic == 'IN' else 0xEE) + w,))
            if port.kind == 'imm':
                return bytes(((0xE4 if mnemonic == 'IN' else 0xE6) + w,)) + data(port.value, 8)
            fail()
        if len(args) == 2:
            dst, src = args
            if mnemonic in ('LEA', 'LDS', 'LES'):
                if dst.kind != 'reg' or dst.width != 16 or src.kind != 'mem':
                    fail()
                return insert_opcode(modrm(dst.code, src), {'LEA': 0x8D, 'LDS': 0xC5, 'LES': 0xC4}[mnemonic], src.segment)
            if mnemonic == 'MOV':
                if dst.kind == 'seg' and rm(src) and dst.value != 'CS':
                    return insert_opcode(modrm(dst.code, src, 16), 0x8E, src.segment)
                if src.kind == 'seg' and rm(dst):
                    return insert_opcode(modrm(src.code, dst, 16), 0x8C, dst.segment)
                if dst.kind == 'reg' and src.kind == 'imm':
                    return bytes(((0xB0 if dst.width == 8 else 0xB8) + dst.code,)) + data(src.value, dst.width)
                if dst.kind == 'reg' and dst.code == 0 and absolute(src):
                    if src.width and src.width != dst.width:
                        fail()
                    prefix = bytes((SEG_PREFIX[src.segment],)) if src.segment else b''
                    return prefix + bytes((0xA0 + (dst.width == 16),)) + data(src.value, 16)
                if absolute(dst) and src.kind == 'reg' and src.code == 0:
                    if dst.width and dst.width != src.width:
                        fail()
                    prefix = bytes((SEG_PREFIX[dst.segment],)) if dst.segment else b''
                    return prefix + bytes((0xA2 + (src.width == 16),)) + data(dst.value, 16)
                if rm(dst) and src.kind == 'imm':
                    width = width_of(dst)
                    return insert_opcode(modrm(0, dst, width), 0xC6 + (width == 16), dst.segment) + data(src.value, width)
                if rm(dst) and src.kind == 'reg':
                    width = width_of(dst, src)
                    return insert_opcode(modrm(src.code, dst, width), 0x88 + (width == 16), dst.segment)
                if dst.kind == 'reg' and src.kind == 'mem':
                    width = width_of(dst, src)
                    return insert_opcode(modrm(dst.code, src, width), 0x8A + (width == 16), src.segment)
                fail()
            if mnemonic == 'XCHG':
                if dst.kind == 'reg' and src.kind == 'reg' and dst.width == src.width == 16 and (dst.code == 0 or src.code == 0):
                    return bytes((0x90 + (src.code if dst.code == 0 else dst.code),))
                if dst.kind == 'reg' and rm(src):
                    dst, src = src, dst
                if rm(dst) and src.kind == 'reg':
                    width = width_of(dst, src)
                    return insert_opcode(modrm(src.code, dst, width), 0x86 + (width == 16), dst.segment)
                fail()
            if mnemonic in ARITH or mnemonic == 'TEST':
                if not rm(dst):
                    fail()
                width = width_of(dst, src) if src.kind != 'imm' else width_of(dst)
                w = width == 16
                if mnemonic == 'TEST':
                    if src.kind == 'imm':
                        if dst.kind == 'reg' and dst.code == 0:
                            return bytes((0xA8 + w,)) + data(src.value, width)
                        return insert_opcode(modrm(0, dst, width), 0xF6 + w, dst.segment) + data(src.value, width)
                    if src.kind == 'reg':
                        return insert_opcode(modrm(src.code, dst, width), 0x84 + w, dst.segment)
                    if dst.kind == 'reg' and src.kind == 'mem':
                        return insert_opcode(modrm(dst.code, src, width), 0x84 + w, src.segment)
                    fail()
                base = ARITH[mnemonic]
                if src.kind == 'imm':
                    if w and short_immediate(src):
                        value = number(src.value, -32768, 65535)
                        return insert_opcode(modrm(base, dst, width), 0x83, dst.segment) + bytes((value & 255,))
                    if dst.kind == 'reg' and dst.code == 0:
                        return bytes((base * 8 + 4 + w,)) + data(src.value, width)
                    return insert_opcode(modrm(base, dst, width), 0x80 + w, dst.segment) + data(src.value, width)
                if src.kind == 'reg':
                    return insert_opcode(modrm(src.code, dst, width), base * 8 + w, dst.segment)
                if dst.kind == 'reg' and src.kind == 'mem':
                    return insert_opcode(modrm(dst.code, src, width), base * 8 + 2 + w, src.segment)
                fail()
        fail()


def insert_opcode(encoded: bytes, opcode: int, segment: str) -> bytes:
    """Insert the opcode after any segment override preceding a ModR/M byte."""
    return encoded[:1] + bytes((opcode,)) + encoded[1:] if segment else bytes((opcode,)) + encoded


SPEC = Intel8086()


def assemble(source: str, source_name: str = 'source', base_dir: str = '', *, fpu=None):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir, fpu=fpu)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
