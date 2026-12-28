#!/usr/bin/env python3
"""
Standardized dark-fantasy sprite normalization, chroma-key extraction, foot-pivot
alignment, alpha-bleed dilation, icon framing, and WebP companion packing CLI.

All subcommands default to overwriteExisting=False unless --overwrite is passed.
Zero hardcoded machine-local paths.
"""

from __future__ import annotations

import argparse
import collections
import math
from pathlib import Path

from PIL import Image, ImageDraw, ImageFilter

REPO_ROOT = Path(__file__).resolve().parent.parent
ASSETS_DIR = REPO_ROOT / "assets"
COMBATANTS_DIR = ASSETS_DIR / "sprites" / "combatants"
NPCS_DIR = ASSETS_DIR / "sprites" / "npcs"
SHEETS_DIR = ASSETS_DIR / "sprites" / "sheets"


def save_png_and_webp(img: Image.Image, out_png: Path, overwrite: bool = False) -> None:
    if out_png.exists() and not overwrite:
        print(f"[SKIP] {out_png} exists (pass --overwrite to replace)")
        return
    out_png.parent.mkdir(parents=True, exist_ok=True)
    img.save(out_png, format="PNG", optimize=True)
    webp_path = out_png.with_suffix(".webp")
    has_alpha = "A" in img.getbands()
    kwargs = (
        {"format": "WEBP", "quality": 90, "alpha_quality": 95, "method": 6}
        if has_alpha
        else {"format": "WEBP", "quality": 88, "method": 6}
    )
    img.save(webp_path, **kwargs)
    try:
        label = str(out_png.resolve().relative_to(REPO_ROOT.resolve()))
    except ValueError:
        label = str(out_png)
    print(f"[OK] {label} ({img.size[0]}x{img.size[1]} {img.mode}) + .webp")


def remove_stray_alpha(img: Image.Image, threshold: int = 12) -> Image.Image:
    rgba = img.convert("RGBA")
    px = rgba.load()
    w, h = rgba.size
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a < threshold:
                px[x, y] = (0, 0, 0, 0)
    return rgba


def dilate_alpha_bleed(img: Image.Image, iterations: int = 2) -> Image.Image:
    """Propagates visible edge RGB outward into transparent pixels to stop dark/magenta fringes."""
    rgba = img.convert("RGBA")
    w, h = rgba.size
    src = rgba.load()
    for _ in range(iterations):
        updates: list[tuple[int, int, tuple[int, int, int, int]]] = []
        for y in range(h):
            for x in range(w):
                r, g, b, a = src[x, y]
                if a > 0:
                    continue
                rs = gs = bs = cnt = 0
                for ny in (y - 1, y, y + 1):
                    if ny < 0 or ny >= h:
                        continue
                    for nx in (x - 1, x, x + 1):
                        if nx < 0 or nx >= w:
                            continue
                        nr, ng, nb, na = src[nx, ny]
                        if na > 0:
                            rs += nr
                            gs += ng
                            bs += nb
                            cnt += 1
                if cnt > 0:
                    updates.append((x, y, (rs // cnt, gs // cnt, bs // cnt, 0)))
        for x, y, val in updates:
            src[x, y] = val
    return rgba


def compute_bbox_and_centroid(img: Image.Image, alpha_min: int = 20) -> tuple[int, int, int, int, float] | None:
    rgba = img.convert("RGBA")
    w, h = rgba.size
    px = rgba.load()
    min_x, min_y, max_x, max_y = w, h, -1, -1
    sum_x = 0.0
    sum_w = 0.0
    for y in range(h):
        for x in range(w):
            a = px[x, y][3]
            if a >= alpha_min:
                if x < min_x:
                    min_x = x
                if x > max_x:
                    max_x = x
                if y < min_y:
                    min_y = y
                if y > max_y:
                    max_y = y
                sum_x += x * a
                sum_w += a
    if max_x < 0:
        return None
    return min_x, min_y, max_x, max_y, sum_x / max(1.0, sum_w)


def _rgb_dist(a: tuple[int, int, int], b: tuple[int, int, int]) -> float:
    return math.sqrt((a[0] - b[0]) ** 2 + (a[1] - b[1]) ** 2 + (a[2] - b[2]) ** 2)


def remove_chroma_bg(img: Image.Image, mode: str = "auto") -> Image.Image:
    """Border flood-fill background chroma removal with edge spill suppression."""
    rgba = img.convert("RGBA")
    if mode == "none":
        return rgba

    w, h = rgba.size
    px = rgba.load()
    corners = [px[0, 0][:3], px[w - 1, 0][:3], px[0, h - 1][:3], px[w - 1, h - 1][:3]]
    bg = (
        (255, 0, 255)
        if mode == "magenta"
        else (0, 255, 0)
        if mode == "green"
        else tuple(round(sum(c[ch] for c in corners) / len(corners)) for ch in range(3))
    )

    hard_dist = 80.0 if mode == "magenta" else 55.0
    soft_dist = 135.0 if mode == "magenta" else 100.0
    if mode == "auto":
        hard_dist, soft_dist = 32.0, 68.0

    def is_bg_candidate(rgb: tuple[int, int, int]) -> bool:
        if mode == "magenta":
            r, g, b = rgb
            if r > 150 and b > 140 and g < min(r, b) - 45:
                return True
        elif mode == "green":
            r, g, b = rgb
            if g > 140 and g > max(r, b) + 45:
                return True
        return _rgb_dist(rgb, bg) <= soft_dist

    visited = [[False] * w for _ in range(h)]
    q: collections.deque[tuple[int, int]] = collections.deque()
    for x in range(w):
        for y in (0, h - 1):
            if not visited[y][x]:
                visited[y][x] = True
                q.append((x, y))
    for y in range(h):
        for x in (0, w - 1):
            if not visited[y][x]:
                visited[y][x] = True
                q.append((x, y))

    while q:
        cx, cy = q.popleft()
        rgb = px[cx, cy][:3]
        if not is_bg_candidate(rgb):
            continue
        dist = _rgb_dist(rgb, bg)
        if mode == "magenta" and rgb[0] > 170 and rgb[2] > 160 and rgb[1] < min(rgb[0], rgb[2]) - 70:
            px[cx, cy] = (0, 0, 0, 0)
        elif mode == "green" and rgb[1] > 170 and rgb[1] > max(rgb[0], rgb[2]) + 70:
            px[cx, cy] = (0, 0, 0, 0)
        elif dist <= hard_dist:
            px[cx, cy] = (0, 0, 0, 0)
        else:
            t = max(0.0, min(1.0, (dist - hard_dist) / max(1.0, soft_dist - hard_dist)))
            r, g, b, _ = px[cx, cy]
            px[cx, cy] = (r, g, b, int(round(255 * t)))

        for nx, ny in ((cx - 1, cy), (cx + 1, cy), (cx, cy - 1), (cx, cy + 1)):
            if 0 <= nx < w and 0 <= ny < h and not visited[ny][nx]:
                visited[ny][nx] = True
                q.append((nx, ny))

    # Edge spill suppression (remove magenta/green fringe touching transparent pixels)
    if mode in ("magenta", "green"):
        snap = rgba.copy().load()
        for y in range(h):
            for x in range(w):
                r, g, b, a = px[x, y]
                if a == 0:
                    continue
                if mode == "magenta":
                    # Clamp excessive magenta hue near alpha borders
                    touch_clear = any(
                        0 <= x + dx < w and 0 <= y + dy < h and snap[x + dx, y + dy][3] < 40
                        for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1))
                    )
                    if touch_clear and r > g + 25 and b > g + 25:
                        m = min(r, b)
                        nr = int(g + (r - g) * 0.25)
                        nb = int(g + (b - g) * 0.25)
                        na = a if (m - g) < 90 else int(a * 0.35)
                        px[x, y] = (nr, g, nb, na)
                elif mode == "green":
                    touch_clear = any(
                        0 <= x + dx < w and 0 <= y + dy < h and snap[x + dx, y + dy][3] < 40
                        for dx, dy in ((-1, 0), (1, 0), (0, -1), (0, 1))
                    )
                    if touch_clear and g > max(r, b) + 25:
                        ng = int(max(r, b) + (g - max(r, b)) * 0.25)
                        px[x, y] = (r, ng, b, a)

    return remove_stray_alpha(rgba, threshold=14)


def remove_interior_magenta_islands(img: Image.Image) -> Image.Image:
    """Clears enclosed bright magenta holes (e.g. between arm/torso or weapon shaft)."""
    rgba = img.convert("RGBA")
    w, h = rgba.size
    px = rgba.load()
    for y in range(h):
        for x in range(w):
            r, g, b, a = px[x, y]
            if a == 0:
                continue
            if r > 175 and b > 165 and g < 95 and (min(r, b) - g) > 95:
                px[x, y] = (0, 0, 0, 0)
    return rgba


def place_foot_anchored(
    src: Image.Image,
    cell_size: int = 256,
    foot_y: int = 246,
    min_top: int = 6,
    max_fit_dim: int = 240,
    target_cx: float | None = None,
    max_x_shift: float | None = None,
    scale_override: float | None = None,
) -> Image.Image:
    clean = remove_stray_alpha(src, threshold=14)
    info = compute_bbox_and_centroid(clean, alpha_min=20)
    if info is None:
        return Image.new("RGBA", (cell_size, cell_size), (0, 0, 0, 0))
    min_x, min_y, max_x, max_y, cx = info
    crop = clean.crop((min_x, min_y, max_x + 1, max_y + 1))
    cw, ch = crop.size
    if scale_override is not None:
        scale = scale_override
    else:
        scale = min(max_fit_dim / max(1, cw), (foot_y - min_top) / max(1, ch))
        # Preserve native 1:1 scale when sprite already fits neatly unless it is too tiny (<196px)
        if cw <= max_fit_dim and ch <= (foot_y - min_top) and max(cw, ch) >= 180:
            scale = 1.0
    nw = max(1, min(cell_size - 4, int(round(cw * scale))))
    nh = max(1, min(foot_y - min_top, int(round(ch * scale))))
    if nw != cw or nh != ch:
        crop = crop.resize((nw, nh), Image.Resampling.LANCZOS)

    rel_cx = (cx - min_x) * (nw / max(1, cw))
    desired_cx = cell_size / 2.0 if target_cx is None else target_cx
    if max_x_shift is not None:
        current_center = min_x + (cx - min_x)
        shift = max(-max_x_shift, min(max_x_shift, desired_cx - current_center))
        paste_x = int(round(min_x + shift))
    else:
        paste_x = int(round(desired_cx - rel_cx))

    paste_x = max(2, min(cell_size - nw - 2, paste_x))
    paste_y = max(min_top, foot_y - nh)

    out = Image.new("RGBA", (cell_size, cell_size), (0, 0, 0, 0))
    out.paste(crop, (paste_x, paste_y), crop)
    return dilate_alpha_bleed(out, iterations=2)


def extract_sheet_cell0(sheet_path: Path, cols: int = 4, rows: int = 4) -> Image.Image:
    with Image.open(sheet_path) as im:
        rgba = im.convert("RGBA")
        fw = rgba.width // cols
        fh = rgba.height // rows
        return rgba.crop((0, 0, fw, fh))


def cmd_normalize_static(overwrite: bool) -> None:
    if not overwrite:
        print("Refusing to overwrite existing sprites without --overwrite")
        return

    # 1. Special hero cleanup: replace legacy medallion / dark-halo / 128px hero cutouts
    hero_replacements: dict[str, Image.Image] = {}
    male_path = COMBATANTS_DIR / "HERO_ASHWALKER_MALE.png"
    if male_path.exists():
        with Image.open(male_path) as im:
            hero_replacements["HERO_ASHWALKER.png"] = im.convert("RGBA").copy()
    for sheet_name, target_name in [
        ("HERO_ARCANIST_SHEET.png", "HERO_ARCANIST.png"),
        ("HERO_ASSASSIN_SHEET.png", "HERO_ASSASSIN.png"),
        ("HERO_VANGUARD_SHEET.png", "HERO_VANGUARD.png"),
    ]:
        sp = SHEETS_DIR / sheet_name
        if sp.exists():
            hero_replacements[target_name] = extract_sheet_cell0(sp)

    for folder in (COMBATANTS_DIR, NPCS_DIR):
        for png in sorted(folder.glob("*.png")):
            src = hero_replacements.get(png.name)
            if src is None:
                with Image.open(png) as im:
                    src = im.convert("RGBA").copy()
            # Keep clean grounded footY=246 (10px bottom margin) across all 256x256 sprites
            fixed = place_foot_anchored(src, cell_size=256, foot_y=246, min_top=6, max_fit_dim=242)
            fixed.save(png, format="PNG", optimize=True)
            info = compute_bbox_and_centroid(fixed)
            bot = (255 - info[3]) if info else -1
            print(f"[STATIC] {png.relative_to(REPO_ROOT)} -> 256x256 botMargin={bot}px")


def cmd_normalize_sheets(overwrite: bool) -> None:
    if not overwrite:
        print("Refusing to overwrite existing sheets without --overwrite")
        return

    for sheet_path in sorted(SHEETS_DIR.glob("*_SHEET.png")):
        with Image.open(sheet_path) as im:
            rgba = im.convert("RGBA")
        cols = rows = 4
        fw = rgba.width // cols
        fh = rgba.height // rows
        out = Image.new("RGBA", (cols * fw, rows * fh), (0, 0, 0, 0))
        foot_y = fh - 12  # 244 for 256px cells

        for r in range(rows):
            cells: list[Image.Image] = []
            centroids: list[float] = []
            heights: list[int] = []
            for c in range(cols):
                cell = remove_stray_alpha(rgba.crop((c * fw, r * fh, (c + 1) * fw, (r + 1) * fh)), threshold=14)
                cells.append(cell)
                info = compute_bbox_and_centroid(cell, alpha_min=20)
                if info:
                    centroids.append(info[4])
                    heights.append(info[3] - info[1] + 1)
            if not centroids:
                continue
            median_cx = sorted(centroids)[len(centroids) // 2]
            median_cx = max(fw * 0.38, min(fw * 0.62, median_cx))
            # Clamp extreme single-frame scale swings softly while preserving attack stance
            max_row_h = max(heights) if heights else 0
            for c, cell in enumerate(cells):
                info = compute_bbox_and_centroid(cell, alpha_min=20)
                if info is None:
                    continue
                min_x, min_y, max_x, max_y, cx = info
                crop = cell.crop((min_x, min_y, max_x + 1, max_y + 1))
                cw, ch = crop.size
                scale = 1.0
                if ch > (foot_y - 4) or cw > (fw - 8):
                    scale = min((fw - 8) / max(1, cw), (foot_y - 4) / max(1, ch))
                nw = max(1, int(round(cw * scale)))
                nh = max(1, int(round(ch * scale)))
                if nw != cw or nh != ch:
                    crop = crop.resize((nw, nh), Image.Resampling.LANCZOS)
                rel_cx = (cx - min_x) * (nw / max(1, cw))
                # Pull jittery horizontal drift toward row median; allow up to ±18px natural lunge
                desired_cx = fw * 0.5 + (median_cx - fw * 0.5) * 0.35
                shift = max(-18.0, min(18.0, desired_cx - cx))
                # Re-center if drift is small/idle/run
                if r in (0, 1):
                    paste_x = int(round(fw * 0.5 - rel_cx))
                else:
                    paste_x = int(round(min_x + shift))
                paste_x = max(2, min(fw - nw - 2, paste_x))
                paste_y = max(4, foot_y - nh)
                cell_out = Image.new("RGBA", (fw, fh), (0, 0, 0, 0))
                cell_out.paste(crop, (paste_x, paste_y), crop)
                cell_out = dilate_alpha_bleed(cell_out, iterations=2)
                out.paste(cell_out, (c * fw, r * fh))

        out.save(sheet_path, format="PNG", optimize=True)
        print(f"[SHEET] {sheet_path.relative_to(REPO_ROOT)} normalized ({out.size[0]}x{out.size[1]}, footY={foot_y}, maxRowH={max_row_h})")


def cmd_pack_sheet(
    input_path: Path,
    entity_id: str,
    output_path: Path,
    cols: int,
    rows: int,
    cell: int,
    chroma: str,
    overwrite: bool,
) -> None:
    if output_path.exists() and not overwrite:
        print(f"[SKIP] {output_path} exists (pass --overwrite to replace)")
        return

    with Image.open(input_path) as raw_im:
        raw = raw_im.convert("RGBA")

    cw_raw = raw.width / cols
    ch_raw = raw.height / rows
    out = Image.new("RGBA", (cols * cell, rows * cell), (0, 0, 0, 0))
    additive_vfx = chroma == "none"
    foot_y = cell - 12

    # First pass: extract and clean every cell
    cleaned: list[list[Image.Image]] = []
    global_heights: list[int] = []
    for r in range(rows):
        row_imgs: list[Image.Image] = []
        for c in range(cols):
            box = (
                int(round(c * cw_raw)),
                int(round(r * ch_raw)),
                int(round((c + 1) * cw_raw)),
                int(round((r + 1) * ch_raw)),
            )
            sub = raw.crop(box)
            if additive_vfx:
                # Black-background additive VFX: convert luminance softly to alpha preserving bright hues
                sub_px = sub.load()
                sw, sh = sub.size
                for y in range(sh):
                    for x in range(sw):
                        cr, cg, cb, _ = sub_px[x, y]
                        lum = max(cr, cg, cb)
                        if lum <= 12:
                            sub_px[x, y] = (0, 0, 0, 0)
                        else:
                            alpha = min(255, int(round((lum - 12) * (255.0 / 180.0))))
                            sub_px[x, y] = (cr, cg, cb, alpha)
            else:
                sub = remove_chroma_bg(sub, mode=chroma)
                if chroma == "magenta":
                    sub = remove_interior_magenta_islands(sub)
                info = compute_bbox_and_centroid(sub, alpha_min=24)
                if info:
                    global_heights.append(info[3] - info[1] + 1)
            row_imgs.append(sub)
        cleaned.append(row_imgs)

    if additive_vfx:
        for r in range(rows):
            for c in range(cols):
                resized = cleaned[r][c].resize((cell, cell), Image.Resampling.LANCZOS)
                out.paste(resized, (c * cell, r * cell))
    else:
        target_char_h = cell - 24  # ~232px inside 256px cell
        ref_h = sorted(global_heights)[len(global_heights) // 2] if global_heights else max(1, int(ch_raw))
        common_scale = target_char_h / max(1, ref_h)

        for r in range(rows):
            for c in range(cols):
                cell_img = cleaned[r][c]
                info = compute_bbox_and_centroid(cell_img, alpha_min=24)
                if info is None:
                    continue
                min_x, min_y, max_x, max_y, cx = info
                crop = cell_img.crop((min_x, min_y, max_x + 1, max_y + 1))
                bw, bh = crop.size
                # Use common scale across frames so character never shrinks/grows arbitrarily, clamped if frame is extra wide
                scale = min(common_scale, (cell - 12) / max(1, bw), (foot_y - 4) / max(1, bh))
                nw = max(1, int(round(bw * scale)))
                nh = max(1, int(round(bh * scale)))
                crop = crop.resize((nw, nh), Image.Resampling.LANCZOS)
                rel_cx = (cx - min_x) * (nw / max(1, bw))
                paste_x = max(2, min(cell - nw - 2, int(round(cell * 0.5 - rel_cx))))
                paste_y = max(4, foot_y - nh)
                slot = Image.new("RGBA", (cell, cell), (0, 0, 0, 0))
                slot.paste(crop, (paste_x, paste_y), crop)
                slot = dilate_alpha_bleed(slot, iterations=2)
                out.paste(slot, (c * cell, r * cell))

    save_png_and_webp(out, output_path, overwrite=overwrite)
    print(f"Packed {entity_id} from {input_path.name}")


def add_forged_frame(img: Image.Image, size: int) -> Image.Image:
    base = img.convert("RGBA").resize((size, size), Image.Resampling.LANCZOS)
    ss = 2
    s_sz = size * ss
    ov = Image.new("RGBA", (s_sz, s_sz), (0, 0, 0, 0))
    d = ImageDraw.Draw(ov)
    d.rectangle([0, 0, s_sz - 1, s_sz - 1], outline=(12, 10, 9, 255), width=2 * ss)
    d.rectangle([2 * ss, 2 * ss, s_sz - 3 * ss, s_sz - 3 * ss], outline=(98, 86, 72, 240), width=ss)
    for rx, ry in [(4 * ss, 4 * ss), (s_sz - 5 * ss, 4 * ss), (4 * ss, s_sz - 5 * ss), (s_sz - 5 * ss, s_sz - 5 * ss)]:
        d.ellipse([rx - 1 * ss, ry - 1 * ss, rx + 1 * ss, ry + 1 * ss], fill=(178, 142, 74, 240))
    return Image.alpha_composite(base, ov.resize((size, size), Image.Resampling.LANCZOS))


def cmd_pack_icon(input_path: Path, output_path: Path, size: int, overwrite: bool) -> None:
    with Image.open(input_path) as im:
        rgba = im.convert("RGBA")
    w, h = rgba.size
    side = min(w, h)
    left = (w - side) // 2
    top = (h - side) // 2
    sq = rgba.crop((left, top, left + side, top + side))
    framed = add_forged_frame(sq, size)
    save_png_and_webp(framed, output_path, overwrite=overwrite)


def main() -> None:
    ap = argparse.ArgumentParser(description="Sprite sheet normalization and packing CLI")
    sub = ap.add_subparsers(dest="cmd", required=True)

    p_stat = sub.add_parser("normalize-static", help="Foot-anchor static 256x256 combatant & NPC cutouts")
    p_stat.add_argument("--overwrite", action="store_true")

    p_sh = sub.add_parser("normalize-sheets", help="Foot-anchor & de-jitter existing 4x4 hero sheets")
    p_sh.add_argument("--overwrite", action="store_true")

    p_pack = sub.add_parser("pack-sheet", help="Extract & pack a raw generated grid sheet into RGBA PNG+WebP")
    p_pack.add_argument("--input", type=Path, required=True)
    p_pack.add_argument("--id", required=True)
    p_pack.add_argument("--output", type=Path, required=True)
    p_pack.add_argument("--cols", type=int, default=4)
    p_pack.add_argument("--rows", type=int, default=4)
    p_pack.add_argument("--cell", type=int, default=256)
    p_pack.add_argument("--chroma", choices=("magenta", "green", "auto", "none"), default="magenta")
    p_pack.add_argument("--overwrite", action="store_true")

    p_ico = sub.add_parser("pack-icon", help="Crop, resize, and frame a skill icon PNG+WebP")
    p_ico.add_argument("--input", type=Path, required=True)
    p_ico.add_argument("--output", type=Path, required=True)
    p_ico.add_argument("--size", type=int, default=128)
    p_ico.add_argument("--overwrite", action="store_true")

    args = ap.parse_args()
    if args.cmd == "normalize-static":
        cmd_normalize_static(args.overwrite)
    elif args.cmd == "normalize-sheets":
        cmd_normalize_sheets(args.overwrite)
    elif args.cmd == "pack-sheet":
        cmd_pack_sheet(args.input, args.id, args.output, args.cols, args.rows, args.cell, args.chroma, args.overwrite)
    elif args.cmd == "pack-icon":
        cmd_pack_icon(args.input, args.output, args.size, args.overwrite)


if __name__ == "__main__":
    main()
