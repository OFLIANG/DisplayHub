"""Export the LuminaGoGo logo to an XBM header for Adafruit_GFX.

The firmware uses a 1-bit bitmap. This script keeps the source artwork as SVG
so the logo can be regenerated crisply at any resolution.

Usage:
    python export_logo.py [logo.svg] [about_logo.h] [size]
"""
from __future__ import annotations

import io
import sys
from pathlib import Path

from PIL import Image

SIZE = 150
SVG = Path(__file__).with_name("luminagogo-logo.svg")
HEADER = Path(__file__).with_name("about_logo.h")


def render_svg(path: Path, size: int) -> Image.Image:
    import resvg_py

    png = resvg_py.svg_to_bytes(
        svg_path=str(path),
        width=size,
        height=size,
        background="black")
    return Image.open(io.BytesIO(png)).convert("L")


def export(svg: Path, header: Path, size: int = SIZE) -> None:
    image = render_svg(svg, size)
    stride = (size + 7) // 8
    rows: list[list[int]] = []
    for y in range(size):
        row = []
        for byte_index in range(stride):
            value = 0
            for bit in range(8):
                x = byte_index * 8 + bit
                if x < size and image.getpixel((x, y)) > 128:
                    # XBM / Adafruit_GFX uses MSB-first bits.
                    value |= 0x80 >> bit
            row.append(value)
        rows.append(row)

    lines = [
        "#pragma once",
        f"#define ABOUT_LOGO_WIDTH {size}",
        f"#define ABOUT_LOGO_HEIGHT {size}",
        "static const unsigned char aboutLogo[] PROGMEM = {",
    ]
    for row in rows:
        lines.append("  " + ", ".join(f"0x{value:02X}" for value in row) + ",")
    lines.append("};")
    header.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"Wrote {header} ({size}x{size}, stride {stride})")


if __name__ == "__main__":
    svg = Path(sys.argv[1]) if len(sys.argv) > 1 else SVG
    header = Path(sys.argv[2]) if len(sys.argv) > 2 else HEADER
    size = int(sys.argv[3]) if len(sys.argv) > 3 else SIZE
    export(svg, header, size)
