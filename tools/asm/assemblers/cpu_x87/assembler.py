#!/usr/bin/env python3
"""Intel x87 instruction encoding for 8087, 80287, 80387 and 80486."""
import re

from engine import AsmError
from assemblers.cpu_80386.assembler import Intel80386


_ARITH = ('FADD', 'FMUL', 'FCOM', 'FCOMP', 'FSUB', 'FSUBR', 'FDIV', 'FDIVR')
_IARITH = ('FIADD', 'FIMUL', 'FICOM', 'FICOMP', 'FISUB', 'FISUBR', 'FIDIV', 'FIDIVR')
_POP = {'FADDP': 0xC0, 'FMULP': 0xC8, 'FSUBRP': 0xE0,
        'FSUBP': 0xE8, 'FDIVRP': 0xF0, 'FDIVP': 0xF8}
_FIXED = {
    'FCHS': (0xD9, 0xE0), 'FABS': (0xD9, 0xE1), 'FTST': (0xD9, 0xE4),
    'FXAM': (0xD9, 0xE5), 'FLD1': (0xD9, 0xE8), 'FLDL2T': (0xD9, 0xE9),
    'FLDL2E': (0xD9, 0xEA), 'FLDPI': (0xD9, 0xEB), 'FLDLG2': (0xD9, 0xEC),
    'FLDLN2': (0xD9, 0xED), 'FLDZ': (0xD9, 0xEE),
    'F2XM1': (0xD9, 0xF0), 'FYL2X': (0xD9, 0xF1), 'FPTAN': (0xD9, 0xF2),
    'FPATAN': (0xD9, 0xF3), 'FXTRACT': (0xD9, 0xF4),
    'FPREM1': (0xD9, 0xF5), 'FDECSTP': (0xD9, 0xF6), 'FINCSTP': (0xD9, 0xF7),
    'FPREM': (0xD9, 0xF8), 'FYL2XP1': (0xD9, 0xF9), 'FSQRT': (0xD9, 0xFA),
    'FSINCOS': (0xD9, 0xFB), 'FRNDINT': (0xD9, 0xFC), 'FSCALE': (0xD9, 0xFD),
    'FSIN': (0xD9, 0xFE), 'FCOS': (0xD9, 0xFF),
    'FNOP': (0xD9, 0xD0), 'FCOMPP': (0xDE, 0xD9), 'FUCOMPP': (0xDA, 0xE9),
    'FNINIT': (0xDB, 0xE3), 'FINIT': (0x9B, 0xDB, 0xE3),
    'FNCLEX': (0xDB, 0xE2), 'FCLEX': (0x9B, 0xDB, 0xE2),
    'FNENI': (0xDB, 0xE0), 'FENI': (0x9B, 0xDB, 0xE0),
    'FNDISI': (0xDB, 0xE1), 'FDISI': (0x9B, 0xDB, 0xE1),
    'FSETPM': (0xDB, 0xE4),
    'FWAIT': (0x9B,),
}
# (opcode, ModR/M extension), indexed by memory operand size in bits.
_MEM = {}
for _i, _name in enumerate(_ARITH):
    _MEM[_name] = {32: (0xD8, _i), 64: (0xDC, _i)}
for _i, _name in enumerate(_IARITH):
    _MEM[_name] = {16: (0xDE, _i), 32: (0xDA, _i)}
_MEM.update({
    'FLD': {32: (0xD9, 0), 64: (0xDD, 0), 80: (0xDB, 5)},
    'FST': {32: (0xD9, 2), 64: (0xDD, 2)},
    'FSTP': {32: (0xD9, 3), 64: (0xDD, 3), 80: (0xDB, 7)},
    'FILD': {16: (0xDF, 0), 32: (0xDB, 0), 64: (0xDF, 5)},
    'FIST': {16: (0xDF, 2), 32: (0xDB, 2)},
    'FISTP': {16: (0xDF, 3), 32: (0xDB, 3), 64: (0xDF, 7)},
    'FBLD': {80: (0xDF, 4)}, 'FBSTP': {80: (0xDF, 6)},
    'FLDCW': {16: (0xD9, 5)}, 'FNSTCW': {16: (0xD9, 7)},
    'FSTCW': {16: (0xD9, 7)}, 'FNSTSW': {16: (0xDD, 7)},
    'FSTSW': {16: (0xDD, 7)},
    'FLDENV': {0: (0xD9, 4)}, 'FNSTENV': {0: (0xD9, 6)},
    'FSTENV': {0: (0xD9, 6)}, 'FRSTOR': {0: (0xDD, 4)},
    'FNSAVE': {0: (0xDD, 6)}, 'FSAVE': {0: (0xDD, 6)},
})
_WAIT_MEM = {'FSTCW', 'FSTSW', 'FSTENV', 'FSAVE'}
_SINGLE = {'FLD': (0xD9, 0xC0), 'FST': (0xDD, 0xD0), 'FSTP': (0xDD, 0xD8),
           'FXCH': (0xD9, 0xC8), 'FFREE': (0xDD, 0xC0),
           'FCOM': (0xD8, 0xD0), 'FCOMP': (0xD8, 0xD8),
           'FUCOM': (0xDD, 0xE0), 'FUCOMP': (0xDD, 0xE8)}
_LEVEL387 = {'FPREM1', 'FSINCOS', 'FSIN', 'FCOS', 'FUCOM', 'FUCOMP', 'FUCOMPP'}
_LEVEL287 = {'FSETPM'}
_LEVEL8087 = {'FNENI', 'FENI', 'FNDISI', 'FDISI'}
X87_WORDS = set(_FIXED) | set(_MEM) | set(_SINGLE) | set(_POP) | set(_ARITH)
_SIZES = {'WORD': 16, 'DWORD': 32, 'QWORD': 64, 'TWORD': 80, 'TBYTE': 80}


def _stack(text):
    match = re.fullmatch(r'ST(?:\(([0-7])\)|([0-7]))?', text.strip(), re.I)
    if not match:
        raise AsmError(f'invalid x87 register: {text}')
    return int(match[1] or match[2] or 0)


def encode_x87(mnemonic, operand, symbols, pc, strict, bits, level, *, allow_address32=True):
    """Return encoded bytes, or None when mnemonic is not an x87 instruction."""
    mnemonic = mnemonic.upper()
    if mnemonic not in X87_WORDS:
        return None

    def fail():
        raise AsmError(f'invalid operands for {mnemonic}: {operand}')

    if level not in (8087, 80287, 80387, 80486):
        raise AsmError(f'unknown x87 level: {level}')
    if ((mnemonic in _LEVEL387 and level < 80387)
            or (mnemonic in _LEVEL287 and level != 80287)
            or (mnemonic in _LEVEL8087 and level != 8087)):
        raise AsmError(f'{mnemonic} is unavailable on x87 level {level}')
    operand = operand.strip()
    if mnemonic in _FIXED:
        if operand:
            fail()
        return bytes(_FIXED[mnemonic])
    if mnemonic in ('FSTSW', 'FNSTSW') and operand.upper() == 'AX':
        if level == 8087:
            fail()
        return (b'\x9B' if mnemonic == 'FSTSW' else b'') + b'\xDF\xE0'

    # An explicit size distinguishes the floating-point and integer memory formats.
    mem = operand
    size = 0
    match = re.match(r'^(WORD|DWORD|QWORD|TWORD|TBYTE)\s+(?:PTR\s+)?', mem, re.I)
    if match:
        size = _SIZES[match[1].upper()]
        mem = mem[match.end():].strip()
    if '[' in mem:
        if mnemonic not in _MEM:
            fail()
        encodings = _MEM[mnemonic]
        if not size and len(encodings) == 1:
            size = next(iter(encodings))
        if size not in encodings:
            fail()
        opcode, field = encodings[size]
        # LEA provides the shared 16/32-bit effective-address encoding.
        reg = 'AX' if bits == 16 else 'EAX'
        encoded = Intel80386(bits).encode('LEA', reg + ',' + mem, symbols, pc, strict)
        pos = 0
        while pos < len(encoded) and encoded[pos] in (0x26, 0x2E, 0x36, 0x3E, 0x64, 0x65, 0x67):
            pos += 1
        if pos + 1 >= len(encoded) or encoded[pos] != 0x8D:
            fail()
        if not allow_address32 and any(p in (0x64, 0x65, 0x67) for p in encoded[:pos]):
            raise AsmError('addressing unavailable on this CPU')
        result = encoded[:pos] + bytes((opcode, (encoded[pos + 1] & 0xC7) | field << 3)) + encoded[pos + 2:]
        return (b'\x9B' if mnemonic in _WAIT_MEM else b'') + result

    if mnemonic in _SINGLE:
        if ',' in operand:
            parts = operand.split(',')
            if len(parts) != 2 or mnemonic not in ('FXCH', 'FCOM', 'FCOMP', 'FUCOM', 'FUCOMP'):
                fail()
            first, second = map(_stack, parts)
            if first != 0 and not (mnemonic == 'FXCH' and second == 0):
                fail()
            index = second if first == 0 else first
        else:
            index = _stack(operand) if operand else 1
        opcode, base = _SINGLE[mnemonic]
        return bytes((opcode, base + index))
    if mnemonic in _POP:
        args = [s.strip() for s in operand.split(',')] if operand else []
        if len(args) > 2 or (len(args) == 2 and _stack(args[1]) != 0):
            fail()
        index = _stack(args[0]) if args else 1
        return bytes((0xDE, _POP[mnemonic] + index))
    if mnemonic in _ARITH:
        i = _ARITH.index(mnemonic)
        args = [s.strip() for s in operand.split(',')] if operand else []
        if not args:
            if mnemonic in ('FCOM', 'FCOMP'):
                return bytes((0xD8, 0xC0 + i * 8 + 1))
            return bytes((0xDE, _POP[mnemonic + 'P'] + 1))
        if len(args) == 1:
            return bytes((0xD8, 0xC0 + i * 8 + _stack(args[0])))
        if len(args) != 2 or mnemonic in ('FCOM', 'FCOMP'):
            fail()
        first, second = map(_stack, args)
        if first == 0 and second != 0:
            return bytes((0xD8, 0xC0 + i * 8 + second))
        if second == 0:
            reverse = {4: 5, 5: 4, 6: 7, 7: 6}.get(i, i)
            return bytes((0xDC, 0xC0 + reverse * 8 + first))
        fail()
    fail()
