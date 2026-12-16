"""Redraw the version text on the installer side panel as V1.10.0 (24-bit BMP edit, no Pixel Art Studio needed)."""
import struct, sys
p = sys.argv[1]; b = bytearray(open(p, "rb").read())
off = struct.unpack_from("<I", b, 10)[0]; w, h = struct.unpack_from("<ii", b, 18); stride = (w*3+3) & ~3
GOLD = (0x30, 0xD8, 0xF8)                      # BGR of #F8D830
def px(x, y): return off + (h-1-y)*stride + x*3
GLYPHS = {"V": ["#.#", "#.#", "#.#", "#.#", ".#."], "1": [".#.", "##.", ".#.", ".#.", "###"],
          "2": ["###", "..#", "###", "#..", "###"], "3": ["###", "..#", "###", "..#", "###"],
          "4": ["#.#", "#.#", "###", "..#", "..#"],
          "0": ["###", "#.#", "#.#", "#.#", "###"], ".": ["...", "...", "...", "...", ".#."]}
text = sys.argv[2] if len(sys.argv) > 2 else "V1.10.0"
x0, y0 = 18, 288
for y in range(y0, y0 + 5):                    # clear the old text: gold back to the background a few rows below
    for x in range(x0 - 1, x0 + 4 * len(text) + 8):
        if tuple(b[px(x, y):px(x, y)+3]) == GOLD: b[px(x, y):px(x, y)+3] = b[px(x, y+7):px(x, y+7)+3]
for i, ch in enumerate(text):
    for dy, row in enumerate(GLYPHS[ch]):
        for dx, c in enumerate(row):
            if c == "#": o = px(x0 + 4*i + dx, y0 + dy); b[o:o+3] = bytes(GOLD)
open(p, "wb").write(b)
print("\n".join("".join("#" if tuple(b[px(x,y):px(x,y)+3]) == GOLD else "." for x in range(16, 50)) for y in range(287, 294)))
