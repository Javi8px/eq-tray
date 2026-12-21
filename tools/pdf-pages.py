import os
import pymupdf

pdf = r"C:\Projects\EQ Tray\docs\EQTray-Manual.pdf"
out = r"C:\Projects\EQ Tray\docs\manual\pages"
os.makedirs(out, exist_ok=True)

doc = pymupdf.open(pdf)
print("pages:", doc.page_count)
paths = []
for i, page in enumerate(doc):
    pix = page.get_pixmap(dpi=110)
    path = os.path.join(out, f"p{i + 1:02d}.png")
    pix.save(path)
    paths.append(path)

try:
    from PIL import Image

    images = [Image.open(path) for path in paths]
    width, height = images[0].size
    cols = 5
    rows = (len(images) + cols - 1) // cols
    scale = 0.42
    tw, th = int(width * scale), int(height * scale)
    sheet = Image.new("RGB", (cols * tw + (cols + 1) * 8, rows * th + (rows + 1) * 8), "#777777")
    for index, image in enumerate(images):
        resized = image.resize((tw, th), Image.LANCZOS)
        row, col = divmod(index, cols)
        sheet.paste(resized, (8 + col * (tw + 8), 8 + row * (th + 8)))
    sheet.save(os.path.join(out, "contact.png"))
    print("contact:", sheet.size)
except ImportError:
    print("no PIL")
