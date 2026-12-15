#!/usr/bin/env python3
"""Shared two-pass assembler engine, CPU-agnostic.

A CPU is defined by a CpuSpec instance (see cdp1802.py / mos6502.py in this
directory): it owns the mnemonic tables, operand syntax and encoding; the
engine owns everything else:

    - two passes, labels, duplicate detection,
    - directives: ORG, NAME EQU expr (also NAME = expr), NAME SET expr,
      DB/DC/TEXT/BYTE, DW/WORD, DD (byte order set by the CPU: big-endian
      default, little-endian on the 6502), DS/BLK, PAGE (align to 256),
      ALIGN expr, IF expr / ELSE / ENDI, INCL "file", END [expr] (start
      address),
    - expressions: decimal, $hex, 0xhex, %binary, 'c', labels, '*' (current
      address), HI()/LO(), unary +/-, binary * / MOD AND OR XOR (highest
      first: * / MOD, then + -, then AND, then XOR, then OR), parentheses,
    - listing with file:line, symbol table, bin / Intel HEX output, CLI.

The engine passes each CPU mnemonic to CpuSpec.size() in pass 1 and re-runs
CpuSpec.emit() with the recorded size in pass 2, so CPUs with ambiguous
operand syntax (e.g. zero page vs absolute on the 6502) resolve the ambiguity
once, in pass 1, and encode consistently in pass 2.
"""
from __future__ import annotations

import argparse
import os
import re
import sys

MAX_INCL_DEPTH = 8

DIRECTIVES = {'ORG', 'EQU', 'SET', 'DB', 'DW', 'DD', 'DS', 'PAGE', 'ALIGN',
              'IF', 'ELSE', 'ENDI', 'INCL', 'END'}
ENGINE_ALIASES = {'DC': 'DB', 'BYTE': 'DB', 'TEXT': 'DB', 'WORD': 'DW', 'BLK': 'DS'}

TOKEN = re.compile(r'\s*(?:(\$[0-9A-Fa-f]+|0[xX][0-9A-Fa-f]+|%[01]+|[0-9][0-9A-Fa-f]*[Hh]|[01]+[Bb]|[0-7]+[OoQq]|[0-9]+[Dd]|\d+)|([A-Za-z_][A-Za-z0-9_]*)|(\'[^\']*\')|([(),+\-*/&|])|("([^"]*)"))')


class AsmError(Exception):
    pass


class CpuSpec:
    """Contract for a CPU definition. All methods may raise AsmError."""

    name = '?'
    known_words: set[str] = set()  # mnemonics and CPU pseudo-ops
    word_endian = 'big'  # DW/WORD stores high byte first; 'little' for 6502 family
    expression_wrap = True  # legacy CPUs evaluate expressions modulo 65536

    def alias(self, mnemonic: str) -> str:
        """Map an alternate mnemonic to its canonical form."""
        return mnemonic

    def size(self, mnemonic: str, operand: str, symbols: dict[str, int], pc: int) -> int:
        raise NotImplementedError

    def emit(self, mnemonic: str, operand: str, symbols: dict[str, int],
             pc: int, size_hint: int) -> bytes:
        raise NotImplementedError


def strip_comment(line: str) -> str:
    out = []
    quote = None  # the currently open quote character: '"' for strings, "'" for chars
    for index, ch in enumerate(line):
        if quote is None and ch == "'" and index and (line[index - 1].isalnum() or line[index - 1] == '_'):
            out.append(ch)  # Alternate Z80 register AF'
            continue
        if quote is None and ch in ('"', "'"):
            quote = ch
        elif quote == ch:
            quote = None
        if ch == ';' and quote is None:
            break
        out.append(ch)
    return ''.join(out)


def tokenize(expr: str):
    pos, tokens = 0, []
    while pos < len(expr):
        if expr[pos].isspace():
            pos += 1
            continue
        m = TOKEN.match(expr, pos)
        if not m:
            raise AsmError(f'cannot parse expression: {expr!r}')
        pos = m.end()
        tokens.append(m.group(0).strip())
    return tokens


def parse_expr(tokens, symbols, pc, *, wrap=True):
    pos = 0

    def peek():
        return tokens[pos] if pos < len(tokens) else None

    def value(tok):
        if tok == '*':
            return pc
        if tok.startswith('$'):
            return int(tok[1:], 16)
        if tok.lower().startswith('0x'):
            return int(tok, 16)
        if tok.startswith('%'):
            return int(tok[1:], 2)
        if tok[0].isdigit() and tok[-1].upper() in ('H', 'B', 'O', 'Q', 'D'):
            base = {'H': 16, 'B': 2, 'O': 8, 'Q': 8, 'D': 10}[tok[-1].upper()]
            return int(tok[:-1], base)
        if tok.isdigit():
            return int(tok)
        if tok.startswith("'"):
            return ord(tok[1])
        if tok in symbols:
            return symbols[tok]
        raise AsmError(f'unknown symbol: {tok}')

    def primary():
        nonlocal pos
        tok = peek()
        if tok is None:
            raise AsmError('unexpected end of expression')
        if tok == '(':
            pos += 1
            result = or_level()
            if peek() != ')':
                raise AsmError('missing ")"')
            pos += 1
            return result
        if tok in ('HI', 'LO') and pos + 1 < len(tokens) and tokens[pos + 1] == '(':
            pos += 2
            inner = or_level()
            if peek() != ')':
                raise AsmError('missing ")"')
            pos += 1
            return (inner >> 8) if tok == 'HI' else (inner & 0xFF)
        if tok == '-':
            pos += 1
            return -primary()
        if tok == '+':
            pos += 1
            return primary()
        pos += 1
        return value(tok)

    def word_op(name):
        nonlocal pos
        if peek() is not None and peek().upper() == name:
            pos += 1
            return True
        return False

    def mul_level():
        nonlocal pos
        result = primary()
        while True:
            tok = peek()
            if tok in ('*', '/'):
                pos += 1
                rhs = primary()
                if tok == '*':
                    result *= rhs
                else:
                    if rhs == 0:
                        raise AsmError('division by zero')
                    result //= rhs
            elif word_op('MOD'):
                rhs = primary()
                if rhs == 0:
                    raise AsmError('modulo by zero')
                result %= rhs
            else:
                return result

    def add_level():
        nonlocal pos
        result = mul_level()
        while True:
            tok = peek()
            if tok == '+':
                pos += 1
                result += mul_level()
            elif tok == '-':
                pos += 1
                result -= mul_level()
            else:
                return result

    def and_level():
        result = add_level()
        while word_op('AND'):
            result &= add_level()
        return result

    def xor_level():
        result = and_level()
        while word_op('XOR'):
            result ^= and_level()
        return result

    def or_level():
        result = xor_level()
        while word_op('OR'):
            result |= xor_level()
        return result

    result = or_level()
    if pos != len(tokens):
        raise AsmError(f'trailing tokens in expression: {" ".join(tokens)!r}')
    return result & 0xFFFF if wrap else result


def eval_expr(operand: str, symbols: dict[str, int], pc: int, *, wrap=True) -> int:
    return parse_expr(tokenize(operand), symbols, pc, wrap=wrap)


def align_pad(pc: int, boundary: int) -> int:
    if boundary <= 0:
        raise AsmError('alignment must be positive')
    remainder = pc % boundary
    return 0 if remainder == 0 else boundary - remainder


def split_db(operand: str):
    parts, current, in_string = [], [], False
    for ch in operand:
        if ch == '"':
            in_string = not in_string
            current.append(ch)
        elif ch == ',' and not in_string:
            parts.append(''.join(current).strip())
            current = []
        else:
            current.append(ch)
    if ''.join(current).strip():
        parts.append(''.join(current).strip())
    return parts


def db_size(operand: str) -> int:
    size = 0
    for part in split_db(operand):
        if part.startswith('"'):
            size += len(part) - 2
        else:
            size += 1
    return size


def dw_size(operand: str) -> int:
    return 2 * len(split_db(operand))


def parse_line(line: str, known_words: set[str]):
    """Returns (label, mnemonic, operand); the mnemonic is not canonicalized here."""
    line = strip_comment(line).strip()
    label = None
    if not line:
        return None, None, None
    m = re.match(r'^([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.*)$', line)
    if m:  # "NAME = expr" is a synonym for "NAME EQU expr".
        return m.group(1), 'EQU', m.group(2).strip()
    m = re.match(r'^([A-Za-z_][A-Za-z0-9_]*):\s*(.*)$', line)
    if m:
        label, line = m.group(1), m.group(2).strip()
    if not line:
        return label, None, None
    m = re.match(r'^([A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z]+)?)(?:\s+(.*))?$', line)
    if not m:
        raise AsmError(f'cannot parse statement: {line!r}')
    mnemonic, operand = m.group(1).upper(), (m.group(2) or '').strip()
    # "TABLE DS 12" style: the first word names the line, the second is the directive.
    if mnemonic not in known_words and mnemonic not in DIRECTIVES:
        first, _, rest = operand.partition(' ')
        if first.upper() in DIRECTIVES:
            label = mnemonic
            mnemonic = first.upper()
            operand = rest.strip()
    return label, mnemonic, operand


def iter_source(source: str, source_name: str, base_dir: str, depth: int = 0):
    """Yields (source_name, line_no, raw_line), splicing INCL files in place."""
    if depth >= MAX_INCL_DEPTH:
        raise AsmError(f'{source_name}: INCL nested deeper than {MAX_INCL_DEPTH} levels')
    for line_no, raw in enumerate(source.splitlines(), start=1):
        try:
            _, mnemonic, operand = parse_line(raw, set())
        except AsmError as ex:
            raise AsmError(f'{source_name}:{line_no}: {ex}') from None
        if mnemonic == 'INCL':
            inc = operand.strip()
            if len(inc) >= 2 and inc[0] in '"\'' and inc[-1] == inc[0]:
                inc = inc[1:-1]
            if not inc:
                raise AsmError(f'{source_name}:{line_no}: INCL needs a file name')
            inc_path = os.path.join(base_dir, inc)
            try:
                inc_text = open(inc_path, encoding='utf-8').read()
            except OSError as ex:
                raise AsmError(f'{source_name}:{line_no}: cannot read {inc_path}: {ex}') from ex
            yield from iter_source(inc_text, inc_path, os.path.dirname(inc_path), depth + 1)
        else:
            yield source_name, line_no, raw


def assemble(source: str, cpu: CpuSpec, source_name: str = 'source', base_dir: str = '', *, fpu=None):
    """Returns (bytes, listing, symbols, entry) where entry is the END argument or None."""
    def value_of(expr, symbols, pc):
        return eval_expr(expr, symbols, pc, wrap=cpu.expression_wrap)

    level = getattr(cpu, 'x87_level', None)
    if fpu is not None:
        levels = (8087, 80287, 80387, 80486)
        if fpu == 'none':
            level = None
        elif level is None or str(fpu) not in tuple(map(str, levels[:levels.index(level) + 1])):
            raise AsmError(f'unsupported FPU {fpu} for {cpu.name}')
        else:
            level = int(fpu)
    x87_words = set()
    if level:
        from assemblers.cpu_x87.assembler import X87_WORDS, encode_x87
        x87_words = X87_WORDS

    def x87_bytes(mnemonic, operand, symbols, pc, strict):
        return encode_x87(mnemonic, operand, symbols, pc, strict,
                          getattr(cpu, 'bits', 16), level,
                          allow_address32=cpu.x87_level in (80387, 80486))

    known = DIRECTIVES | ENGINE_ALIASES.keys() | cpu.known_words | x87_words
    symbols: dict[str, int] = {}
    set_symbols: set[str] = set()  # SET can reassign; snapshot them per statement
    statements: list[tuple] = []  # (source, line_no, mnemonic, operand, size, set_snapshot)
    if_stack: list[list] = []  # [parent_active, branch_active, else_seen, src, line_no]

    def active():
        return all(entry[1] for entry in if_stack)

    pc = 0
    entry = None
    for src, line_no, raw in iter_source(source, source_name, base_dir):
        try:
            label, mnemonic, operand = parse_line(raw, known)
        except AsmError as ex:
            raise AsmError(f'{src}:{line_no}: {ex}') from None
        if mnemonic is not None:
            if mnemonic == 'IF':
                parent = active()
                cond = parent and value_of(operand, symbols, pc) != 0
                if_stack.append([parent, cond, False, src, line_no])
                continue
            if mnemonic == 'ELSE':
                if not if_stack:
                    raise AsmError(f'{src}:{line_no}: ELSE without IF')
                block = if_stack[-1]
                if block[2]:
                    raise AsmError(f'{src}:{line_no}: second ELSE for one IF')
                block[2] = True
                block[1] = block[0] and not block[1]
                continue
            if mnemonic == 'ENDI':
                if not if_stack:
                    raise AsmError(f'{src}:{line_no}: ENDI without IF')
                if_stack.pop()
                continue
        if not active():
            continue
        if mnemonic is not None:
            mnemonic = ENGINE_ALIASES.get(mnemonic) or cpu.alias(mnemonic)
        if label is not None:
            if mnemonic in ('EQU', 'SET'):
                value = value_of(operand, symbols, pc)
                if mnemonic == 'EQU' and label in symbols:
                    raise AsmError(f'{src}:{line_no}: duplicate label {label}')
                symbols[label] = value
                if mnemonic == 'SET':
                    set_symbols.add(label)
                continue
            if label in symbols:
                raise AsmError(f'{src}:{line_no}: duplicate label {label}')
            symbols[label] = pc
        if mnemonic is None:
            continue
        # Freeze the current SET values with this statement: pass 2 must see
        # the value this line saw, not the final one (SET may change later).
        snapshot = {k: symbols[k] for k in set_symbols} or None
        if mnemonic == 'ORG':
            pc = value_of(operand, symbols, pc)
            statements.append((src, line_no, mnemonic, operand, 0, snapshot))
            continue
        if mnemonic == 'END':
            entry = value_of(operand, symbols, pc) if operand else None
            break
        if mnemonic in ('DB', 'DW', 'DD', 'DS', 'PAGE', 'ALIGN'):
            size = engine_size(mnemonic, operand, symbols, pc, wrap=cpu.expression_wrap)
        else:
            try:
                size = (len(x87_bytes(mnemonic, operand, symbols, pc, False))
                        if mnemonic in x87_words else cpu.size(mnemonic, operand, symbols, pc))
            except AsmError as ex:
                raise AsmError(f'{src}:{line_no}: {ex}') from None
        statements.append((src, line_no, mnemonic, operand, size, snapshot))
        pc += size
    if if_stack:
        top = if_stack[-1]
        raise AsmError(f'{top[3]}:{top[4]}: IF without matching ENDI')

    output = bytearray()
    listing: list[str] = []
    pc = 0
    for src, line_no, mnemonic, operand, size_hint, snapshot in statements:
        eval_symbols = {**symbols, **snapshot} if snapshot else symbols
        start = pc
        where = f'{os.path.basename(src)}:{line_no}'
        if mnemonic == 'ORG':
            org = value_of(operand, eval_symbols, pc)
            if org < pc:
                raise AsmError(f'{where}: ORG ${org:04X} moves backwards')
            output.extend(bytes(org - pc))
            pc = org
            continue
        if mnemonic == 'DB':
            for part in split_db(operand):
                if part.startswith('"'):
                    text = part[1:-1]
                    output.extend(text.encode('ascii'))
                    pc += len(text)
                else:
                    output.append(value_of(part, eval_symbols, pc) & 0xFF)
                    pc += 1
        elif mnemonic == 'DW':
            for part in split_db(operand):
                value = value_of(part, eval_symbols, pc)
                if cpu.word_endian == 'little':
                    output.extend([value & 0xFF, (value >> 8) & 0xFF])
                else:
                    output.extend([(value >> 8) & 0xFF, value & 0xFF])
                pc += 2
        elif mnemonic == 'DD':
            for part in split_db(operand):
                value = value_of(part, eval_symbols, pc) & 0xFFFFFFFF
                output.extend(value.to_bytes(4, 'little' if cpu.word_endian == 'little' else 'big'))
                pc += 4
        elif mnemonic == 'DS':
            count = value_of(operand, eval_symbols, pc)
            output.extend(bytes(count))
            pc += count
        elif mnemonic in ('PAGE', 'ALIGN'):
            boundary = 0x100 if mnemonic == 'PAGE' else value_of(operand, eval_symbols, pc)
            pad = align_pad(pc, boundary)
            output.extend(bytes(pad))
            pc += pad
        else:
            try:
                data = (x87_bytes(mnemonic, operand, eval_symbols, start, True)
                        if mnemonic in x87_words else
                        cpu.emit(mnemonic, operand, eval_symbols, start, size_hint))
            except AsmError as ex:
                raise AsmError(f'{where}: {ex}') from None
            if len(data) != size_hint:
                raise AsmError(f'{where}: pass 2 emitted {len(data)} bytes, pass 1 reserved {size_hint}')
            output.extend(data)
            pc += len(data)
        listing.append(f'{where.ljust(16)}{start:04X}: '
                       + ' '.join(f'{b:02X}' for b in output[start:pc]).ljust(12)
                       + (' ' + mnemonic if mnemonic else '') + (f' {operand}' if operand else ''))
    return bytes(output), '\n'.join(listing), symbols, entry


def engine_size(mnemonic: str, operand: str, symbols: dict[str, int], pc: int, *, wrap=True) -> int:
    if mnemonic == 'DB':
        return db_size(operand)
    if mnemonic == 'DW':
        return dw_size(operand)
    if mnemonic == 'DD':
        return 4 * len(split_db(operand))
    if mnemonic == 'DS':
        return eval_expr(operand, symbols, pc, wrap=wrap)
    if mnemonic == 'PAGE':
        return align_pad(pc, 0x100)
    if mnemonic == 'ALIGN':
        return align_pad(pc, eval_expr(operand, symbols, pc, wrap=wrap))
    raise AsmError(f'unknown directive: {mnemonic}')


def to_intel_hex(data: bytes) -> str:
    if len(data) > 0x10000:
        raise AsmError(f'image of {len(data)} bytes does not fit Intel HEX (max 65536)')
    records = []
    for offset in range(0, len(data), 16):
        chunk = data[offset:offset + 16]
        record = bytearray([len(chunk), (offset >> 8) & 0xFF, offset & 0xFF, 0x00])
        record.extend(chunk)
        record.append((-sum(record)) & 0xFF)
        records.append(':' + record.hex().upper())
    records.append(':00000001FF')
    return '\n'.join(records)


def run_cli(cpu: CpuSpec, argv=None):
    parser = argparse.ArgumentParser(description=f'{cpu.name} two-pass assembler')
    parser.add_argument('source', help='assembly source file')
    parser.add_argument('-o', '--output', required=True, help='object output file')
    parser.add_argument('--listing', help='optional listing file')
    parser.add_argument('--format', choices=('bin', 'hex'), default='bin',
                        help='output format: raw binary (default) or Intel HEX')
    parser.add_argument('--symbols', help='optional symbol table file')
    if getattr(cpu, 'x87_level', None):
        parser.add_argument('--fpu', choices=('none', '8087', '80287', '80387', '80486'),
                            help='x87 instruction level (default follows the CPU)')
    args = parser.parse_args(argv)

    try:
        text = open(args.source, encoding='utf-8').read()
        data, listing, symbols, _entry = assemble(text, cpu, args.source, os.path.dirname(args.source),
                                                fpu=getattr(args, 'fpu', None))
        payload = to_intel_hex(data) if args.format == 'hex' else data
        if args.format == 'hex':
            with open(args.output, 'w', encoding='utf-8') as handle:
                handle.write(payload + '\n')
        else:
            with open(args.output, 'wb') as handle:
                handle.write(payload)
        if args.listing:
            with open(args.listing, 'w', encoding='utf-8') as handle:
                handle.write(listing + '\n')
        if args.symbols:
            with open(args.symbols, 'w', encoding='utf-8') as handle:
                for name, value in sorted(symbols.items()):
                    handle.write(f'{name} = ${value:04X}\n')
    except (AsmError, OSError) as ex:
        print(f'{parser.prog}: {ex}', file=sys.stderr)
        return 1
    print(f'{args.source}: {len(data)} bytes -> {args.output}')
    return 0
