"""Build a DOS .COM program that records 486 instruction results on the CPU running it."""
import argparse
from pathlib import Path
import struct

OPS = (b"\x66\x0f\xc8", b"\x66\x0f\xc1\xd8", b"\x66\x0f\xb1\xcb")
REGISTER_OPS = {0: OPS[0], 1: OPS[1], 2: OPS[2], 5: b"\x0f\xc1\xd8", 6: b"\x0f\xb1\xcb",
                9: b"\x0f\xc0\xd8", 10: b"\x0f\xb0\xcb"}
MEMORY_OPS = {3: b"\x66\x0f\xc1\x1e", 4: b"\x66\x0f\xb1\x1e",
              7: b"\x0f\xc1\x1e", 8: b"\x0f\xb1\x1e",
              11: b"\x0f\xc0\x1e", 12: b"\x0f\xb0\x1e"}
WIDTH_OPS = {32: (0, 1, 2, 3, 4), 16: (5, 6, 7, 8), 8: (9, 10, 11, 12)}
ALIAS_OPS = {32: (13, 14, 15, 16, 17), 16: (18, 19, 20, 21, 22),
             8: (23, 24, 25, 26, 27, 28)}
REGISTER_OPS.update({
    13: b"\x66\x0f\xc1\xc0", 14: b"\x66\x0f\xc1\xc3",  # XADD EAX,EAX / EBX,EAX
    15: b"\x66\x0f\xb1\xd8", 16: b"\x66\x0f\xb1\xc3", 17: b"\x66\x0f\xb1\xc0",
    18: b"\x0f\xc1\xc0", 19: b"\x0f\xc1\xc3", 20: b"\x0f\xb1\xd8",
    21: b"\x0f\xb1\xc3", 22: b"\x0f\xb1\xc0",
    23: b"\x0f\xc0\xe0", 24: b"\x0f\xc0\xc4", 25: b"\x0f\xc0\xc0",
    26: b"\x0f\xb0\xc4", 27: b"\x0f\xb0\xe0", 28: b"\x0f\xb0\xe4",
})
VALUES = (0, 1, 0x7fffffff, 0x80000000, 0xffffffff, 0x12345678)
RECORD_SIZE = 32


def build(width=32, protected=False, paging=False, page_fault=False, page_fault_read=False, aliases=False, identify=False):
    page_fault = page_fault or page_fault_read
    paging = paging or page_fault
    protected = protected or paging
    cases = [(op, a, b, c) for op in (ALIAS_OPS if aliases else WIDTH_OPS)[width] for a in VALUES for b in VALUES
             for c in (0, 0xffffffff)]
    data = bytearray(b"I486V1" + struct.pack("<H", len(cases)))
    for op, a, b, c in cases:
        data.extend(struct.pack("<B3xIII4I", op, a, b, c, 0, 0, 0, 0))
    code = bytearray()
    relocations = []
    wide_relocations = []
    labels = {}

    def address(target):
        relocations.append((len(code), target))
        code.extend(b"\0\0")

    def label(name):
        labels[name] = 0x100 + len(code)

    if protected:
        # Enter a 32-bit protected code segment. Hosted DOS cannot control CR0.
        code.extend(b"\x8c\xc8\x8e\xd8\x8e\xc0\x8e\xd0")  # DS/ES/SS = CS
        code.extend(b"\x0f\x01\xe0\xa8\x01\x74\x05\xb8\x02\x4c\xcd\x21")  # SMSW; exit if PE
        code.extend(b"\x9c\xfa\x66\x0f\x01\x06")  # PUSHF, CLI, SGDT [old_gdtr]
        address(("old_gdtr", 0))
        code.extend(b"\x8c\xc8\xa3")  # Patch real-mode far-jump segment with CS
        address(("real_segment", 0))
        code.extend(b"\x66\x31\xc0\x8c\xc8\x66\xc1\xe0\x04")  # EAX = CS << 4
        code.extend(b"\x89\x06")
        address(("gdt", 10))
        code.extend(b"\x89\x06")
        address(("gdt", 18))
        code.extend(b"\x89\x06")
        address(("gdt", 26))
        code.extend(b"\x66\xc1\xe8\x10\xa2")  # Base bits 16..23
        address(("gdt", 12))
        code.extend(b"\xa2")
        address(("gdt", 20))
        code.extend(b"\xa2")
        address(("gdt", 28))
        code.extend(b"\x66\x31\xc0\x8c\xc8\x66\xc1\xe0\x04\x66\x05")
        wide_relocations.append((len(code), ("gdt", 0)))
        code.extend(b"\0\0\0\0\x66\xa3")  # GDTR base = linear GDT address
        address(("gdtr", 2))
        if paging:
            # Build a directory and one identity-mapped page table in the COM segment.
            code.extend(b"\x0f\x20\xd8\x66\xa3")  # Save CR3
            address(("old_cr3", 0))
            code.extend(b"\x66\x31\xc0\x8c\xc8\x66\xc1\xe0\x04\x66\x89\xc2\x66\x05")
            wide_relocations.append((len(code), ("page_buffer", 0)))
            code.extend(b"\0\0\0\0\x66\x05\xff\x0f\0\0\x66\x25\0\xf0\xff\xff\x66\xa3")
            address(("page_directory", 0))
            code.extend(b"\x66\x29\xd0\x89\xc7\xfc\x66\x31\xc0\xb9\0\x04\x66\xf3\xab")
            code.extend(b"\x81\xef\0\x10\x66\xa1")  # DI back to directory
            address(("page_directory", 0))
            code.extend(b"\x66\x05\0\x10\0\0\x66\x0d\x03\0\0\0\x66\xab")
            code.extend(b"\x66\x31\xc0\xb9\xff\x03\x66\xf3\xab")  # Clear remaining PDEs
            code.extend(b"\x66\xb8\x03\0\0\0\xb9\0\x04\x66\xab\x66\x05\0\x10\0\0\xe2\xf6")
            if page_fault:
                code.extend(b"\x89\x3e")  # First byte after the page table is the test page
                address(("target_offset", 0))
                code.extend(b"\x66\x0f\x01\x0e")  # Save IDTR
                address(("old_idtr", 0))
                code.extend(b"\x66\x31\xc0\x8c\xc8\x66\xc1\xe0\x04\x66\x05")
                wide_relocations.append((len(code), ("idt", 0)))
                code.extend(b"\0\0\0\0\x66\xa3")
                address(("idtr", 2))
        code.extend(b"\x66\x0f\x01\x16")  # LGDT
        address(("gdtr", 0))
        code.extend(b"\x0f\x20\xc0\x0c\x01\x0f\x22\xc0\xea")  # Set PE; far jump
        address(("protected_entry", 0))
        code.extend(b"\x08\x00")
        label("protected_entry")
        code.extend(b"\x66\xb8\x10\x00\x8e\xd8\x8e\xc0\x8e\xd0")  # DS/ES/SS = data selector
        if paging:
            if page_fault:
                code.extend(b"\x0f\xb7\xe4\x67\x0f\x01\x1e")  # Zero-extend SP; load IDTR
                address(("idtr", 0))
                code.extend(b"\x0f\x20\xc0\x67\xa3")  # Save CR0 before setting WP
                address(("old_cr0", 0))
                code.extend(b"\x67\x0f\xb7\x3e")  # EDI = test-page offset
                address(("target_offset", 0))
                code.extend(b"\x89\xfe\x81\xee\0\x10\0\0\x67\xa1")  # ESI = page-table offset
                address(("page_directory", 0))
                code.extend(b"\x05\0\x20\0\0\xc1\xe8\x0c\x89\xc3\x83\x24\x9e\xfd")  # Clear PTE.RW
            code.extend(b"\x67\xa1")  # Load physical directory, then enable paging
            address(("page_directory", 0))
            code.extend(b"\x0f\x22\xd8\x0f\x20\xc0\x0d" + struct.pack("<I", 0x80010000 if page_fault else 0x80000000)
                        + b"\x0f\x22\xc0")
            if page_fault:
                label("faulting_store")
                code.extend(b"\xc6\x07\x5a\x8a\x07\x67\xa2")  # Fault, then read the unchanged byte
                address(("pf_record", 24))
                code.extend(b"\x83\x0c\x9e\x02\x0f\x01\x3f\xc6\x07\x5a\x8a\x07\x67\xa2")
                address(("pf_record", 25))  # Enable writes, invalidate, retry
                if page_fault_read:
                    # Preserve the write-fault record before testing a non-present page.
                    code.extend(b"\x56\x57\xbe")
                    wide_relocations.append((len(code), ("pf_record", 0)))
                    code.extend(bytes(4) + b"\xbf")
                    wide_relocations.append((len(code), ("saved_pf_record", 0)))
                    code.extend(bytes(4) + b"\xb9\x1a\0\0\0\xf3\xa4\x5f\x5e")
                    code.extend(b"\x67\xc7\x06")
                    address(("pf_record", 20))
                    code.extend(bytes(4))
                    code.extend(b"\x83\x24\x9e\xfe\x0f\x01\x3f")  # Clear PTE.P, INVLPG
                    code.extend(b"\x8a\x47\x00")  # Read [EDI+0]; handler skips three bytes
                    code.extend(b"\x83\x0c\x9e\x01\x0f\x01\x3f")  # Restore PTE.P

    for index, (op, a, b, c) in enumerate(cases):
        code.extend((b"\x68" if protected else b"\x66\x68")
                    + struct.pack("<I", 2 if protected else 0x202)
                    + (b"\x9d" if protected else b"\x66\x9d"))  # POPFD
        for register, value in ((0xb8, a), (0xbb, b), (0xb9, c)):
            code.extend((b"" if protected else b"\x66") + bytes((register,)) + struct.pack("<I", value))
        if op in REGISTER_OPS:
            instruction = REGISTER_OPS[op]
            if protected:
                instruction = instruction[1:] if width == 32 else (b"\x66" if width == 16 else b"") + instruction
            code.extend(instruction)
        else:
            # ECX supplies the initial memory operand. MOV leaves flags unchanged.
            code.extend(b"\x67\x89\x0e" if protected else b"\x66\x89\x0e")  # MOV [scratch],ECX
            address(("scratch", 0))
            instruction = MEMORY_OPS[op]
            if protected:
                instruction = b"\x67" + (instruction[1:] if width == 32 else
                                           (b"\x66" if width == 16 else b"") + instruction)
            code.extend(instruction)
            address(("scratch", 0))  # XADD/CMPXCHG [scratch],EBX
            code.extend(b"\x67\x8b\x0e" if protected else b"\x66\x8b\x0e")  # MOV ECX,[scratch]
            address(("scratch", 0))
        stores = (b"\x67\xa3", b"\x67\x89\x1e", b"\x67\x89\x0e") if protected else (b"\x66\xa3", b"\x66\x89\x1e", b"\x66\x89\x0e")
        for prefix, offset in zip(stores, (16, 20, 24)):
            code.extend(prefix)
            address(("data", 8 + index * RECORD_SIZE + offset))
        code.extend(b"\x9c\x58\x67\xa3" if protected else b"\x66\x9c\x66\x58\x66\xa3")  # PUSHFD, POP EAX, store
        address(("data", 8 + index * RECORD_SIZE + 28))

    if protected:
        code.extend(b"\xea")  # Switch to a 16-bit protected code segment before clearing PE
        wide_relocations.append((len(code), ("exit16", 0)))
        code.extend(b"\0\0\0\0\x18\x00")
        label("exit16")
        if page_fault:
            code.extend(b"\x66\xa1")
            address(("old_cr0", 0))
            code.extend(b"\x0f\x22\xc0\x66\xa1")  # Restore CR0, then CR3
            address(("old_cr3", 0))
            code.extend(b"\x0f\x22\xd8")
        elif paging:
            code.extend(b"\x0f\x20\xc0\x66\x25\xff\xff\xff\x7f\x0f\x22\xc0\x66\xa1")
            address(("old_cr3", 0))
            code.extend(b"\x0f\x22\xd8")  # Restore CR3 with paging disabled
        code.extend(b"\x0f\x20\xc0\x24\xfe\x0f\x22\xc0\xea")  # Clear PE; far jump
        address(("real_entry", 0))
        label("real_segment")
        code.extend(b"\0\0")
        label("real_entry")
        code.extend(b"\x8c\xc8\x8e\xd8\x8e\xc0\x8e\xd0\x66\x0f\x01\x16")  # Restore segments and GDTR
        address(("old_gdtr", 0))
        if page_fault:
            code.extend(b"\x66\x0f\x01\x1e")  # Restore IDTR
            address(("old_idtr", 0))
        code.extend(b"\x9d")  # Restore interrupt flag

    failures = []
    if identify:
        # Toggle EFLAGS.ID before executing CPUID; early 486s lack the instruction.
        code.extend(bytes.fromhex("66 9c 66 58 66 89 c1 66 35 00 00 20 00 66 50 66 9d "
                                  "66 9c 66 58 66 31 c8 66 51 66 9d 66 a9 00 00 20 00 74 00"))
        no_cpuid = len(code) - 1
        code.extend(bytes.fromhex("66 31 c0 0f a2 66 c7 06"))
        address(("id_record", 8))
        code.extend(bytes.fromhex("01 00 00 00 66 89 1e"))
        address(("id_record", 12))  # EBX, EDX, ECX form the vendor string
        code.extend(bytes.fromhex("66 89 16"))
        address(("id_record", 16))
        code.extend(bytes.fromhex("66 89 0e"))
        address(("id_record", 20))
        code.extend(bytes.fromhex("66 83 f8 01 72 00"))
        no_leaf_one = len(code) - 1
        code.extend(bytes.fromhex("66 b8 01 00 00 00 0f a2 66 a3"))
        address(("id_record", 24))
        code.extend(bytes.fromhex("66 89 16"))
        address(("id_record", 28))
        for position in (no_cpuid, no_leaf_one):
            code[position] = len(code) - position - 1
    outputs = [("name", "data", len(data))]
    if identify:
        outputs.append(("id_name", "id_record", 32))
    if page_fault:
        outputs.append(("pf_name", "saved_pf_record" if page_fault_read else "pf_record", 26))
    if page_fault_read:
        outputs.append(("pn_name", "pf_record", 26))
    for name, buffer, length in outputs:
        code.extend(b"\xb4\x3c\x31\xc9\xba")  # Create output file
        address((name, 0))
        code.extend(b"\xcd\x21\x72\x00")
        failures.append(len(code) - 1)
        code.extend(b"\x89\xc3\xb4\x40\xb9" + struct.pack("<H", length) + b"\xba")
        address((buffer, 0))
        code.extend(b"\xcd\x21\x72\x00")
        failures.append(len(code) - 1)
        code.extend(b"\x3d" + struct.pack("<H", length) + b"\x75\x00")  # Reject a short write
        failures.append(len(code) - 1)
        code.extend(b"\xb4\x3e\xcd\x21\x72\x00")
        failures.append(len(code) - 1)
    code.extend(b"\xb8\x00\x4c\xcd\x21")
    fail = len(code)
    code.extend(b"\xb8\x01\x4c\xcd\x21")
    for position in failures:
        code[position] = fail - position - 1
    if page_fault:
        label("page_fault_handler")
        code.extend(b"\x50\x8b\x44\x24\x04\x67\xa3")  # Error code
        address(("pf_record", 8))
        code.extend(b"\x0f\x20\xd0\x67\xa3")  # CR2
        address(("pf_record", 12))
        code.extend(b"\x8b\x44\x24\x08\x67\xa3")  # Faulting EIP
        address(("pf_record", 16))
        code.extend(b"\x67\xff\x06")  # Count faults
        address(("pf_record", 20))
        code.extend(b"\x83\x44\x24\x08\x03\x58\x83\xc4\x04\xcf")  # Skip the 3-byte store; IRETD
    data_start = 0x100 + len(code)
    name_start = data_start + len(data)
    starts = {"data": data_start, "name": name_start, "scratch": name_start + len(b"I486V1.DAT\0")}
    extra = bytearray()
    if protected:
        starts["gdt"] = starts["scratch"] + 4
        extra.extend(bytes(8) + bytes.fromhex("ff ff 00 00 00 9a 40 00 ff ff 00 00 00 92 00 00 ff ff 00 00 00 9a 00 00"))
        starts["gdtr"] = starts["gdt"] + len(extra)
        extra.extend(struct.pack("<H", 31) + bytes(4))
        starts["old_gdtr"] = starts["gdt"] + len(extra)
        extra.extend(bytes(6))
        if paging:
            starts["page_directory"] = starts["gdt"] + len(extra)
            extra.extend(bytes(4))
            starts["old_cr3"] = starts["gdt"] + len(extra)
            extra.extend(bytes(4) + b"I486PG")
            starts["page_buffer"] = starts["gdt"] + len(extra)
            extra.extend(bytes(8192 + 4095 + (4096 if page_fault else 0)))
        if page_fault:
            starts["target_offset"] = starts["gdt"] + len(extra)
            extra.extend(bytes(2))
            starts["old_cr0"] = starts["gdt"] + len(extra)
            extra.extend(bytes(4))
            starts["idt"] = starts["gdt"] + len(extra)
            extra.extend(bytes(14 * 8))
            extra.extend(struct.pack("<HHBBH", labels["page_fault_handler"], 8, 0, 0x8e, 0))
            starts["idtr"] = starts["gdt"] + len(extra)
            extra.extend(struct.pack("<H", 15 * 8 - 1) + bytes(4))
            starts["old_idtr"] = starts["gdt"] + len(extra)
            extra.extend(bytes(6))
            starts["pf_name"] = starts["gdt"] + len(extra)
            extra.extend(b"I486PF.DAT\0")
            starts["pf_record"] = starts["gdt"] + len(extra)
            extra.extend(b"I486PF" + struct.pack("<H", 1) + bytes(18))
            if page_fault_read:
                starts["saved_pf_record"] = starts["gdt"] + len(extra)
                extra.extend(bytes(26))
                starts["pn_name"] = starts["gdt"] + len(extra)
                extra.extend(b"I486PN.DAT\0")
    if identify:
        end = starts["scratch"] + 4 + len(extra)
        starts["id_name"] = end
        extra.extend(b"I486ID.DAT\0")
        starts["id_record"] = end + len(b"I486ID.DAT\0")
        extra.extend(b"I486ID" + struct.pack("<H", 1) + bytes(24))
    starts.update(labels)
    for position, (target, offset) in relocations:
        struct.pack_into("<H", code, position, starts[target] + offset)
    for position, (target, offset) in wide_relocations:
        struct.pack_into("<I", code, position, starts[target] + offset)
    result = code + data + b"I486V1.DAT\0" + bytes(4) + extra
    if len(result) > 0xff00:
        raise ValueError("COM program exceeds one segment")
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--width", type=int, choices=WIDTH_OPS, default=32)
    parser.add_argument("--protected", action="store_true", help="run cases in a 32-bit protected code segment")
    parser.add_argument("--paging", action="store_true", help="run protected cases with identity paging")
    parser.add_argument("--page-fault", action="store_true", help="also capture a supervisor write-protection page fault")
    parser.add_argument("--page-fault-read", action="store_true", help="also capture a non-present page read")
    parser.add_argument("--aliases", action="store_true", help="capture overlapping register operands")
    parser.add_argument("--identify", action="store_true", help="also save CPU identification to I486ID.DAT")
    args = parser.parse_args()
    args.output.write_bytes(build(args.width, args.protected, args.paging, args.page_fault, args.page_fault_read, args.aliases, args.identify))
