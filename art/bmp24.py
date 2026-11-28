"""Convert a 32-bit BMP to a plain 24-bit BMP (Windows Installer dialogs ignore alpha)."""
import struct, sys
def convert(src, dst):
    b = open(src, "rb").read()
    off = struct.unpack_from("<I", b, 10)[0]
    w, h = struct.unpack_from("<ii", b, 18)
    bpp = struct.unpack_from("<H", b, 28)[0]
    assert bpp == 32, bpp
    bottom_up = h > 0; h = abs(h)
    rows = [b[off + y*w*4: off + (y+1)*w*4] for y in range(h)]
    if not bottom_up: rows.reverse()          # write bottom-up
    stride = (w*3 + 3) & ~3
    data = bytearray()
    for r in rows:
        line = bytearray()
        for x in range(w):
            B, G, R, A = r[4*x:4*x+4]
            # composite on white in case of transparency
            a = A / 255
            line += bytes(round(c*a + 255*(1-a)) for c in (B, G, R))
        data += line + b"\0" * (stride - w*3)
    hdr = struct.pack("<2sIHHI", b"BM", 54 + len(data), 0, 0, 54)
    info = struct.pack("<IiiHHIIiiII", 40, w, h, 1, 24, 0, len(data), 2835, 2835, 0, 0)
    open(dst, "wb").write(hdr + info + data)
for s, d in zip(sys.argv[1::2], sys.argv[2::2]): convert(s, d); print(d)
