#!/usr/bin/env python3
"""
Post-processes raw generated dark-fantasy monster sprites (magenta #FF00FF chroma key)
into 256x256 RGBA transparent PNGs under `assets/sprites/combatants/`, and slices
2x2 / single black-background ornate medallion portrait sheets into 128x128 RGBA PNGs
under `assets/sprites/portraits/`.
"""

from __future__ import annotations

import argparse
import collections
import glob
import os
from pathlib import Path

from PIL import Image, ImageDraw, ImageEnhance, ImageFilter

REPO_ROOT = Path(__file__).resolve().parent.parent
ARTIFACT_DIR = REPO_ROOT / "raw_assets"
COMBATANTS_DIR = REPO_ROOT / "assets" / "sprites" / "combatants"
PORTRAITS_DIR = REPO_ROOT / "assets" / "sprites" / "portraits"

# Mapping: MON ID -> glob pattern inside ARTIFACT_DIR for the latest raw combatant sprite
SPRITE_PATTERNS: dict[str, str] = {
    "MON006": "*mon006*.jpg",
    "MON007": "*mon007*.jpg",
    "MON008": "*mon008*.jpg",
    "MON009": "*mon009*.jpg",
    "MON010": "*mon010*.jpg",
    "MON011": "*mon011*.jpg",
    "MON012": "*mon012*.jpg",
    "MON013": "*mon013*.jpg",
    "MON014": "*mon014*.jpg",
    "MON015": "*mon015*.jpg",
    "MON016": "*mon016*.jpg",
    "MON017": "*mon017*.jpg",
    "MON018": "mon018_*.jpg",
}

# Mapping: sheet glob -> list of (cols, rows, col, row, monster_id)
PORTRAIT_SHEETS: list[tuple[str, list[tuple[int, int, int, int, str]]]] = [
    ("*portraits_sheet1*.jpg", [
        (2, 2, 0, 0, "MON006"),
        (2, 2, 1, 0, "MON007"),
        (2, 2, 0, 1, "MON008"),
        (2, 2, 1, 1, "MON009"),
    ]),
    ("*portraits_sheet2*.jpg", [
        (2, 2, 0, 0, "MON010"),
        (2, 2, 1, 0, "MON011"),
        (2, 2, 0, 1, "MON012"),
        (2, 2, 1, 1, "MON013"),
    ]),
    ("*portraits_sheet3*.jpg", [
        (2, 2, 0, 0, "MON014"),
        (2, 2, 1, 0, "MON015"),
        (2, 2, 0, 1, "MON016"),
        (2, 2, 1, 1, "MON017"),
    ]),
    ("*portrait_mon018*.jpg", [
        (1, 1, 0, 0, "MON018"),
    ]),
]


def latest_match(pattern: str) -> Path | None:
    matches = sorted(ARTIFACT_DIR.glob(pattern), key=lambda p: p.stat().st_mtime, reverse=True)
    if matches:
        return matches[0]
    # Also allow .png fallback
    png_pat = pattern.replace(".jpg", ".png")
    matches = sorted(ARTIFACT_DIR.glob(png_pat), key=lambda p: p.stat().st_mtime, reverse=True)
    return matches[0] if matches else None


def remove_magenta_chroma(img: Image.Image) -> Image.Image:
    """Border flood-fill #FF00FF chroma key removal + mild magenta edge spill suppression."""
    rgba = img.convert("RGBA")
    w, h = rgba.size
    px = rgba.load()

    # Estimate background chroma from the 4 corners
    corners = [px[0, 0][:3], px[w - 1, 0][:3], px[0, h - 1][:3], px[w - 1, h - 1][:3]]
    br = sum(c[0] for c in corners) / 4.0
    bg = sum(c[1] for c in corners) / 4.0
    bb = sum(c[2] for c in corners) / 4.0

    def is_bg_like(r: int, g: int, b: int) -> tuple[bool, float]:
        # Euclidean distance to corner magenta
        dist = ((r - br) ** 2 + (g - bg) ** 2 + (b - bb) ** 2) ** 0.5
        # Strong magenta signature: high R & B, significantly lower G
        mag_score = min(r, b) - g
        return (dist < 105.0 or (mag_score > 75 and r > 120 and b > 120)), dist

    visited = bytearray(w * h)
    queue: collections.deque[tuple[int, int]] = collections.deque()

    for x in range(w):
        for y in (0, h - 1):
            idx = y * w + x
            if not visited[idx]:
                visited[idx] = 1
                queue.append((x, y))
    for y in range(h):
        for x in (0, w - 1):
            idx = y * w + x
            if not visited[idx]:
                visited[idx] = 1
                queue.append((x, y))

    while queue:
        x, y = queue.popleft()
        r, g, b, _ = px[x, y]
        hit, dist = is_bg_like(r, g, b)
        if hit:
            if dist < 72.0:
                px[x, y] = (0, 0, 0, 0)
            else:
                alpha = int(max(0, min(255, round(255.0 * (dist - 72.0) / 45.0))))
                # Despill magenta tint on semi-transparent fringe
                cap = max(g, int((r + b) * 0.35))
                if r > g and b > g and (min(r, b) - g) > 25:
                    nr = min(r, cap)
                    nb = min(b, cap)
                else:
                    nr, nb = r, b
                px[x, y] = (nr, g, nb, alpha)
            for nx, ny in ((x - 1, y), (x + 1, y), (x, y - 1), (x, y + 1)):
                if 0 <= nx < w and 0 <= ny < h:
                    nidx = ny * w + nx
                    if not visited[nidx]:
                        visited[nidx] = 1
                        queue.append((nx, ny))

    # Global pass for enclosed interior #FF00FF holes (between legs, crozier gaps, tattered robes)
    # Tightly matches chroma-key magenta (high R & B, balanced R~=B, very low G) so muted violet lanterns stay intact.
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a == 0:
                continue
            chroma_dist = ((r - br) ** 2 + (g - bg) ** 2 + (b - bb) ** 2) ** 0.5
            is_enclosed_magenta = (
                chroma_dist < 115.0 or
                (r > 165 and b > 165 and g < 110 and abs(r - b) < 75 and (min(r, b) - g) > 80)
            )
            if is_enclosed_magenta:
                if chroma_dist < 85.0 or (min(r, b) - g) > 110:
                    px[x, y] = (0, 0, 0, 0)
                else:
                    alpha = int(max(0, min(255, round(255.0 * (chroma_dist - 85.0) / 40.0))))
                    avg_rb = int(min(r, b) * 0.4 + g * 0.6)
                    px[x, y] = (min(r, avg_rb + 10), g, min(b, avg_rb + 10), alpha)

    # Despill remaining semi-transparent or border pixels adjacent to transparency
    for y in range(1, h - 1):
        for x in range(1, w - 1):
            r, g, b, a = px[x, y]
            if a == 0:
                continue
            adj_clear = (
                px[x - 1, y][3] == 0 or px[x + 1, y][3] == 0 or
                px[x, y - 1][3] == 0 or px[x, y + 1][3] == 0
            )
            if adj_clear and (min(r, b) - g) > 22 and abs(r - b) < 95:
                avg_rb = int(min(r, b) * 0.4 + g * 0.6)
                px[x, y] = (min(r, avg_rb + 10), g, min(b, avg_rb + 10), a)

    return rgba


def fit_sprite_256(img: Image.Image, target: int = 256) -> Image.Image:
    bbox = img.getbbox()
    cropped = img.crop(bbox) if bbox else img
    cw, ch = cropped.size
    inner = int(target * 0.88)
    scale = min(inner / max(1, cw), inner / max(1, ch))
    nw = max(1, int(round(cw * scale)))
    nh = max(1, int(round(ch * scale)))
    resized = cropped.resize((nw, nh), Image.Resampling.LANCZOS)
    canvas = Image.new("RGBA", (target, target), (0, 0, 0, 0))
    canvas.paste(resized, ((target - nw) // 2, (target - nh) // 2), resized)
    return canvas


def crop_medallion_bbox(sheet: Image.Image, cols: int, rows: int, col: int, row: int) -> Image.Image:
    w, h = sheet.size
    cw, ch = w / cols, h / rows
    box = (int(round(col * cw)), int(round(row * ch)), int(round((col + 1) * cw)), int(round((row + 1) * ch)))
    cell = sheet.crop(box)
    gray = cell.convert("L")
    px = gray.load()
    bw_img, bh_img = cell.size
    min_x, min_y, max_x, max_y = bw_img, bh_img, 0, 0
    for y in range(bh_img):
        for x in range(bw_img):
            if px[x, y] > 14:
                if x < min_x: min_x = x
                if x > max_x: max_x = x
                if y < min_y: min_y = y
                if y > max_y: max_y = y
    if max_x <= min_x or max_y <= min_y:
        return cell
    bw = max_x - min_x + 1
    bh = max_y - min_y + 1
    side = max(bw, bh)
    cx = (min_x + max_x) * 0.5
    cy = (min_y + max_y) * 0.5
    pad = side * 0.02
    x0 = int(round(cx - side * 0.5 - pad))
    y0 = int(round(cy - side * 0.5 - pad))
    x1 = int(round(cx + side * 0.5 + pad))
    y1 = int(round(cy + side * 0.5 + pad))
    out = Image.new("RGBA", (max(1, x1 - x0), max(1, y1 - y0)), (0, 0, 0, 0))
    sx0, sy0 = max(0, x0), max(0, y0)
    sx1, sy1 = min(bw_img, x1), min(bh_img, y1)
    out.paste(cell.crop((sx0, sy0, sx1, sy1)), (sx0 - x0, sy0 - y0))
    return out


def make_medallion_sprite(cell: Image.Image, size: int = 128) -> Image.Image:
    ss = 2
    S = size * ss
    art = cell.convert("RGBA").resize((S, S), Image.Resampling.LANCZOS)
    art = ImageEnhance.Contrast(art).enhance(1.06)
    art = ImageEnhance.Sharpness(art).enhance(1.12)
    mask = Image.new("L", (S, S), 0)
    md = ImageDraw.Draw(mask)
    pad = int(S * 0.02)
    md.ellipse([pad, pad, S - pad, S - pad], fill=255)
    mask = mask.filter(ImageFilter.GaussianBlur(radius=1.0))
    out = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    out.paste(art, (0, 0), mask)
    return out.resize((size, size), Image.Resampling.LANCZOS)


def main() -> None:
    global ARTIFACT_DIR
    ap = argparse.ArgumentParser(description="Post-process generated dark-fantasy monster sprites and portraits.")
    ap.add_argument("--input-dir", type=Path, default=ARTIFACT_DIR, help="Directory containing raw generated images")
    args = ap.parse_args()
    ARTIFACT_DIR = args.input_dir
    COMBATANTS_DIR.mkdir(parents=True, exist_ok=True)
    PORTRAITS_DIR.mkdir(parents=True, exist_ok=True)

    sprites_done = 0
    sprites_missing = []
    for mon_id, pattern in SPRITE_PATTERNS.items():
        src = latest_match(pattern)
        if not src:
            sprites_missing.append(mon_id)
            continue
        raw = Image.open(src)
        cut = remove_magenta_chroma(raw)
        final = fit_sprite_256(cut, 256)
        out_path = COMBATANTS_DIR / f"{mon_id}.png"
        final.save(out_path, "PNG")
        sprites_done += 1
        print(f"[SPRITE] {mon_id} <- {src.name} -> {out_path.name} ({final.size} {final.mode})")

    portraits_done = 0
    portraits_missing = []
    for sheet_pat, entries in PORTRAIT_SHEETS:
        src = latest_match(sheet_pat)
        if not src:
            portraits_missing.extend(e[4] for e in entries)
            continue
        sheet = Image.open(src)
        for cols, rows, col, row, mon_id in entries:
            cell = crop_medallion_bbox(sheet, cols, rows, col, row)
            final = make_medallion_sprite(cell, 128)
            out_path = PORTRAITS_DIR / f"{mon_id}.png"
            final.save(out_path, "PNG")
            portraits_done += 1
            print(f"[PORTRAIT] {mon_id} <- {src.name} -> {out_path.name} ({final.size} {final.mode})")

    print(f"Summary: sprites={sprites_done}/13 (missing={sprites_missing}), portraits={portraits_done}/13 (missing={portraits_missing})")


if __name__ == "__main__":
    main()
