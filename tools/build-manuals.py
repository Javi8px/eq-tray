"""Print the light and the dark manual from docs/manual/manual.html."""
import pathlib
import shutil
import subprocess
import tempfile
import time

import pymupdf

ROOT = pathlib.Path(__file__).resolve().parents[1]
SRC = ROOT / 'docs' / 'manual' / 'manual.html'
DARK_SRC = ROOT / 'docs' / 'manual' / 'manual-dark.html'
TMP = pathlib.Path('C:/temp/manual-build.pdf')
OUT = ROOT / 'docs'
CHROME = r'C:\Program Files\Google\Chrome\Application\chrome.exe'
SHEET = (16 / 255, 16 / 255, 16 / 255)

html = SRC.read_text(encoding='utf-8')
dark = (html
        .replace('<html lang="en">', '<html lang="en" class="dark">')
        .replace('<body>', '<body class="dark">')
        .replace('src="img/00-icon.png"', 'src="img/00-icon-dark.png"'))
# The dark manual uses the dark-mode screenshots. The light/dark comparison in chapter 8
# keeps its light panel on purpose.
for light_name, dark_name in (
    ('10-panel.png', '10-panel-dark.png'),
    ('13-presets.png', '13-presets-dark.png'),
    ('12-panel-off.png', '12-panel-off-dark.png'),
    ('11-settings-menu.png', '11-settings-menu-dark.png'),
):
    dark = dark.replace(f'src="img/{light_name}"', f'src="img/{dark_name}"')
DARK_SRC.write_text(dark, encoding='utf-8')


def print_pdf(page: pathlib.Path, name: str, black_pages: bool = False) -> None:
    """Print one manual. Chrome can exit before it writes the file, so the file is polled."""
    TMP.unlink(missing_ok=True)
    profile = tempfile.mkdtemp(dir='C:/temp', prefix='chrome-print-')
    subprocess.run([
        CHROME, '--headless=new', '--disable-gpu', '--no-pdf-header-footer',
        f'--user-data-dir={pathlib.Path(profile).as_posix()}',
        f'--print-to-pdf={TMP.as_posix()}', page.as_uri(),
    ], check=True, capture_output=True)
    for _ in range(40):
        if TMP.exists() and TMP.stat().st_size > 0:
            break
        time.sleep(0.5)
    else:
        raise RuntimeError(f'no PDF for {name}')

    source = TMP
    if black_pages:
        # Chrome paints the body background only inside the margins, so the rest of
        # each page gets the same dark sheet, behind the text.
        dark_pdf = TMP.with_name('manual-build-dark.pdf')
        doc = pymupdf.open(TMP)
        for p in doc:
            # Slightly larger than the page, so no white edge can stay visible.
            box = pymupdf.Rect(-12, -12, p.rect.width + 12, p.rect.height + 12)
            p.draw_rect(box, color=None, fill=SHEET, overlay=False)
        doc.save(dark_pdf)
        doc.close()

        # Every page must be black at the corners.
        check = pymupdf.open(dark_pdf)
        for i, p in enumerate(check):
            pix = p.get_pixmap(dpi=24)
            for x, y in ((1, 1), (pix.width - 2, 1), (1, pix.height - 2),
                         (pix.width - 2, pix.height - 2)):
                if pix.pixel(x, y) != (16, 16, 16):
                    raise RuntimeError(f'page {i + 1} is not black at {x},{y}: {pix.pixel(x, y)}')
        check.close()
        source = dark_pdf

    target = OUT / name
    for _ in range(10):
        try:
            shutil.copyfile(source, target)
            print(f'{name}: {target.stat().st_size} bytes')
            return
        except PermissionError:
            print(f'{name} is open in another program, waiting')
            time.sleep(2)
    print(f'{name}: locked, the new PDF is at {TMP}')


print_pdf(SRC, 'EQ Tray Manual Light-readable.pdf')
print_pdf(DARK_SRC, 'EQ Tray Manual Dark-readable.pdf', black_pages=True)
