"""Build EMSRT.COM; install the pinned assembler with `pip install -r requirements-emsrt.txt`."""
from keystone import Ks, KS_ARCH_X86, KS_MODE_16
from pathlib import Path
import re

BASE = 0x100
ks = Ks(KS_ARCH_X86, KS_MODE_16)

def emit(text):
    return [instruction for char in text for instruction in ("mov ah, 2", f"mov dl, {ord(char)}", "int 0x21")]

lines = [
    "push bp", "mov bp, sp", "sub sp, 4", "mov word ptr [bp-4], 0",
    "mov ax, 0x4100", "int 0x67", "or ah, ah", "jnz fail", "mov word ptr [bp-2], bx",
    "mov ax, 0x4300", "mov bx, 2", "int 0x67", "or ah, ah", "jnz fail", "mov word ptr [bp-4], dx",
    "mov dx, word ptr [bp-4]", "mov ax, 0x4400", "xor bx, bx", "int 0x67", "or ah, ah", "jnz fail",
    "mov ax, word ptr [bp-2]", "mov es, ax", "mov word ptr es:[0], 0x1357", "mov word ptr es:[0x3ffc], 0x2468",
    "mov dx, word ptr [bp-4]", "mov ax, 0x4400", "mov bx, 1", "int 0x67", "or ah, ah", "jnz fail",
    "mov ax, word ptr [bp-2]", "mov es, ax", "mov word ptr es:[0], 0xace1", "mov word ptr es:[0x3ffc], 0x5a3c",
    "mov dx, word ptr [bp-4]", "mov ax, 0x4400", "xor bx, bx", "int 0x67", "or ah, ah", "jnz fail",
    "mov ax, word ptr [bp-2]", "mov es, ax", "cmp word ptr es:[0], 0x1357", "jne fail", "cmp word ptr es:[0x3ffc], 0x2468", "jne fail",
    "mov dx, word ptr [bp-4]", "mov ax, 0x4400", "mov bx, 1", "int 0x67", "or ah, ah", "jnz fail",
    "mov ax, word ptr [bp-2]", "mov es, ax", "cmp word ptr es:[0], 0xace1", "jne fail", "cmp word ptr es:[0x3ffc], 0x5a3c", "jne fail",
    "mov dx, word ptr [bp-4]", "mov ax, 0x4400", "mov bx, 0xffff", "int 0x67", "or ah, ah", "jnz fail",
    "mov dx, word ptr [bp-4]", "mov ax, 0x4500", "int 0x67", "or ah, ah", "jnz fail",
    *emit("EMSRT PASS: page map and data OK\r\n"), "mov ax, 0x4c00", "int 0x21",
    "fail:", "mov dx, word ptr [bp-4]", "or dx, dx", "jz fail_print", "mov ax, 0x4500", "int 0x67",
    "fail_print:", *emit("EMSRT FAIL\r\n"), "mov ax, 0x4c01", "int 0x21",
]

# Keystone's Intel parser doesn't resolve data-label immediates; this tiny two-pass
# layout resolves the two conditional branch targets explicitly.
offset = 0
labels = {}
items = []
for line in lines:
    if line.endswith(":"):
        labels[line[:-1]] = BASE + offset
        items.append((line, None))
        continue
    if re.match(r"^(jnz|jne|jz) ", line):
        code, _ = ks.asm(line.split()[0] + " 0x12345678", BASE + offset)
    else:
        code, _ = ks.asm(line, BASE + offset)
    items.append((line, bytes(code)))
    offset += len(code)

output = bytearray()
pc = BASE
for line, code in items:
    if code is None:
        continue
    if re.match(r"^(jnz|jne|jz) ", line):
        mnemonic, label = line.split()
        code = bytes(ks.asm(f"{mnemonic} 0x{labels[label]:x}", pc)[0])
    output.extend(code)
    pc += len(code)

Path(__file__).with_name("EMSRT.COM").write_bytes(output)
print(f"EMSRT.COM: {len(output)} B")

