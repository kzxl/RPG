#!/usr/bin/env python3
"""
Import painted VFX flipbook sheets (FX_*.png, 4x2 = 8 frames) and ground marks
(MARK_*.png, 1x1) into runtime WebP atlases under assets/vfx/fx/ plus a unified
fx_manifest.json with grid dimensions, measured anchors, and visual fill ratios.

Pipeline per sheet:
  1. Soft-knee near-black clamp (removes dark JPEG/compression haze while keeping
     soft glowing wisps intact).
  2. Smooth outer-4% cell border fade to pure black (prevents rectangular seams
     under additive ("lighter") blending).
  3. Automatic anchor measurement (ground contact point for ground effects,
     visual centre for FX_SLASH / FX_HIT / FX_PORTAL / MARK_*).
  4. WebP export (default quality 88) + fx_manifest.json update.

Re-runnable and supports `--check` to verify output integrity.
"""

from __future__ import annotations

import argparse
import json
import sys
from pathlib import Path
from typing import Any

import numpy as np
from PIL import Image

REPO_ROOT = Path(__file__).resolve().parent.parent
DEFAULT_OUT_DIR = REPO_ROOT / "assets" / "vfx" / "fx"
MANIFEST_NAME = "fx_manifest.json"

CENTERED_FX_NAMES = frozenset({"FX_SLASH", "FX_HIT", "FX_PORTAL"})

# Soft-knee near-black clamp thresholds (0..255 channel max luminance)
BLACK_FLOOR = 6.0
BLACK_KNEE_TOP = 24.0
EDGE_FADE_FRAC = 0.04


def smoothstep(edge0: float, edge1: float, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - edge0) / max(1e-6, edge1 - edge0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def clamp_near_black(rgb: np.ndarray, floor: float = BLACK_FLOOR, knee_top: float = BLACK_KNEE_TOP) -> np.ndarray:
    """Clamps near-black noise to pure black using a smooth soft-knee gain curve."""
    arr = rgb.astype(np.float32, copy=True)
    lum = arr.max(axis=2)
    gain = smoothstep(floor, knee_top, lum)
    arr *= gain[:, :, None]
    arr[lum <= floor] = 0.0
    return arr


def fade_cell_borders(arr: np.ndarray, cols: int, rows: int, frac: float = EDGE_FADE_FRAC) -> np.ndarray:
    """Smoothly fades the outer `frac` (4%) margin of every grid cell to pure black."""
    h, w, _ = arr.shape
    cw = w // cols
    ch = h // rows
    mx = max(1.0, cw * frac)
    my = max(1.0, ch * frac)

    xs = np.arange(cw, dtype=np.float32)
    ys = np.arange(ch, dtype=np.float32)
    dx = np.minimum(xs, (cw - 1) - xs)
    dy = np.minimum(ys, (ch - 1) - ys)
    wx = smoothstep(0.0, mx, dx)
    wy = smoothstep(0.0, my, dy)
    wx[0] = 0.0
    wx[-1] = 0.0
    wy[0] = 0.0
    wy[-1] = 0.0
    mask = wy[:, None] * wx[None, :]

    out = arr.copy()
    for r in range(rows):
        y0, y1 = r * ch, (r + 1) * ch
        for c in range(cols):
            x0, x1 = c * cw, (c + 1) * cw
            out[y0:y1, x0:x1] *= mask[:, :, None]
    return out


def measure_sheet_metrics(arr: np.ndarray, name: str, cols: int, rows: int) -> tuple[dict[str, float], float]:
    """
    Measures normalized anchor {x, y} in [0, 1] and horizontal fillRatioX in (0, 1].
    - Centered effects (FX_SLASH, FX_HIT, FX_PORTAL, MARK_*): visual centre of peak frames.
    - Ground effects: ground contact point (horizontal luminance centroid, vertical
      average of peak widest lower-half span and brightest lower-half band).
    """
    h, w, _ = arr.shape
    cw = w // cols
    ch = h // rows
    total = cols * rows
    is_mark = name.startswith("MARK_")
    is_centered = is_mark or name in CENTERED_FX_NAMES

    active_indices = [0] if total == 1 else [i for i in (1, 2, 3, 4) if i < total]
    peak_indices = [0] if total == 1 else [i for i in (2, 3, 4) if i < total]

    xs_centroids: list[float] = []
    ys_centroids: list[float] = []
    ground_ys: list[float] = []
    fill_ratios: list[float] = []

    for idx in active_indices:
        r, c = divmod(idx, cols)
        cell = arr[r * ch : (r + 1) * ch, c * cw : (c + 1) * cw]
        lum = cell.max(axis=2)
        mask = lum > 24.0
        if not mask.any():
            continue
        ys, xs = np.nonzero(mask)
        wgt = np.maximum(1.0, lum[mask] - 18.0)
        xs_centroids.append(float((xs * wgt).sum() / wgt.sum() / cw))
        ys_centroids.append(float((ys * wgt).sum() / wgt.sum() / ch))

        if idx in peak_indices:
            # Measure visible horizontal span (5th..95th percentile weighted or bounding at threshold 32)
            strong = lum > 32.0
            if strong.any():
                _, sxs = np.nonzero(strong)
                span_x = float((sxs.max() - sxs.min() + 1) / cw)
                fill_ratios.append(span_x)

            if not is_centered:
                lower_start = int(ch * 0.45)
                row_spans: list[tuple[int, int]] = []
                for y in range(lower_start, ch):
                    rx = np.nonzero(lum[y] > 32.0)[0]
                    row_spans.append((int(rx[-1] - rx[0]) if len(rx) > 1 else 0, y))
                max_span = max((sp for sp, _ in row_spans), default=0)
                if max_span > 4:
                    wide_ys = [y for sp, y in row_spans if sp >= max_span * 0.90]
                    y_widest = float(np.mean(wide_ys) / ch)
                    row_lum = lum[lower_start:].mean(axis=1)
                    y_bright = float((int(np.argmax(row_lum)) + lower_start) / ch)
                    ground_ys.append(0.5 * (y_widest + y_bright))

    ax = float(np.mean(xs_centroids)) if xs_centroids else 0.5
    if is_centered:
        # Keep slash/hit/mark anchored cleanly at measured visual centre (clamped near 0.5 for symmetry)
        ay = float(np.mean(ys_centroids)) if ys_centroids else 0.5
        if name in ("FX_SLASH", "FX_HIT"):
            ax = 0.5
            ay = 0.5
    else:
        ay = float(np.mean(ground_ys)) if ground_ys else (float(np.mean(ys_centroids)) if ys_centroids else 0.65)

    ax = round(float(np.clip(ax, 0.1, 0.9)), 4)
    ay = round(float(np.clip(ay, 0.1, 0.95)), 4)
    fill_x = round(float(np.clip(max(fill_ratios) if fill_ratios else 0.85, 0.35, 1.0)), 4)
    return {"x": ax, "y": ay}, fill_x


def grid_for_name(name: str) -> tuple[int, int, str]:
    if name.startswith("MARK_"):
        return 1, 1, "mark"
    return 4, 2, "fx"


def process_one(src_path: Path, out_dir: Path, quality: int) -> tuple[str, dict[str, Any]]:
    name = src_path.stem.upper()
    cols, rows, kind = grid_for_name(name)
    with Image.open(src_path) as im:
        rgb = np.asarray(im.convert("RGB"))
    h, w, _ = rgb.shape
    # Ensure exact divisibility by grid (crop at most 1-3 trailing px if ever misaligned)
    cw = w // cols
    ch = h // rows
    usable_w = cw * cols
    usable_h = ch * rows
    if usable_w != w or usable_h != h:
        rgb = rgb[:usable_h, :usable_w]

    cleaned = clamp_near_black(rgb)
    faded = fade_cell_borders(cleaned, cols, rows)
    anchor, fill_ratio_x = measure_sheet_metrics(faded, name, cols, rows)

    out_img = Image.fromarray(np.clip(np.rint(faded), 0, 255).astype(np.uint8), mode="RGB")
    out_dir.mkdir(parents=True, exist_ok=True)
    out_path = out_dir / f"{name}.webp"
    out_img.save(out_path, "WEBP", quality=quality, method=6)

    entry = {
        "url": f"/assets/vfx/fx/{name}.webp",
        "kind": kind,
        "cols": cols,
        "rows": rows,
        "frames": cols * rows,
        "frameWidth": cw,
        "frameHeight": ch,
        "width": usable_w,
        "height": usable_h,
        "anchor": anchor,
        "fillRatioX": fill_ratio_x,
        "blendMode": "lighter",
    }
    return name, entry


def run_import(source_dir: Path, out_dir: Path, quality: int) -> int:
    if not source_dir.exists():
        print(f"ERROR: source directory does not exist: {source_dir}", file=sys.stderr)
        return 2

    pngs = sorted(
        p for p in source_dir.glob("*.png")
        if p.stem.upper().startswith(("FX_", "MARK_"))
    )
    if not pngs:
        print(f"ERROR: no FX_*.png or MARK_*.png files found in {source_dir}", file=sys.stderr)
        return 2

    sheets: dict[str, dict[str, Any]] = {}
    for src_path in pngs:
        name, entry = process_one(src_path, out_dir, quality)
        sheets[name] = entry
        out_size = (out_dir / f"{name}.webp").stat().st_size
        print(
            f"  [OK] {name:16s} {entry['cols']}x{entry['rows']} "
            f"cell={entry['frameWidth']}x{entry['frameHeight']} "
            f"anchor=({entry['anchor']['x']:.3f},{entry['anchor']['y']:.3f}) "
            f"fillX={entry['fillRatioX']:.3f} webp={out_size // 1024}KB"
        )

    manifest = {
        "schemaVersion": "1.0.0",
        "sheets": sheets,
    }
    manifest_path = out_dir / MANIFEST_NAME
    manifest_path.write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    print(f"Wrote {len(sheets)} FX sheets and {manifest_path.relative_to(REPO_ROOT)}")
    return 0


def run_check(out_dir: Path, source_dir: Path | None = None) -> int:
    errors: list[str] = []
    manifest_path = out_dir / MANIFEST_NAME
    if not manifest_path.exists():
        print(f"FAIL: missing manifest {manifest_path}", file=sys.stderr)
        return 1

    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except json.JSONDecodeError as exc:
        print(f"FAIL: invalid JSON in {manifest_path}: {exc}", file=sys.stderr)
        return 1

    sheets = manifest.get("sheets")
    if not isinstance(sheets, dict) or not sheets:
        print(f"FAIL: manifest {manifest_path} has no sheets", file=sys.stderr)
        return 1

    for name, entry in sorted(sheets.items()):
        webp_path = out_dir / f"{name}.webp"
        if not webp_path.exists():
            errors.append(f"Missing WebP file: {webp_path}")
            continue
        cols = int(entry.get("cols", 0))
        rows = int(entry.get("rows", 0))
        fw = int(entry.get("frameWidth", 0))
        fh = int(entry.get("frameHeight", 0))
        if cols <= 0 or rows <= 0 or fw <= 0 or fh <= 0:
            errors.append(f"{name}: invalid grid dimensions cols={cols} rows={rows} cell={fw}x{fh}")
            continue
        anchor = entry.get("anchor", {})
        ax, ay = anchor.get("x"), anchor.get("y")
        if not (isinstance(ax, (int, float)) and isinstance(ay, (int, float)) and 0.0 <= ax <= 1.0 and 0.0 <= ay <= 1.0):
            errors.append(f"{name}: invalid anchor {anchor}")

        with Image.open(webp_path) as im:
            if im.size != (cols * fw, rows * fh):
                errors.append(f"{name}: image size {im.size} != expected {(cols * fw, rows * fh)}")
                continue
            arr = np.asarray(im.convert("RGB"))
            lum = arr.max(axis=2)
            # Check outer 1px border of every cell is near-zero (<= 4 after lossy WebP)
            max_border = 0
            for r in range(rows):
                y0, y1 = r * fh, (r + 1) * fh
                for c in range(cols):
                    x0, x1 = c * fw, (c + 1) * fw
                    cell = lum[y0:y1, x0:x1]
                    b = int(max(cell[0, :].max(), cell[-1, :].max(), cell[:, 0].max(), cell[:, -1].max()))
                    if b > max_border:
                        max_border = b
            if max_border > 6:
                errors.append(f"{name}: non-black cell border max luminance {max_border} > 6")

    if source_dir is not None and source_dir.exists():
        expected = {
            p.stem.upper()
            for p in source_dir.glob("*.png")
            if p.stem.upper().startswith(("FX_", "MARK_"))
        }
        missing = sorted(expected - set(sheets.keys()))
        if missing:
            errors.append(f"Source PNGs not yet imported into manifest: {missing}")

    if errors:
        print(f"CHECK FAILED ({len(errors)} errors):", file=sys.stderr)
        for err in errors:
            print(f"  - {err}", file=sys.stderr)
        return 1

    print(f"CHECK PASSED: {len(sheets)} painted FX sheets verified in {out_dir}")
    return 0


def parse_args(argv: list[str]) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Import painted FX/MARK PNG sheets into assets/vfx/fx/*.webp + fx_manifest.json.")
    parser.add_argument("--source", type=Path, default=None, help="Directory containing FX_*.png and MARK_*.png source sheets.")
    parser.add_argument("--output", type=Path, default=DEFAULT_OUT_DIR, help=f"Output directory (default: {DEFAULT_OUT_DIR}).")
    parser.add_argument("--quality", type=int, default=88, help="WebP quality (default: 88).")
    parser.add_argument("--check", action="store_true", help="Verify exported WebPs and fx_manifest.json without modifying files.")
    return parser.parse_args(argv)


def main(argv: list[str] | None = None) -> int:
    args = parse_args(sys.argv[1:] if argv is None else argv)
    if args.check:
        return run_check(args.output, args.source)
    if args.source is None:
        print("ERROR: --source <dir> is required when importing (or pass --check to validate existing exports).", file=sys.stderr)
        return 2
    return run_import(args.source, args.output, args.quality)


if __name__ == "__main__":
    raise SystemExit(main())
