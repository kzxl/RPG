"""Import and optimize painted scene art into assets/ui/.

Re-runnable offline pipeline that converts painted PNG artwork from the scene
staging folder into WebP assets for the web client:
  - LOBBY_BG.png           -> assets/ui/LOBBY_BG.webp        (quality ~88)
  - WORLD_MAP.png          -> assets/ui/WORLD_MAP.webp       (quality ~88)
  - SPLASH_HERO_*.png      -> assets/ui/SPLASH_HERO_*.webp   (keyed RGBA, ~1000px high, feet at bottom)
  - VISTA_AR01..AR16.png   -> assets/ui/vistas/AR01..AR16.webp (quality ~88, skips unpainted vistas)

Usage:
  python tools/import_scene_art.py
  python tools/import_scene_art.py --check
  python tools/import_scene_art.py --src <dir> --dst assets/ui --preview-dir <dir>
"""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

REPO_ROOT = Path(__file__).resolve().parents[1]
DEFAULT_SRC = Path(
    "C:/Users/hung.truong/AppData/Local/Temp/claude/s/018414703610/scratchpad/look/scene"
)
DEFAULT_DST = REPO_ROOT / "assets" / "ui"

EXPECTED_BACKGROUNDS = ("LOBBY_BG", "WORLD_MAP")
EXPECTED_HEROES = (
    "SPLASH_HERO_ARCANIST",
    "SPLASH_HERO_ASHWALKER_FEMALE",
    "SPLASH_HERO_ASHWALKER_MALE",
    "SPLASH_HERO_ASSASSIN",
    "SPLASH_HERO_VANGUARD",
)
VISTA_RE = re.compile(r"^VISTA_(AR\d{2})$", re.IGNORECASE)


def _dilate_mask(mask: np.ndarray, radius: int) -> np.ndarray:
    if radius <= 0:
        return mask
    size = radius * 2 + 1
    img = Image.fromarray((mask.astype(np.uint8)) * 255, mode="L")
    return np.array(img.filter(ImageFilter.MaxFilter(size))) > 127


def _erode_mask(mask: np.ndarray, radius: int) -> np.ndarray:
    if radius <= 0:
        return mask
    size = radius * 2 + 1
    img = Image.fromarray((mask.astype(np.uint8)) * 255, mode="L")
    return np.array(img.filter(ImageFilter.MinFilter(size))) > 127


def key_out_magenta_hero(img: Image.Image, target_height: int = 1000) -> Image.Image:
    """Key out flat #FF00FF backdrop with soft anti-aliased edge, despill, trim, and resize.

    Preserves thin blades, staffs, and winged helmet detail while keeping feet
    flush with the bottom pixel row of the trimmed output.
    """
    rgb = np.array(img.convert("RGB"), dtype=np.float32) / 255.0
    r = rgb[:, :, 0]
    g = rgb[:, :, 1]
    b = rgb[:, :, 2]

    # Magenta dominance m = min(r, b) - g:
    #   pure #FF00FF -> ~1.0, neutral/warm/cyan/green -> <= 0.0, dark indigo robes -> <= 0.085.
    m = np.minimum(r, b) - g

    # Soft linear alpha ramp across the anti-aliased magenta transition zone.
    # m >= m_hi is pure background (alpha=0); m <= m_lo is solid foreground (alpha=1).
    m_lo = 0.11
    m_hi = 0.78
    alpha = np.clip((m_hi - m) / (m_hi - m_lo), 0.0, 1.0)

    # Protect any subtle non-edge indigo interior from accidental transparency:
    # only pixels within a small distance of true background (m > 0.55) can become semi-transparent.
    definite_bg = m > 0.55
    near_bg = _dilate_mask(definite_bg, radius=5)
    alpha = np.where(near_bg, alpha, 1.0)

    # Clean tiny isolated dust specks in background (alpha < 0.03 -> 0)
    alpha = np.where(alpha < 0.03, 0.0, alpha)

    # Unmix foreground color from the #FF00FF key color on semi-transparent edge pixels:
    # C = a * F + (1 - a) * (1, 0, 1)  =>  F_r = (r - (1 - a)) / a, F_g = g / a, F_b = (b - (1 - a)) / a
    # Use a clamped divisor to avoid amplifying compression noise at tiny alpha.
    semi = (alpha > 0.0) & (alpha < 0.995)
    safe_a = np.maximum(alpha, 0.18)
    bg_contrib = 1.0 - alpha

    out_r = np.where(semi, (r - bg_contrib) / safe_a, r)
    out_g = np.where(semi, g / safe_a, g)
    out_b = np.where(semi, (b - bg_contrib) / safe_a, b)

    # Residual pink-spill suppression on boundary pixels and 3px rim inside the silhouette.
    # Clamps red and blue magenta excess down toward green (or the stronger non-magenta channel)
    # without touching deep interior indigo robes.
    rim_band = _dilate_mask(alpha < 0.98, radius=3) & (alpha > 0.0)
    spill = np.maximum(0.0, np.minimum(out_r, out_b) - out_g)
    # Stronger despill on semi-transparent edge, gentle despill on opaque 3px rim
    spill_strength = np.where(semi, 1.0, 0.85)
    out_r = np.where(rim_band, out_r - spill * spill_strength, out_r)
    out_b = np.where(rim_band, out_b - spill * spill_strength, out_b)

    # On very translucent outer anti-alias pixels where unmixing still leaves bright pink
    # (e.g. near bright white/cyan blades with JPEG/PNG halo), pull residual magenta to neutral
    # and slightly darken dark-outline fringes so light backgrounds show clean ink edges.
    tiny_edge = (alpha > 0.0) & (alpha < 0.55)
    rem_spill = np.maximum(0.0, np.minimum(out_r, out_b) - out_g)
    out_r = np.where(tiny_edge, out_r - rem_spill, out_r)
    out_b = np.where(tiny_edge, out_b - rem_spill, out_b)

    # Zero out RGB in fully transparent pixels for clean filtering during Lanczos downscale
    # and better WebP compression.
    visible = alpha > 0.0
    out_r = np.where(visible, np.clip(out_r, 0.0, 1.0), 0.0)
    out_g = np.where(visible, np.clip(out_g, 0.0, 1.0), 0.0)
    out_b = np.where(visible, np.clip(out_b, 0.0, 1.0), 0.0)

    # Premultiply -> resize -> unpremultiply avoids dark/pink Lanczos ringing along alpha edges.
    rgba_u8 = np.stack(
        [
            np.round(out_r * 255.0),
            np.round(out_g * 255.0),
            np.round(out_b * 255.0),
            np.round(alpha * 255.0),
        ],
        axis=-1,
    ).astype(np.uint8)

    # Trim tightly using meaningful opacity so feet sit flush on the bottom edge.
    opaque_mask = rgba_u8[:, :, 3] >= 24
    ys, xs = np.where(opaque_mask)
    if len(ys) == 0:
        raise ValueError("Hero splash keyed out completely (no foreground pixels found)")

    x0 = max(0, int(xs.min()) - 2)
    x1 = min(rgba_u8.shape[1], int(xs.max()) + 3)
    y0 = max(0, int(ys.min()) - 2)
    # Bottom edge flush at the lowest foot pixel (no transparent gap underneath!)
    y1 = int(ys.max()) + 1
    cropped = rgba_u8[y0:y1, x0:x1]

    # Resize to target_height (~1000 px) in premultiplied float space using PIL Lanczos.
    ch, cw, _ = cropped.shape
    scale = target_height / float(ch)
    new_w = max(1, int(round(cw * scale)))
    new_h = int(target_height)

    a_f = cropped[:, :, 3:4].astype(np.float32) / 255.0
    rgb_pm = (cropped[:, :, :3].astype(np.float32) * a_f).clip(0, 255).astype(np.uint8)
    pm_img = Image.fromarray(rgb_pm, mode="RGB").resize((new_w, new_h), Image.Resampling.LANCZOS)
    a_img = Image.fromarray(cropped[:, :, 3], mode="L").resize((new_w, new_h), Image.Resampling.LANCZOS)

    a_out = np.array(a_img, dtype=np.float32) / 255.0
    pm_out = np.array(pm_img, dtype=np.float32)

    # Un-premultiply cleanly
    nz = a_out > (1.0 / 255.0)
    final_rgb = np.zeros_like(pm_out)
    final_rgb[nz] = np.clip(pm_out[nz] / a_out[nz, None], 0.0, 255.0)

    # Final post-resize tiny despill on translucent pixels only
    final_semi = (a_out > 0.0) & (a_out < 0.95)
    r_f, g_f, b_f = final_rgb[:, :, 0], final_rgb[:, :, 1], final_rgb[:, :, 2]
    post_spill = np.maximum(0.0, np.minimum(r_f, b_f) - g_f)
    final_rgb[:, :, 0] = np.where(final_semi, np.clip(r_f - post_spill, 0, 255), r_f)
    final_rgb[:, :, 2] = np.where(final_semi, np.clip(b_f - post_spill, 0, 255), b_f)

    # Guarantee feet touch the very bottom row after resampling
    a_u8 = np.round(np.clip(a_out, 0.0, 1.0) * 255.0).astype(np.uint8)
    nz_rows = np.where(a_u8.max(axis=1) >= 24)[0]
    if len(nz_rows) > 0 and nz_rows[-1] < new_h - 1:
        shift = (new_h - 1) - int(nz_rows[-1])
        final_rgb = np.roll(final_rgb, shift, axis=0)
        final_rgb[:shift] = 0.0
        a_u8 = np.roll(a_u8, shift, axis=0)
        a_u8[:shift] = 0

    out_arr = np.dstack([np.round(final_rgb).astype(np.uint8), a_u8])
    return Image.fromarray(out_arr, mode="RGBA")


def save_webp_rgb(src_path: Path, dst_path: Path, quality: int = 88) -> tuple[int, int, int]:
    dst_path.parent.mkdir(parents=True, exist_ok=True)
    with Image.open(src_path) as im:
        rgb = im.convert("RGB")
        rgb.save(dst_path, format="WEBP", quality=quality, method=6)
        return rgb.size[0], rgb.size[1], dst_path.stat().st_size


def save_hero_splash(src_path: Path, dst_path: Path, target_height: int = 1000) -> tuple[int, int, int]:
    dst_path.parent.mkdir(parents=True, exist_ok=True)
    with Image.open(src_path) as im:
        cutout = key_out_magenta_hero(im, target_height=target_height)
        cutout.save(dst_path, format="WEBP", quality=92, alpha_quality=100, method=6)
        return cutout.size[0], cutout.size[1], dst_path.stat().st_size


def render_cutout_previews(dst_dir: Path, preview_dir: Path) -> None:
    """Create side-by-side dark & light background inspection sheets for all hero cutouts."""
    preview_dir.mkdir(parents=True, exist_ok=True)
    dark_bg = (22, 20, 24)
    light_bg = (232, 230, 222)

    for hero_stem in EXPECTED_HEROES:
        webp_path = dst_dir / f"{hero_stem}.webp"
        if not webp_path.exists():
            continue
        im = Image.open(webp_path).convert("RGBA")
        w, h = im.size
        pad = 24
        # Full-body side-by-side on dark and light backgrounds
        canvas = Image.new("RGB", (w * 2 + pad * 3, h + pad * 2), (40, 40, 44))
        dark_panel = Image.new("RGB", (w, h), dark_bg)
        dark_panel.paste(im, (0, 0), im)
        light_panel = Image.new("RGB", (w, h), light_bg)
        light_panel.paste(im, (0, 0), im)
        canvas.paste(dark_panel, (pad, pad))
        canvas.paste(light_panel, (pad * 2 + w, pad))
        canvas.thumbnail((960, 960), Image.Resampling.LANCZOS)
        canvas.save(preview_dir / f"check_{hero_stem}.jpg", quality=82)


def check_outputs(src_dir: Path, dst_dir: Path, target_height: int = 1000) -> list[str]:
    """Validate imported scene WebP assets for existence, dimensions, alpha, feet alignment, and fringe."""
    errors: list[str] = []

    for bg in EXPECTED_BACKGROUNDS:
        p = dst_dir / f"{bg}.webp"
        if not p.exists():
            errors.append(f"Missing background: {p}")
            continue
        with Image.open(p) as im:
            if im.size[0] < 1000 or im.size[1] < 500:
                errors.append(f"Background too small: {p} ({im.size})")
            print(f"[CHECK OK] {p.name}: {im.size[0]}x{im.size[1]} ({p.stat().st_size // 1024} KB)")

    for hero in EXPECTED_HEROES:
        p = dst_dir / f"{hero}.webp"
        if not p.exists():
            errors.append(f"Missing hero splash: {p}")
            continue
        with Image.open(p) as im:
            rgba = np.array(im.convert("RGBA"))
            h, w, _ = rgba.shape
            a = rgba[:, :, 3]
            if abs(h - target_height) > 20:
                errors.append(f"{p.name}: height {h} not near {target_height}")
            transparent_ratio = float((a < 10).mean())
            if transparent_ratio < 0.15:
                errors.append(f"{p.name}: insufficient transparency ({transparent_ratio:.2%})")
            # Feet must touch bottom edge (within 2px)
            bottom_opaque = int(a[-3:, :].max())
            if bottom_opaque < 128:
                errors.append(f"{p.name}: feet do not touch bottom edge (max bottom alpha={bottom_opaque})")
            # Check for severe residual magenta fringe on visible pixels
            vis = a >= 32
            r = rgba[:, :, 0].astype(np.int16)
            g = rgba[:, :, 1].astype(np.int16)
            b = rgba[:, :, 2].astype(np.int16)
            mag_ex = np.minimum(r, b) - g
            severe_magenta = int(((mag_ex > 65) & vis).sum())
            if severe_magenta > 0:
                errors.append(f"{p.name}: {severe_magenta} visible pixels still have magenta fringe (>65)")
            edge = (a >= 16) & (a <= 235)
            mean_edge_spill = float(np.maximum(0, mag_ex[edge]).mean()) if edge.any() else 0.0
            print(
                f"[CHECK OK] {p.name}: {w}x{h} ({p.stat().st_size // 1024} KB) "
                f"transparent={transparent_ratio:.1%} bottom_a={bottom_opaque} edge_spill={mean_edge_spill:.2f}"
            )

    vistas_dir = dst_dir / "vistas"
    found_vistas = sorted(vistas_dir.glob("AR*.webp")) if vistas_dir.exists() else []
    src_vistas = sorted(p for p in src_dir.glob("VISTA_AR*.png")) if src_dir.exists() else []
    for sp in src_vistas:
        m = VISTA_RE.match(sp.stem)
        if not m:
            continue
        aid = m.group(1).upper()
        vp = vistas_dir / f"{aid}.webp"
        if not vp.exists():
            errors.append(f"Source vista {sp.name} missing output {vp}")
    for vp in found_vistas:
        with Image.open(vp) as im:
            if im.size[0] < 1000 or im.size[1] < 500:
                errors.append(f"Vista too small: {vp} ({im.size})")
    print(f"[CHECK OK] Vistas present: {len(found_vistas)}/16 ({', '.join(v.stem for v in found_vistas)})")
    return errors


def run_import(src_dir: Path, dst_dir: Path, quality: int, splash_height: int) -> None:
    if not src_dir.exists():
        raise FileNotFoundError(f"Source directory not found: {src_dir}")

    dst_dir.mkdir(parents=True, exist_ok=True)
    (dst_dir / "vistas").mkdir(parents=True, exist_ok=True)

    for bg in EXPECTED_BACKGROUNDS:
        sp = src_dir / f"{bg}.png"
        if not sp.exists():
            print(f"[SKIP] {sp.name} not found")
            continue
        dp = dst_dir / f"{bg}.webp"
        w, h, sz = save_webp_rgb(sp, dp, quality=quality)
        print(f"[IMPORT] {sp.name} -> {dp.relative_to(REPO_ROOT)} ({w}x{h}, {sz // 1024} KB)")

    for sp in sorted(src_dir.glob("SPLASH_HERO_*.png")):
        dp = dst_dir / f"{sp.stem}.webp"
        w, h, sz = save_hero_splash(sp, dp, target_height=splash_height)
        print(f"[IMPORT] {sp.name} -> {dp.relative_to(REPO_ROOT)} ({w}x{h}, {sz // 1024} KB)")

    imported_vistas: list[str] = []
    for sp in sorted(src_dir.glob("VISTA_AR*.png")):
        m = VISTA_RE.match(sp.stem)
        if not m:
            continue
        aid = m.group(1).upper()
        dp = dst_dir / "vistas" / f"{aid}.webp"
        w, h, sz = save_webp_rgb(sp, dp, quality=quality)
        imported_vistas.append(aid)
        print(f"[IMPORT] {sp.name} -> {dp.relative_to(REPO_ROOT)} ({w}x{h}, {sz // 1024} KB)")

    pending = [f"AR{i:02d}" for i in range(1, 17) if f"AR{i:02d}" not in imported_vistas]
    if pending:
        print(f"[INFO] Vistas not yet painted (re-runnable when ready): {', '.join(pending)}")


def main() -> int:
    parser = argparse.ArgumentParser(description="Import painted scene art into assets/ui/")
    parser.add_argument("--src", type=Path, default=DEFAULT_SRC, help="Source PNG directory")
    parser.add_argument("--dst", type=Path, default=DEFAULT_DST, help="Destination assets/ui directory")
    parser.add_argument("--quality", type=int, default=88, help="WebP quality for backgrounds and vistas")
    parser.add_argument("--splash-height", type=int, default=1000, help="Target height in px for hero splashes")
    parser.add_argument("--check", action="store_true", help="Verify imported outputs without overwriting")
    parser.add_argument("--preview-dir", type=Path, default=None, help="Optional dir for dark/light cutout QA previews")
    args = parser.parse_args()

    if not args.check:
        run_import(args.src, args.dst, quality=args.quality, splash_height=args.splash_height)

    if args.preview_dir is not None:
        render_cutout_previews(args.dst, args.preview_dir)

    errors = check_outputs(args.src, args.dst, target_height=args.splash_height)
    if errors:
        for err in errors:
            print(f"[ERROR] {err}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
