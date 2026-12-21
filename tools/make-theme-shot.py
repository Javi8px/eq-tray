"""Make the clean English theme screenshot for the manual.

The raw screenshot of the Windows Settings Colours page and the EQ Tray panel is edited:
- the account profile block is removed;
- pinned taskbar programs on the left are removed, the system tray on the right stays;
- the Dutch Settings labels are replaced with English labels in the same place and style.
"""
import argparse
import pathlib

import numpy as np
from PIL import Image, ImageDraw, ImageFont

FONT = 'C:/Windows/Fonts/SegUIVar.ttf'
SCALE = 4
PAD = 12  # pixels at 4x; 3 pixels at 1x


def make_font(variation: str, size: int):
    font = ImageFont.truetype(FONT, size * SCALE)
    font.set_variation_by_name(variation)
    return font


def draw_text_ink(arr: np.ndarray, x: int, y: int, text: str, variation: str,
                  size: int, color: tuple[int, int, int]) -> int:
    """Draw text with its ink top-left at (x, y). Returns the ink width."""
    font = make_font(variation, size)
    bbox = font.getbbox(text)
    raw_w = bbox[2] - bbox[0] + 2 * PAD
    raw_h = bbox[3] - bbox[1] + 2 * PAD
    w = ((raw_w + SCALE - 1) // SCALE) * SCALE
    h = ((raw_h + SCALE - 1) // SCALE) * SCALE
    layer = Image.new('L', (w, h), 0)
    ImageDraw.Draw(layer).text((PAD - bbox[0], PAD - bbox[1]), text, font=font, fill=255)
    small = layer.resize((w // SCALE, h // SCALE), Image.Resampling.LANCZOS)
    alpha = np.asarray(small, dtype=np.float32) / 255.0
    px = x - PAD // SCALE
    py = y - PAD // SCALE
    th, tw = alpha.shape
    region = arr[py:py + th, px:px + tw].astype(np.float32)
    a = alpha[:, :, None]
    arr[py:py + th, px:px + tw] = np.clip(
        region * (1 - a) + np.array(color, dtype=np.float32) * a + 0.5, 0, 255).astype(np.uint8)
    return (bbox[2] - bbox[0]) // SCALE


def draw_chevron(arr: np.ndarray, x: int, y_center: int, height: int, color: tuple[int, int, int]) -> None:
    """Draw a thin right-pointing chevron, like the breadcrumb separator."""
    w = 5 * SCALE
    h = (height + 4) * SCALE
    layer = Image.new('L', (w + 2 * SCALE, h + 2 * SCALE), 0)
    d = ImageDraw.Draw(layer)
    x0 = SCALE
    y0 = 2 * SCALE
    xm = x0 + 4 * SCALE
    ym = y0 + (height * SCALE) // 2
    y1 = y0 + height * SCALE
    d.line([(x0, y0), (xm, ym), (x0, y1)], fill=255, width=int(1.4 * SCALE), joint='curve')
    layer = layer.resize((layer.width // SCALE, layer.height // SCALE), Image.Resampling.LANCZOS)
    alpha = np.asarray(layer, dtype=np.float32) / 255.0
    px = x - 1
    py = y_center - height // 2 - 2
    th, tw = alpha.shape
    region = arr[py:py + th, px:px + tw].astype(np.float32)
    a = alpha[:, :, None]
    arr[py:py + th, px:px + tw] = np.clip(
        region * (1 - a) + np.array(color, dtype=np.float32) * a + 0.5, 0, 255).astype(np.uint8)


def replace_text(arr: np.ndarray, ox: int, oy: int, sx0: int, sy0: int, sx1: int, sy1: int,
                 new_text: str, variation: str, size: int, fill_pad: int = 3,
                 align: str = 'left') -> None:
    """Replace the text ink in a screen-coordinate region with new_text."""
    x0, x1 = sx0 - ox, sx1 - ox
    y0, y1 = sy0 - oy, sy1 - oy
    crop = arr[y0:y1, x0:x1]
    colors, counts = np.unique(crop.reshape(-1, 3), axis=0, return_counts=True)
    bg = colors[counts.argmax()]
    diff = np.abs(crop.astype(int) - bg.astype(int)).max(axis=2)
    mask = diff > 22
    ys, xs = np.where(mask)
    if len(xs) == 0:
        raise RuntimeError(f'no text found at {sx0},{sy0},{sx1},{sy1}')
    l, t, r, b = int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max())

    # Text colour: the pixels that differ most from the background.
    pixels = crop[mask].astype(int)
    distances = np.abs(pixels - bg.astype(int)).max(axis=1)
    core = pixels[distances >= distances.max() * 0.8]
    color = tuple(int(v) for v in np.median(core, axis=0))

    fx0 = max(0, l - fill_pad)
    fy0 = max(0, t - fill_pad)
    fx1 = min(crop.shape[1] - 1, r + fill_pad)
    fy1 = min(crop.shape[0] - 1, b + fill_pad)
    arr[y0 + fy0:y0 + fy1 + 1, x0 + fx0:x0 + fx1 + 1] = bg

    font = make_font(variation, size)
    bbox = font.getbbox(new_text)
    ink_w = (bbox[2] - bbox[0]) // SCALE
    ink_x = x0 + l
    if align == 'right':
        ink_x = x0 + r - ink_w + 1
    draw_text_ink(arr, ink_x, y0 + t, new_text, variation, size, color)


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument('raw', type=pathlib.Path)
    parser.add_argument('out', type=pathlib.Path)
    parser.add_argument('--origin', default='1799,408')
    parser.add_argument('--mode', choices=['light', 'dark'], default='light')
    args = parser.parse_args()

    ox, oy = (int(v) for v in args.origin.split(','))
    image = Image.open(args.raw).convert('RGB')
    arr = np.asarray(image).copy()

    # 1. Remove the profile block (logo, name, email) from the left navigation pane.
    nav_bg = arr[556 - oy, 2050 - ox]
    arr[470 - oy:564 - oy, 1826 - ox:2119 - ox] = nav_bg

    # 2. Remove the pinned taskbar programs on the left. Copy a clean strip of the taskbar.
    tray_start = 3190
    clean_x = 2900 - ox
    strip = arr[1392 - oy:1440 - oy, clean_x:clean_x + 1]
    arr[1392 - oy:1440 - oy, 0:tray_start - ox] = strip

    # 3. Navigation labels.
    nav_rows = [
        (568, 'Startpagina', 'Home'),
        (608, 'Systeem', 'System'),
        (648, 'Bluetooth en apparaten', 'Bluetooth & devices'),
        (688, 'Netwerk en internet', 'Network & internet'),
        (728, 'Persoonlijke instellingen', 'Personalisation'),
        (768, 'Apps', 'Apps'),
        (808, 'Accounts', 'Accounts'),
        (848, 'Tijd en taal', 'Time & language'),
        (888, 'Gaming', 'Gaming'),
        (928, 'Toegankelijkheid', 'Accessibility'),
        (968, 'Privacy en beveiliging', 'Privacy & security'),
        (1008, 'Windows Update', 'Windows Update'),
    ]
    for row_y, _old, new in nav_rows:
        replace_text(arr, ox, oy, 1879, row_y + 1, 2112, row_y + 35, new, 'Regular', 14, fill_pad=2)

    # 4. Window title and search placeholder.
    replace_text(arr, ox, oy, 1870, 438, 1975, 463, 'Settings', 'Regular', 12, fill_pad=2)
    replace_text(arr, ox, oy, 2198, 438, 2350, 464, 'Find a setting', 'Regular', 14, fill_pad=2)

    # 5. Breadcrumb heading. Draw both parts again, closer together, with a new chevron.
    head_crop = arr[478 - oy:525 - oy, 2140 - ox:2635 - ox]
    head_colors, head_counts = np.unique(head_crop.reshape(-1, 3), axis=0, return_counts=True)
    main_bg = head_colors[head_counts.argmax()]
    head_mask = np.abs(head_crop.astype(int) - main_bg.astype(int)).max(axis=2) > 22
    head_pix = head_crop[head_mask].astype(int)
    head_dist = np.abs(head_pix - main_bg.astype(int)).max(axis=1)
    head_core = head_pix[head_dist >= head_dist.max() * 0.8]
    heading_color = tuple(int(v) for v in np.median(head_core, axis=0))
    arr[478 - oy:525 - oy, 2140 - ox:2635 - ox] = main_bg
    w1 = draw_text_ink(arr, 2148 - ox, 489 - oy, 'Personalisation', 'Semibold Text', 28, heading_color)
    arrow_x = 2148 + w1 + 14 - ox
    chevron_color = (90, 90, 90) if args.mode == 'light' else (160, 160, 160)
    draw_chevron(arr, arrow_x, 499 - oy, 11, chevron_color)
    draw_text_ink(arr, arrow_x + 5 + 11, 489 - oy, 'Colours', 'Semibold Text', 28, heading_color)

    # 6. Settings rows.
    replace_text(arr, ox, oy, 2200, 669, 2350, 693, 'Choose your mode', 'Semibold Text', 14)
    replace_text(arr, ox, oy, 2200, 689, 2700, 712,
                 'Change the colours that appear in Windows and your apps', 'Regular', 12)
    replace_text(arr, ox, oy, 2200, 742, 2420, 766, 'Transparency effects', 'Semibold Text', 14)
    replace_text(arr, ox, oy, 2200, 767, 2600, 784,
                 'Windows and surfaces appear translucent.', 'Regular', 12)
    replace_text(arr, ox, oy, 2900, 748, 2932, 776, 'Off', 'Regular', 14, fill_pad=2)
    replace_text(arr, ox, oy, 2200, 820, 2360, 848, 'Accent colour', 'Semibold Text', 14)
    replace_text(arr, ox, oy, 2200, 876, 2360, 901, 'Recent colours', 'Regular', 14)
    replace_text(arr, ox, oy, 2200, 982, 2360, 1005, 'Windows colours', 'Regular', 14)

    # 7. Dropdown values.
    if args.mode == 'light':
        replace_text(arr, ox, oy, 2850, 674, 2921, 702, 'Light', 'Regular', 14, fill_pad=2)
    else:
        replace_text(arr, ox, oy, 2850, 674, 2921, 702, 'Dark', 'Regular', 14, fill_pad=2)
    replace_text(arr, ox, oy, 2825, 820, 2910, 849, 'Manual', 'Regular', 14, fill_pad=2)

    result = Image.fromarray(arr, 'RGB')
    result.save(args.out)
    print(f'{args.out}: {result.size}, {args.out.stat().st_size} bytes')


if __name__ == '__main__':
    main()
