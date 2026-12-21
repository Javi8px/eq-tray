"""Make the Inno Setup wizard images from a light-mode copy of the app icon."""
import struct
from PIL import Image

SRC = 'src/EQTray/Assets/app.png'
# Inno fills a transparent wizard image with black, so both use a solid background.
SMALL = ('installer/assets/wizard-small.bmp', 58, 58, 44, (255, 255, 255, 255))
# Inno does not blend the big image, so it needs the wizard background colour.
BIG = ('installer/assets/wizard.bmp', 164, 314, 120, (226, 226, 226, 255))   # light grey

TILE = (243, 243, 243, 255)
BARS = (30, 30, 30, 255)


def light_icon(path, tile_colour=TILE):
    """Same shape as the dark app icon, with a light tile and dark bars."""
    src = Image.open(path).convert('RGBA')
    alpha = src.split()[3]
    lum = src.convert('L')
    # 60 and below is the dark tile, 200 and above is the white bar.
    bars = lum.point(lambda v: 0 if v <= 60 else (255 if v >= 200 else int((v - 60) * 255 / 140)))
    tile = Image.new('RGBA', src.size, tile_colour)
    out = Image.composite(Image.new('RGBA', src.size, BARS), tile, bars)
    out.putalpha(alpha)
    return out


def write_bmp(path, canvas):
    w, h = canvas.size
    pixels = canvas.load()
    rows = []
    for y in range(h - 1, -1, -1):           # BMP rows go from bottom to top
        row = bytearray()
        for x in range(w):
            r, g, b, a = pixels[x, y]
            row += struct.pack('<BBBB', b, g, r, a)
        rows.append(bytes(row))
    data = b''.join(rows)

    # BITMAPFILEHEADER
    file_header = struct.pack('<2sIHHI', b'BM', 14 + 108 + len(data), 0, 0, 14 + 108)

    # BITMAPV4HEADER with BI_BITFIELDS and an alpha mask
    info = struct.pack('<IiiHHIIiiII', 108, w, h, 1, 32, 3, len(data), 0, 0, 0, 0)
    masks = struct.pack('<IIII', 0x00FF0000, 0x0000FF00, 0x000000FF, 0xFF000000)
    cstype = struct.pack('<I', 0x73524742)       # LCS_sRGB
    endpoints = struct.pack('<9i', *([0] * 9))
    gamma = struct.pack('<3I', 0, 0, 0)
    info_header = info + masks + cstype + endpoints + gamma
    assert len(info_header) == 108, len(info_header)

    with open(path, 'wb') as f:
        f.write(file_header + info_header + data)

    back = Image.open(path)
    print('wrote', path, back.mode, back.size, 'corner', back.getpixel((0, 0)))


src = light_icon(SRC)
src.save('installer/assets/app-light.png')

for path, w, h, icon_size, background in (SMALL, BIG):
    # The small image keeps only the outline: white tile on the white header.
    icon = (light_icon(SRC, (255, 255, 255, 255)) if path == SMALL[0] else src)
    icon = icon.resize((icon_size, icon_size), Image.LANCZOS)
    canvas = Image.new('RGBA', (w, h), background)
    canvas.paste(icon, ((w - icon_size) // 2, (h - icon_size) // 2), icon)
    write_bmp(path, canvas)
