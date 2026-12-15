#!/usr/bin/env python3
"""Motorola MC68000 assembler. Absolute operands default to .L; use .W to force short.

PC-relative operands and branches name target addresses. Branches default to
word displacement; .S selects byte displacement. Later 68k extensions are rejected.
"""
import re
import sys

from engine import AsmError, CpuSpec, eval_expr, run_cli

FIXED = {'NOP': 0x4E71, 'RESET': 0x4E70, 'RTE': 0x4E73, 'RTS': 0x4E75,
         'TRAPV': 0x4E76, 'RTR': 0x4E77, 'ILLEGAL': 0x4AFC}
COND = dict(zip(('T F HI LS CC CS NE EQ VC VS PL MI GE LT GT LE').split(), range(16)))
COND.update(HS=4, LO=5)
SIZE = {'B': 0, 'W': 1, 'L': 2}
DATA = {'dn', 'ind', 'post', 'pre', 'disp', 'index', 'abs', 'pc', 'pcindex', 'imm'}
ALL = DATA | {'an'}
ALTER = {'dn', 'ind', 'post', 'pre', 'disp', 'index', 'abs'}
MEMALTER = ALTER - {'dn'}
CONTROL = {'ind', 'disp', 'index', 'abs', 'pc', 'pcindex'}


def operands(text):
    if not text:
        return []
    parts, start, depth = [], 0, 0
    for i, ch in enumerate(text):
        if ch == '(':
            depth += 1
        elif ch == ')':
            depth -= 1
            if depth < 0:
                raise AsmError('unbalanced parentheses')
        elif ch == ',' and depth == 0:
            parts.append(text[start:i].strip())
            start = i + 1
    if depth:
        raise AsmError('unbalanced parentheses')
    parts.append(text[start:].strip())
    if not all(parts):
        raise AsmError('empty operand')
    return parts


def word(value):
    return (value & 0xFFFF).to_bytes(2, 'big')


def number(expr, symbols, pc, strict):
    try:
        return eval_expr(expr, symbols, pc, wrap=False)
    except AsmError as ex:
        if not strict and str(ex).startswith('unknown symbol:'):
            return 0
        raise


def checked(value, bits, strict, signed=False):
    low = -(1 << (bits - 1))
    high = (1 << (bits - (1 if signed else 0))) - 1
    if strict and not low <= value <= high:
        raise AsmError(f'value {value} does not fit in {bits} bits')
    return value & ((1 << bits) - 1)


def ea(text, size, symbols, pc, extension_pc, strict, allowed):
    raw = text.strip()
    upper = raw.upper().replace(' ', '')
    reg = re.fullmatch(r'([DA])([0-7])', upper)
    ext = b''
    if reg:
        kind = 'dn' if reg[1] == 'D' else 'an'
        code = (0 if kind == 'dn' else 8) | int(reg[2])
    elif re.fullmatch(r'\(A[0-7]\)', upper):
        kind, code = 'ind', 0x10 | int(upper[2])
    elif re.fullmatch(r'\(A[0-7]\)\+', upper):
        kind, code = 'post', 0x18 | int(upper[2])
    elif re.fullmatch(r'-\(A[0-7]\)', upper):
        kind, code = 'pre', 0x20 | int(upper[3])
    elif raw.startswith('#'):
        kind, code = 'imm', 0x3C
        original = number(raw[1:], symbols, pc, strict)
        value = checked(original, size * 8, strict)
        ext = value.to_bytes(4, 'big') if size == 4 else word(original if size == 1 else value)
    else:
        match = re.fullmatch(r'(.*?)\(([^()]*)\)', raw)
        if match:
            prefix, inside = match.groups()
            fields = [s.strip() for s in inside.split(',')]
            if not prefix and len(fields) >= 2 and not re.fullmatch(r'[Aa][0-7]|[Pp][Cc]', fields[0]):
                prefix = fields.pop(0)
            if len(fields) not in (1, 2) or not re.fullmatch(r'A[0-7]|PC', fields[0], re.I):
                raise AsmError(f'invalid indexed operand: {raw}')
            base = fields[0].upper()
            disp = number(prefix or '0', symbols, pc, strict)
            if base == 'PC':
                disp -= extension_pc
            if len(fields) == 1:
                kind = 'pc' if base == 'PC' else 'disp'
                code = 0x3A if base == 'PC' else 0x28 | int(base[1])
                if not strict and base == 'PC':
                    disp = 0
                ext = word(checked(disp, 16, strict, True))
            else:
                index = re.fullmatch(r'([DA])([0-7])(?:\.([WL]))?', fields[1], re.I)
                if not index:
                    raise AsmError('expected unscaled Dn.W/L or An.W/L index')
                kind = 'pcindex' if base == 'PC' else 'index'
                code = 0x3B if base == 'PC' else 0x30 | int(base[1])
                if not strict and base == 'PC':
                    disp = 0
                value = checked(disp, 8, strict, True)
                ext = word(((index[1].upper() == 'A') << 15) | (int(index[2]) << 12) |
                           ((index[3] or 'W').upper() == 'L') << 11 | value)
        else:
            match = re.fullmatch(r'(.+?)\.([wWlL])', raw)
            expr, width = (match[1], match[2].upper()) if match else (raw, 'L')
            value = number(expr, symbols, pc, strict)
            kind, code = 'abs', 0x38 if width == 'W' else 0x39
            if width == 'W':
                if strict and not (-32768 <= value <= 32767 or 0xFFFF8000 <= value <= 0xFFFFFFFF):
                    raise AsmError('short absolute address must fit a sign-extended word')
                ext = word(value)
            else:
                ext = (value & 0xFFFFFFFF).to_bytes(4, 'big')
                if strict and not -(1 << 31) <= value <= 0xFFFFFFFF:
                    raise AsmError('absolute address out of range')
    if kind not in allowed or (size == 1 and kind == 'an'):
        raise AsmError(f'invalid effective address: {raw}')
    return code, ext


BASES = set(FIXED) | {'MOVE', 'MOVEA', 'MOVEQ', 'MOVEM', 'MOVEP', 'LEA', 'PEA',
    'JMP', 'JSR', 'LINK', 'UNLK', 'TRAP', 'STOP', 'SWAP', 'EXT', 'EXG',
    'ADD', 'SUB', 'CMP', 'ADDA', 'SUBA', 'CMPA', 'ADDI', 'SUBI', 'CMPI',
    'AND', 'OR', 'EOR', 'ANDI', 'ORI', 'EORI', 'ADDQ', 'SUBQ', 'ADDX', 'SUBX',
    'ABCD', 'SBCD', 'NBCD', 'CMPM', 'MULU', 'MULS', 'DIVU', 'DIVS', 'CHK',
    'CLR', 'NEG', 'NEGX', 'NOT', 'TST', 'TAS', 'BTST', 'BCHG', 'BCLR', 'BSET',
    'ASR', 'ASL', 'LSR', 'LSL', 'ROXR', 'ROXL', 'ROR', 'ROL', 'MOVEUSP',
    'ANDI', 'ORI', 'EORI'} | {'B' + c for c in COND if c != 'F'} | {
    'DB' + c for c in COND} | {'S' + c for c in COND} | {'DBRA', 'BRA', 'BSR'}


class M68000(CpuSpec):
    name = 'Motorola MC68000'
    expression_wrap = False
    known_words = BASES | {m + '.' + s for m in BASES for s in ('B', 'W', 'L', 'S')}

    def size(self, mnemonic, operand, symbols, pc):
        return len(self.encode(mnemonic, operand, symbols, pc, False))

    def emit(self, mnemonic, operand, symbols, pc, size_hint):
        return self.encode(mnemonic, operand, symbols, pc, True)

    def encode(self, mnemonic, operand, symbols, pc, strict):
        name, _, suffix = mnemonic.partition('.')
        args = operands(operand)
        size = {'B': 1, 'W': 2, 'L': 4}.get(suffix, 2)

        def count(n):
            if len(args) != n:
                raise AsmError(f'{name} expects {n} operands')

        def sizes(allowed, default=None):
            if suffix and suffix not in allowed:
                raise AsmError(f'invalid size for {name}')
            if default and not suffix:
                return default
            return size

        def val(s):
            if not s.startswith('#'):
                raise AsmError('expected immediate operand')
            return number(s[1:], symbols, pc, strict)

        def reg(s, kind=None):
            m = re.fullmatch(r'([DA])([0-7])', s.strip(), re.I)
            if not m or (kind and m[1].upper() != kind):
                raise AsmError('invalid register')
            return int(m[2]) + (8 if m[1].upper() == 'A' else 0)

        def effective(s, allowed, offset=2, width=None):
            return ea(s, width or size, symbols, pc, pc + offset, strict, allowed)

        def single(code, allowed, width=None):
            count(1)
            e, x = effective(args[0], allowed, width=width)
            return word(code | e) + x

        if name in FIXED:
            sizes('')
            count(0)
            return word(FIXED[name])
        if name in ('TRAP', 'STOP', 'LINK', 'UNLK', 'SWAP', 'EXT', 'EXG', 'MOVEUSP'):
            if name == 'TRAP':
                sizes('')
                count(1)
                n = val(args[0])
                if strict and not 0 <= n <= 15:
                    raise AsmError('trap vector out of range')
                return word(0x4E40 | (n & 15))
            if name == 'STOP':
                sizes('')
                count(1)
                return word(0x4E72) + word(checked(val(args[0]), 16, strict))
            if name == 'LINK':
                sizes('W')
                count(2)
                return word(0x4E50 | (reg(args[0], 'A') & 7)) + word(checked(val(args[1]), 16, strict, True))
            if name == 'UNLK':
                sizes('')
                count(1)
                return word(0x4E58 | (reg(args[0], 'A') & 7))
            if name == 'SWAP':
                sizes('W')
                count(1)
                return word(0x4840 | reg(args[0], 'D'))
            if name == 'EXT':
                size = sizes('WL')
                count(1)
                return word((0x4880 if size == 2 else 0x48C0) | reg(args[0], 'D'))
            if name == 'EXG':
                sizes('L')
                count(2)
                a, b = map(reg, args)
                if a < 8 and b < 8:
                    return word(0xC140 | a << 9 | b)
                if a >= 8 and b >= 8:
                    return word(0xC148 | (a & 7) << 9 | (b & 7))
                if a >= 8:
                    a, b = b, a
                return word(0xC188 | a << 9 | (b & 7))
            raise AsmError('use MOVE with USP operand')

        if name in {'B' + c for c in COND if c not in ('T', 'F')} | {'BRA', 'BSR'}:
            count(1)
            if suffix not in ('', 'S', 'B', 'W'):
                raise AsmError('68000 branches support .S or .W')
            cond = 1 if name == 'BSR' else 0 if name == 'BRA' else COND[name[1:]]
            target = number(args[0], symbols, pc, strict)
            delta = target - (pc + 2)
            if suffix in ('S', 'B'):
                if strict and (not -128 <= delta <= 127 or delta == 0):
                    raise AsmError('short branch displacement out of range or zero')
                return word(0x6000 | cond << 8 | (delta & 255))
            return word(0x6000 | cond << 8) + word(checked(delta, 16, strict, True))
        if name in {'DB' + c for c in COND} | {'DBRA'}:
            sizes('W')
            count(2)
            cond = 1 if name == 'DBRA' else COND[name[2:]]
            delta = number(args[1], symbols, pc, strict) - (pc + 2)
            return word(0x50C8 | cond << 8 | reg(args[0], 'D')) + word(checked(delta, 16, strict, True))
        if name.startswith('S') and name[1:] in COND:
            sizes('B')
            return single(0x50C0 | COND[name[1:]] << 8, ALTER, 1)
        if name in ('JMP', 'JSR', 'PEA', 'LEA'):
            sizes('L' if name in ('PEA', 'LEA') else '')
            if name == 'LEA':
                count(2)
                e, x = effective(args[0], CONTROL)
                return word(0x41C0 | (reg(args[1], 'A') & 7) << 9 | e) + x
            return single({'JMP': 0x4EC0, 'JSR': 0x4E80, 'PEA': 0x4840}[name], CONTROL)

        if name == 'MOVEM':
            sizes('WL')
            count(2)
            def mask(text):
                result = 0
                for part in text.upper().split('/'):
                    match = re.fullmatch(r'([DA])([0-7])(?:-([DA])([0-7]))?', part.strip())
                    if not match:
                        raise AsmError('invalid register list')
                    first = int(match[2]) + (8 if match[1] == 'A' else 0)
                    last = int(match[4]) + (8 if match[3] == 'A' else 0) if match[3] else first
                    for i in range(min(first, last), max(first, last) + 1):
                        result |= 1 << i
                return result
            try:
                bits = mask(args[0])
                load, address = False, args[1]
            except AsmError:
                bits = mask(args[1])
                load, address = True, args[0]
            allowed = (CONTROL | {'post'}) if load else (MEMALTER - {'post'})
            e, x = effective(address, allowed, 4)
            if not load and e >> 3 == 4:
                bits = int(f'{bits:016b}'[::-1], 2)
            return word((0x4C80 if load else 0x4880) | (size == 4) << 6 | e) + word(bits) + x
        if name == 'MOVEP':
            sizes('WL')
            count(2)
            if re.fullmatch(r'D[0-7]', args[0], re.I):
                data, address, store = args[0], args[1], True
            else:
                data, address, store = args[1], args[0], False
            e, x = effective(address, {'disp'})
            return word(0x0108 | reg(data, 'D') << 9 | int(store) << 7 |
                        (size == 4) << 6 | (e & 7)) + x
        if name in ('MOVE', 'MOVEA'):
            sizes('BWL')
            count(2)
            a, b = args
            if a.upper() in ('SR', 'CCR') or b.upper() in ('SR', 'CCR', 'USP') or a.upper() == 'USP':
                if a.upper() == 'USP' or b.upper() == 'USP':
                    sizes('L')
                    to_usp = b.upper() == 'USP'
                    return word((0x4E60 if to_usp else 0x4E68) | (reg(a if to_usp else b, 'A') & 7))
                if a.upper() == 'CCR':
                    raise AsmError('MOVE from CCR requires a later CPU')
                if a.upper() == 'SR':
                    e, x = effective(b, ALTER, width=2)
                    return word(0x40C0 | e) + x
                e, x = effective(a, DATA, width=2)
                return word((0x44C0 if b.upper() == 'CCR' else 0x46C0) | e) + x
            e, x = effective(a, ALL)
            dest, y = effective(b, {'an'} if name == 'MOVEA' else ALTER | {'an'}, 2 + len(x))
            return word(({1: 0x1000, 2: 0x3000, 4: 0x2000}[size]) |
                        (dest & 7) << 9 | (dest >> 3) << 6 | e) + x + y
        if name == 'MOVEQ':
            sizes('L')
            count(2)
            return word(0x7000 | reg(args[1], 'D') << 9 | checked(val(args[0]), 8, strict, True))

        if name in ('CLR', 'NEG', 'NEGX', 'NOT', 'TST', 'TAS', 'NBCD'):
            sizes('B' if name in ('TAS', 'NBCD') else 'BWL')
            base = {'CLR': 0x4200, 'NEG': 0x4400, 'NEGX': 0x4000, 'NOT': 0x4600,
                    'TST': 0x4A00, 'TAS': 0x4AC0, 'NBCD': 0x4800}[name]
            return single(base | (SIZE[suffix or 'W'] << 6 if name not in ('TAS', 'NBCD') else 0),
                          ALTER, 1 if name in ('TAS', 'NBCD') else size)

        if (name in ('ADD', 'SUB', 'CMP', 'AND', 'OR', 'EOR') and len(args) == 2
                and args[0].startswith('#') and not re.fullmatch(r'A[0-7]', args[1], re.I)):
            name += 'I'
        if name in ('ADDI', 'SUBI', 'CMPI', 'ANDI', 'ORI', 'EORI'):
            sizes('BWL')
            count(2)
            base = {'ORI': 0, 'ANDI': 0x0200, 'SUBI': 0x0400, 'ADDI': 0x0600,
                    'EORI': 0x0A00, 'CMPI': 0x0C00}[name]
            if args[1].upper() in ('CCR', 'SR') and name in ('ORI', 'ANDI', 'EORI'):
                sr = args[1].upper() == 'SR'
                return word(base | (0x7C if sr else 0x3C)) + word(checked(val(args[0]), 16 if sr else 8, strict))
            n = checked(val(args[0]), size * 8, strict)
            imm = n.to_bytes(4, 'big') if size == 4 else word(n)
            e, x = effective(args[1], ALTER, 2 + len(imm))
            return word(base | SIZE[suffix or 'W'] << 6 | e) + imm + x
        if name in ('ADDQ', 'SUBQ'):
            sizes('BWL')
            count(2)
            n = val(args[0])
            if strict and not 1 <= n <= 8:
                raise AsmError('quick immediate must be 1..8')
            e, x = effective(args[1], ALTER | {'an'})
            return word(0x5000 | (n & 7) << 9 | (name == 'SUBQ') << 8 | SIZE[suffix or 'W'] << 6 | e) + x
        if name in ('ADD', 'SUB', 'CMP', 'AND', 'OR', 'EOR', 'ADDA', 'SUBA', 'CMPA'):
            sizes('BWL')
            count(2)
            base = {'OR': 0x8000, 'SUB': 0x9000, 'CMP': 0xB000, 'EOR': 0xB000,
                    'AND': 0xC000, 'ADD': 0xD000, 'ADDA': 0xD000,
                    'SUBA': 0x9000, 'CMPA': 0xB000}[name]
            a, b = args
            if name.endswith('A') or (name in ('ADD', 'SUB', 'CMP') and re.fullmatch(r'A[0-7]', b, re.I)):
                if size == 1:
                    raise AsmError('address arithmetic requires .W or .L')
                e, x = effective(a, ALL)
                return word(base | (reg(b, 'A') & 7) << 9 | (3 if size == 2 else 7) << 6 | e) + x
            if name != 'EOR' and re.fullmatch(r'D[0-7]', b, re.I):
                e, x = effective(a, DATA | ({'an'} if name in ('ADD', 'SUB', 'CMP') and size != 1 else set()))
                return word(base | reg(b, 'D') << 9 | SIZE[suffix or 'W'] << 6 | e) + x
            if name == 'CMP':
                raise AsmError('CMP destination must be a data or address register')
            r = reg(a, 'D')
            e, x = effective(b, ALTER if name == 'EOR' else MEMALTER)
            return word(base | r << 9 | (4 + SIZE[suffix or 'W']) << 6 | e) + x
        if name in ('MULU', 'MULS', 'DIVU', 'DIVS', 'CHK'):
            sizes('W')
            count(2)
            e, x = effective(args[0], DATA, width=2)
            base = {'MULU': 0xC0C0, 'MULS': 0xC1C0, 'DIVU': 0x80C0,
                    'DIVS': 0x81C0, 'CHK': 0x4180}[name]
            return word(base | reg(args[1], 'D') << 9 | e) + x
        if name in ('ASR', 'ASL', 'LSR', 'LSL', 'ROXR', 'ROXL', 'ROR', 'ROL'):
            sizes('BWL')
            typ = {'AS': 0, 'LS': 1, 'ROX': 2, 'RO': 3}[name[:-1]]
            left = int(name.endswith('L'))
            if len(args) == 1:
                if suffix and suffix != 'W':
                    raise AsmError('memory shifts require .W')
                return single(0xE0C0 | typ << 9 | left << 8, MEMALTER, 2)
            count(2)
            if args[0].startswith('#'):
                n = val(args[0])
                if strict and not 1 <= n <= 8:
                    raise AsmError('shift count must be 1..8')
                field, dynamic = n & 7, 0
            else:
                field, dynamic = reg(args[0], 'D'), 1
            return word(0xE000 | field << 9 | left << 8 | SIZE[suffix or 'W'] << 6 |
                        dynamic << 5 | typ << 3 | reg(args[1], 'D'))
        if name in ('BTST', 'BCHG', 'BCLR', 'BSET'):
            sizes('BL')
            count(2)
            op = ('BTST', 'BCHG', 'BCLR', 'BSET').index(name)
            allowed = (DATA - {'imm'}) if op == 0 else ALTER
            if args[0].startswith('#'):
                n = checked(val(args[0]), 8, strict)
                e, x = effective(args[1], allowed, 4, 4)
                return word(0x0800 | op << 6 | e) + word(n) + x
            e, x = effective(args[1], allowed, 2, 4)
            return word(0x0100 | reg(args[0], 'D') << 9 | op << 6 | e) + x
        if name == 'CMPM':
            sizes('BWL')
            count(2)
            registers = [re.fullmatch(r'\(A([0-7])\)\+', a, re.I) for a in args]
            if not all(registers):
                raise AsmError('CMPM requires two postincrement operands')
            return word(0xB108 | int(registers[1][1]) << 9 | SIZE[suffix or 'W'] << 6 |
                        int(registers[0][1]))
        if name in ('ADDX', 'SUBX', 'ABCD', 'SBCD'):
            sizes('B' if name in ('ABCD', 'SBCD') else 'BWL')
            count(2)
            base = {'ADDX': 0xD100, 'SUBX': 0x9100, 'ABCD': 0xC100, 'SBCD': 0x8100}[name]
            if name in ('ADDX', 'SUBX'):
                base |= SIZE[suffix or 'W'] << 6
            if all(re.fullmatch(r'-\(A[0-7]\)', a, re.I) for a in args):
                a, b = (int(s[3]) for s in args)
                return word(base | b << 9 | 8 | a)
            a, b = (reg(s, 'D') for s in args)
            return word(base | b << 9 | a)
        raise AsmError(f'unknown mnemonic: {mnemonic}')


SPEC = M68000()


def assemble(source, source_name='source', base_dir=''):
    from engine import assemble as engine_assemble
    return engine_assemble(source, SPEC, source_name, base_dir)


if __name__ == '__main__':
    sys.exit(run_cli(SPEC))
