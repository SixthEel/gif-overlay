#!/usr/bin/env python3
"""Generate a small, valid, animated GIF for verifying the app.

Writes no dependencies: the GIF is assembled byte by byte, including a correct
LZW stream (a CLEAR code is re-emitted before the code width would grow, which
keeps every code exactly 9 bits wide).

Usage: python3 make_fixture_gif.py <output.gif> [width] [height] [frame_count]
"""

import struct
import sys

BLOCK_TERMINATOR = b"\x00"


def lzw_encode(indices: list[int], min_code_size: int = 8) -> bytes:
    """Encode colour indices with periodic CLEAR codes so the code width never grows."""
    clear_code = 1 << min_code_size
    end_code = clear_code + 1
    code_width = min_code_size + 1

    # After a CLEAR the next free dictionary entry is end_code + 1. The width would grow once
    # it reaches (1 << code_width), so reset well before that.
    literals_per_group = (1 << code_width) - end_code - 4

    codes: list[int] = []
    since_clear = 0

    codes.append(clear_code)
    for value in indices:
        if since_clear == literals_per_group:
            codes.append(clear_code)
            since_clear = 0
        codes.append(value)
        since_clear += 1
    codes.append(end_code)

    return pack_codes(codes, code_width)


def pack_codes(codes: list[int], code_width: int) -> bytes:
    """Pack fixed-width codes LSB-first, as GIF requires."""
    out = bytearray()
    accumulator = 0
    bits = 0

    for code in codes:
        accumulator |= code << bits
        bits += code_width
        while bits >= 8:
            out.append(accumulator & 0xFF)
            accumulator >>= 8
            bits -= 8

    if bits:
        out.append(accumulator & 0xFF)

    return bytes(out)


def sub_blocks(data: bytes) -> bytes:
    """Wrap data in GIF sub-blocks (max 255 bytes each) plus a terminator."""
    out = bytearray()
    for start in range(0, len(data), 255):
        chunk = data[start:start + 255]
        out.append(len(chunk))
        out += chunk
    out += BLOCK_TERMINATOR
    return bytes(out)


def build_gif(width: int, height: int, frame_count: int, delay_cs: int = 20) -> bytes:
    # A 256-entry global colour table keeps the LZW minimum code size at a canonical 8.
    palette = bytearray()
    for i in range(256):
        palette += bytes((i, 255 - i, (i * 7) % 256))

    header = b"GIF89a"

    # Logical screen descriptor: global table present, 8-bit colour resolution, 256 entries.
    packed = 0x80 | 0x70 | 0x07
    screen = struct.pack("<HHBBB", width, height, packed, 0, 0)

    # Netscape 2.0 application extension: loop forever.
    loop = b"\x21\xFF\x0BNETSCAPE2.0\x03\x01\x00\x00" + BLOCK_TERMINATOR

    # Each frame is a single solid colour, so consecutive rendered frames differ measurably.
    pixel_value = 1
    frames = bytearray()

    for _ in range(frame_count):
        # Graphic control extension: disposal = 1 (leave in place), no transparency.
        frames += b"\x21\xF9\x04" + bytes((0x04,)) + struct.pack("<H", delay_cs) + b"\x00\x00"

        # Image descriptor: full frame, no local colour table, not interlaced.
        frames += b"\x2C" + struct.pack("<HHHHB", 0, 0, width, height, 0)

        indices = [pixel_value] * (width * height)
        frames += bytes((8,)) + sub_blocks(lzw_encode(indices))
        pixel_value = pixel_value % 255 + 1

    return header + screen + bytes(palette) + loop + bytes(frames) + b"\x3B"


def main() -> int:
    if len(sys.argv) < 2:
        print(__doc__)
        return 2

    output = sys.argv[1]
    width = int(sys.argv[2]) if len(sys.argv) > 2 else 40
    height = int(sys.argv[3]) if len(sys.argv) > 3 else 24
    frame_count = int(sys.argv[4]) if len(sys.argv) > 4 else 3

    data = build_gif(width, height, frame_count)
    with open(output, "wb") as handle:
        handle.write(data)

    print(f"wrote {output}: {width}x{height}, {frame_count} frames, {len(data)} bytes")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
