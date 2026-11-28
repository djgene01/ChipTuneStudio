"""Change the version digit on the installer side panel without Pixel Art Studio (24-bit BMP edit)."""
import struct, sys
p = sys.argv[1]; b = bytearray(open(p, "rb").read())
off = struct.unpack_from("<I", b, 10)[0]; w, h = struct.unpack_from("<ii", b, 18); stride = (w*3+3) & ~3
GOLD = (0x30, 0xD8, 0xF8)                      # BGR of #F8D830
def px(x, y): o = off + (h-1-y)*stride + x*3; return o
rows = ["".join("#" if tuple(b[px(x,y):px(x,y)+3]) == GOLD else "." for x in range(16, 44)) for y in range(287, 294)]
print("\n".join(rows))
if len(sys.argv) > 2:
    x0 = int(sys.argv[2]); glyph = ["#.#", "#.#", "###", "..#", "..#"]      # "4"
    for dy, r in enumerate(glyph):
        for dx, c in enumerate(r):
            y = 288 + dy; x = x0 + dx
            if c == "#": b[px(x,y):px(x,y)+3] = bytes(GOLD)
            elif tuple(b[px(x,y):px(x,y)+3]) == GOLD:
                b[px(x,y):px(x,y)+3] = b[px(x, y+7):px(x, y+7)+3]            # background from a few rows below
    open(p, "wb").write(b); print("patched at x", x0)
