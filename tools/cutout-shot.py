"""Cut a 440x440 screenshot out of the desktop for the manual.

The panel and the taskbar stay visible. The desktop around them becomes transparent.
tools/shot-mask.png holds the exact shape, so every shot has the same edge.
"""
import argparse
import pathlib

import numpy as np
from PIL import Image

ROOT = pathlib.Path(__file__).resolve().parents[1]
MASK = ROOT / 'tools' / 'shot-mask.png'


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument('source', type=pathlib.Path)
    parser.add_argument('target', type=pathlib.Path)
    args = parser.parse_args()

    mask = np.array(Image.open(MASK).convert('RGBA'))[:, :, 3]
    source = np.array(Image.open(args.source).convert('RGBA'))
    if source.shape[:2] != mask.shape:
        raise SystemExit(f'expected a {mask.shape[1]}x{mask.shape[0]} image, got {source.shape[:2]}')

    out = source.copy()
    out[:, :, 3] = mask
    out[mask == 0, :3] = 0
    Image.fromarray(out, 'RGBA').save(args.target)
    print(f'{args.target}: {args.target.stat().st_size} bytes')


if __name__ == '__main__':
    main()
