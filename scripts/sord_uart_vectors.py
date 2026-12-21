"""Logical UART frames for diagnostics, independent of RS-232 voltage levels."""

PAYLOAD = (0x00, 0x55, 0x2a, 0x7f, 0x0d, 0x0a, 0x1b)


def uart_bits(value, width=8, parity=None, stop=1):
    if width not in (5, 6, 7, 8) or stop not in (1, 2) or parity not in (None, "even", "odd"):
        raise ValueError("Invalid UART format")
    if not 0 <= value < 1 << width:
        raise ValueError("Data exceeds UART width")
    bits = [(value >> i) & 1 for i in range(width)]
    check = [] if parity is None else [(sum(bits) & 1) ^ (parity == "odd")]
    return [0, *bits, *check, *([1] * stop)]


def decode_bits(bits, width=8, parity=None, stop=1):
    uart_bits(0, width, parity, stop)  # Validate the format.
    size = 1 + width + (parity is not None) + stop
    if len(bits) != size or any(bit not in (0, 1) for bit in bits) or bits[0] != 0:
        raise ValueError("Invalid UART frame")
    value = sum(bit << i for i, bit in enumerate(bits[1:1+width]))
    expected = uart_bits(value, width, parity, stop)
    return {"byte": value, "parity_error": parity is not None and bits[1+width] != expected[1+width],
            "framing_error": bits[-stop:] != [1] * stop}


def vectors():
    result = []
    for name, width, parity, mode, divisor, payload in (
            ("7E1", 7, "even", 0x7a, 16, PAYLOAD),
            ("8N1", 8, None, 0x4d, 1, (*PAYLOAD, 0xaa, 0xff))):
        for value in payload:
            result.append({"format": name, "mode": mode, "divisor": divisor, "byte": value,
                           "bits": uart_bits(value, width, parity), "width": width, "parity": parity})
    return result
