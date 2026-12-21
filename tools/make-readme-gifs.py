"""Build the two README demo GIFs (dark and light) from the release screenshots.

Each GIF shows the taskbar, the panel sliding up, the sliders page, the presets page
and back. The desktop around the panel and the taskbar stays transparent, so the GIF
sits on the GitHub page background.

Sources (440x440 RGBA cutouts in docs/img, taskbar starts at row 392):
  eq-tray-dark.png, eq-tray-presets-dark.png
  eq-tray-light.png, eq-tray-presets-light.png
"""
import pathlib

import numpy as np
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[1]
IMG = ROOT / 'docs' / 'img'

SIZE = 440
TASKBAR_TOP = 392
SLIDE_DISTANCE = 340  # pixels the panel moves during the slide


def load(name: str) -> np.ndarray:
    return np.array(Image.open(IMG / name).convert('RGBA'))


def panel_layer(src: np.ndarray, dy: int) -> np.ndarray:
    """Panel part of a shot, moved down by dy pixels and hidden below the taskbar."""
    layer = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
    top = src[:TASKBAR_TOP].astype(np.float32)
    if dy < TASKBAR_TOP:
        visible = min(TASKBAR_TOP - dy, TASKBAR_TOP)
        layer[dy:dy + visible] = top[:visible]
    return layer


def compose(taskbar: np.ndarray, src: np.ndarray, dy: int = 0):
    frame = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
    frame[:] = panel_layer(src, dy)
    frame[TASKBAR_TOP:] = taskbar[TASKBAR_TOP:]
    return frame


def blend(a, b, t: float):
    return a * (1.0 - t) + b * t


def ease_out(t: float) -> float:
    return 1.0 - (1.0 - t) ** 3


def build_frames(sliders: np.ndarray, presets: np.ndarray):
    taskbar = sliders.copy()
    closed = np.zeros((SIZE, SIZE, 4), dtype=np.float32)
    closed[TASKBAR_TOP:] = taskbar[TASKBAR_TOP:]
    panel_up = compose(taskbar, sliders)
    presets_up = compose(taskbar, presets)

    frames = []  # (float RGBA frame, duration in ms)

    # Panel closed: only the taskbar.
    frames.append((closed, 450))

    # Slide in from behind the taskbar.
    slide_in = 8
    for i in range(1, slide_in + 1):
        t = ease_out(i / slide_in)
        frames.append((compose(taskbar, sliders, int(round(SLIDE_DISTANCE * (1 - t)))), 35))

    # Hold the sliders page.
    frames.append((panel_up, 1300))

    # Cross-fade to the presets page.
    for i in range(1, 6):
        t = i / 5
        frames.append((blend(panel_up, presets_up, t), 45))

    # Hold the presets page.
    frames.append((presets_up, 1500))

    # Cross-fade back to the sliders page.
    for i in range(1, 6):
        t = i / 5
        frames.append((blend(presets_up, panel_up, t), 45))

    # Hold the sliders page again, then slide out.
    frames.append((panel_up, 900))
    slide_out = 6
    for i in range(1, slide_out + 1):
        t = ease_out(i / slide_out)
        frames.append((compose(taskbar, sliders, int(round(SLIDE_DISTANCE * t))), 35))
    frames.append((closed, 300))

    return [(np.clip(f, 0, 255).astype(np.uint8), d) for f, d in frames]


def shared_palette(frames) -> Image.Image:
    """One 255-colour palette for every frame, so colours do not flicker."""
    samples = []
    for f, _ in frames:
        mask = f[:, :, 3] >= 128
        rgb = f[mask][:, :3][::7]
        samples.append(rgb)
    pixels = np.concatenate(samples, axis=0)
    side = int(np.ceil(np.sqrt(len(pixels))))
    canvas = np.zeros((side * side, 3), dtype=np.uint8)
    canvas[:len(pixels)] = pixels
    canvas = canvas.reshape(side, side, 3)
    pal_img = Image.fromarray(canvas, 'RGB').quantize(colors=255, method=Image.Quantize.MEDIANCUT)
    return pal_img


def to_gif_frames(frames, palette: Image.Image):
    pal = palette.getpalette()[: 255 * 3] + [255, 0, 255]  # index 255 = transparent key
    pal_img = Image.new('P', (1, 1))
    pal_img.putpalette(pal)
    out = []
    for f, duration in frames:
        opaque = f[:, :, 3] >= 128
        rgb = Image.fromarray(f[:, :, :3], 'RGB')
        p = rgb.quantize(palette=pal_img, dither=Image.Dither.NONE)
        idx = np.array(p)
        idx[~opaque] = 255
        gif = Image.fromarray(idx, 'P')
        gif.putpalette(pal)
        out.append((gif, duration))
    return out


def make_gif(name: str, sliders_name: str, presets_name: str, target: pathlib.Path) -> None:
    sliders = load(sliders_name)
    presets = load(presets_name)
    frames = build_frames(sliders, presets)
    gif_frames = to_gif_frames(frames, shared_palette(frames))
    gif_frames[0][0].save(
        target,
        save_all=True,
        append_images=[g for g, _ in gif_frames[1:]],
        duration=[d for _, d in gif_frames],
        loop=0,
        transparency=255,
        disposal=2,
        optimize=False,
    )
    print(f'{target.relative_to(ROOT)}: {target.stat().st_size} bytes, {len(gif_frames)} frames')


def main() -> None:
    IMG.mkdir(parents=True, exist_ok=True)
    make_gif('dark', 'eq-tray-dark.png', 'eq-tray-presets-dark.png', IMG / 'eq-tray-demo-dark.gif')
    make_gif('light', 'eq-tray-light.png', 'eq-tray-presets-light.png', IMG / 'eq-tray-demo-light.gif')


if __name__ == '__main__':
    main()
