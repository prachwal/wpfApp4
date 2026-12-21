"""Synthetic SASI vectors for the current local 256-byte HDX transport."""

import hashlib

from mtx_hdx_diagnostics import cdb6, fixture_image


def sha256(data):
    return hashlib.sha256(data).hexdigest().upper()


def local_vectors():
    cases = []

    def case(name, blocks=3, writable=True):
        image = bytearray(fixture_image(blocks, 256, 0xe5, 17))
        item = {"name": name, "blocks": blocks, "block_size": 256, "fill": 0xe5, "seed": 17,
                "writable": writable, "steps": []}
        cases.append((item, image))
        return item, image

    def command(item, data):
        item["steps"].extend([{"op": "select"}, {"op": "cdb", "hex": data.hex()}])

    def read(item, data):
        item["steps"].append({"op": "read", "size": len(data), "sha256": sha256(data)})

    def finish(item, status=0):
        item["steps"].append({"op": "finish", "status": status, "message": 0})

    item, image = case("ready")
    command(item, bytes(6))
    finish(item)
    for name, lba in (("read_first", 0), ("read_last", 2)):
        item, image = case(name)
        command(item, cdb6(8, lba, 1))
        read(item, image[lba*256:(lba+1)*256])
        finish(item)
    item, image = case("write_readback")
    payload = fixture_image(1, 256, 0x5a, 99)
    command(item, cdb6(10, 2, 1))
    item["steps"].append({"op": "write", "hex": payload.hex()})
    image[512:768] = payload
    finish(item)
    command(item, cdb6(8, 2, 1))
    read(item, image[512:768])
    finish(item)
    for name, cdb, writable in (("past_end", cdb6(8, 3, 1), True),
                                ("lun", cdb6(8, 0, 1, 1), True),
                                ("write_protected", cdb6(10, 0, 1), False),
                                ("sense_unsupported", bytes([3, 0, 0, 0, 0, 0]), True),
                                ("format_unsupported", bytes([4, 0, 0, 0, 0, 0]), True)):
        item, image = case(name, writable=writable)
        command(item, cdb)
        finish(item, 2)
    item, image = case("count_zero_local", blocks=256)
    command(item, cdb6(8, 0, 256))
    read(item, image)
    finish(item)
    item, image = case("reset_command")
    item["steps"].extend([{"op": "select"}, {"op": "cdb", "hex": "0800"},
                          {"op": "reset"}, {"op": "idle"}])
    for interruption in ("reset", "restore"):
        item, image = case(interruption + "_write")
        if interruption == "restore":
            item["steps"].append({"op": "snapshot"})
        command(item, cdb6(10, 0, 1))
        item["steps"].extend([{"op": "write", "hex": "aabbcc"},
                              {"op": interruption}, {"op": "idle"}])
    for item, image in cases:
        item["final_image_sha256"] = sha256(image)
    return [item for item, _ in cases]
