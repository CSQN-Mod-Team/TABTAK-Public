# Packs one square picture into a classic ICO, scaled down to each size: every size as a 32-bit BMP with its
# 1-bit AND mask. Pillow's ICO writer leaves the mask out (Mono's Icon reader rejects that) and PNG
# entries break Mono too; this form opens everywhere (Explorer, WinForms, Mono, the Field Tablet).
# usage: python3 pack_ico.py <picture.png> <out.ico>
import struct, sys
from PIL import Image

src, ico = Image.open(sys.argv[1]).convert("RGBA"), sys.argv[2]
sizes = [s for s in (16, 20, 24, 32, 40, 48, 64, 128, 256) if s <= src.width]  # never enlarged
blobs = []
for s in sizes:
    im = src if s == src.width else src.resize((s, s), Image.LANCZOS)
    px = im.load()
    xor = bytearray(); mask = bytearray(); mrow = ((s + 31) // 32) * 4
    for y in range(s - 1, -1, -1):  # bottom-up rows
        bits = bytearray(mrow)
        for x in range(s):
            r, g, b, a = px[x, y]
            xor += bytes((b, g, r, a))
            if a == 0:
                bits[x // 8] |= 0x80 >> (x % 8)
        mask += bits
    hdr = struct.pack("<IiiHHIIiiII", 40, s, s * 2, 1, 32, 0, len(xor) + len(mask), 0, 0, 0, 0)
    blobs.append(hdr + bytes(xor) + bytes(mask))
data = struct.pack("<HHH", 0, 1, len(sizes))
off = 6 + 16 * len(sizes)
for s, bl in zip(sizes, blobs):
    data += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(bl), off)
    off += len(bl)
data += b"".join(blobs)
with open(ico, "wb") as f:
    f.write(data)
print("ico sizes:", sorted(Image.open(ico).info["sizes"]), len(data), "bytes")
