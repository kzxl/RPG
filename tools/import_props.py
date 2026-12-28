"""Import painted scenery prop and decor sheets (P1..P5, D1..D4) into assets/.

Reads 4x2 grid PNG sheets on flat #FF00FF magenta backgrounds from the staging folder,
cuts each cell, keys magenta with a soft anti-aliased edge, removes pink spill while
preserving violet runes/crystals, trims tightly, aligns feet to existing asset conventions,
and writes both PNG and WebP outputs:
  - Props (P1..P5 cells with existing files): assets/sprites/props/<NAME>.{png,webp} (256x256)
  - Extra client-only decor (P5 cells 4-8):   assets/decors/DECOR_relic_0..4.{png,webp} (128x128)
  - Decors (D1..D4):                          assets/decors/DECOR_<fam>_<i>.{png,webp} (128x128, 2x)

Usage:
  python tools/import_props.py
  python tools/import_props.py --check
  python tools/import_props.py --src <dir> --preview-dir <dir>
"""

from __future__ import annotations

import argparse
from collections import deque
from dataclasses import dataclass
from pathlib import Path
import sys

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

REPO_ROOT = Path(__file__).resolve().parents[1]
DEFAULT_SRC = Path(
    "C:/Users/hung.truong/AppData/Local/Temp/claude/s/018414703610/scratchpad/look/props"
)
DEFAULT_PROPS_DST = REPO_ROOT / "assets" / "sprites" / "props"
DEFAULT_DECORS_DST = REPO_ROOT / "assets" / "decors"

PROP_SIZE = 256
PROP_FOOT_RATIO = 0.953  # y_bottom = 244 on 256x256 (matches existing props)
DECOR_SIZE = 128         # 2x resolution of original 64x64 (drawn at fixed world size)
DECOR_FOOT_RATIO = 0.844 # y_bottom = 108 on 128x128 (matches existing decors)
RELIC_FOOT_RATIO = 0.890 # y_bottom = 114 on 128x128


@dataclass(frozen=True)
class CellSpec:
    sheet: str
    cell_index: int  # 0..7 row-major in 4x2 grid
    out_kind: str    # "prop" | "decor"
    name: str
    size: int
    foot_ratio: float
    preserve_violet: bool = False
    is_flame: bool = False


# Exact 4x2 row-major cell mapping matching scratchpad/look/props.md.
CELL_SPECS: tuple[CellSpec, ...] = (
    # P1: braziers, lantern, pylons, stones
    CellSpec("P1", 0, "prop", "PROP_EMBER_BRAZIER", PROP_SIZE, PROP_FOOT_RATIO, is_flame=True),
    CellSpec("P1", 1, "prop", "PROP_IRON_BRAZIER", PROP_SIZE, PROP_FOOT_RATIO, is_flame=True),
    CellSpec("P1", 2, "prop", "PROP_FROST_BRAZIER", PROP_SIZE, PROP_FOOT_RATIO, is_flame=True),
    CellSpec("P1", 3, "prop", "PROP_SANCTUARY_LANTERN", PROP_SIZE, PROP_FOOT_RATIO, is_flame=True),
    CellSpec("P1", 4, "prop", "PROP_WARD_PYLON", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P1", 5, "prop", "PROP_DEEP_OBELISK", PROP_SIZE, PROP_FOOT_RATIO, preserve_violet=True),
    CellSpec("P1", 6, "prop", "PROP_MOSS_MENHIR", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P1", 7, "prop", "PROP_MILESTONE_STONE", PROP_SIZE, PROP_FOOT_RATIO),
    # P2: crystals, spires, vents, boulder
    CellSpec("P2", 0, "prop", "PROP_CRATER_SHARD", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P2", 1, "prop", "PROP_OBSIDIAN_SPIRE", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P2", 2, "prop", "PROP_CHASM_CRYSTAL", PROP_SIZE, PROP_FOOT_RATIO, preserve_violet=True),
    CellSpec("P2", 3, "prop", "PROP_ICE_SPIRE", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P2", 4, "prop", "PROP_FROZEN_SHARD", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P2", 5, "prop", "PROP_CRACKED_ICE_PILLAR", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P2", 6, "prop", "PROP_ACID_VENT", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P2", 7, "prop", "PROP_ASH_BOULDER", PROP_SIZE, PROP_FOOT_RATIO),
    # P3: pillars, arch, statue, sarcophagus, bones
    CellSpec("P3", 0, "prop", "PROP_RUIN_PILLAR", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P3", 1, "prop", "PROP_CRYPT_PILLAR", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P3", 2, "prop", "PROP_FORTRESS_PILLAR", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P3", 3, "prop", "PROP_BASALT_ARCH", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P3", 4, "prop", "PROP_FLOODED_STATUE", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P3", 5, "prop", "PROP_SARCOPHAGUS", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P3", 6, "prop", "PROP_BONE_PILE", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P3", 7, "prop", "BREAK_BONE_CAIRN", PROP_SIZE, PROP_FOOT_RATIO),
    # P4: trees, reeds, wagon, barricade, spears, banner, crates
    CellSpec("P4", 0, "prop", "PROP_DEAD_TREE", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P4", 1, "prop", "PROP_MIRE_TREE", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P4", 2, "prop", "PROP_REED_CLUSTER", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P4", 3, "prop", "PROP_BURNT_WAGON", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P4", 4, "prop", "PROP_BARRICADE", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P4", 5, "prop", "PROP_SPEAR_RACK", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P4", 6, "prop", "PROP_WAR_BANNER", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P4", 7, "prop", "PROP_SUPPLY_CRATES", PROP_SIZE, PROP_FOOT_RATIO),
    # P5: breakables (0-2) + extra client-only decor variants (3-7)
    CellSpec("P5", 0, "prop", "BREAK_CRATE", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P5", 1, "prop", "BREAK_URN", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P5", 2, "prop", "BREAK_GLASS_CLUSTER", PROP_SIZE, PROP_FOOT_RATIO),
    CellSpec("P5", 3, "decor", "DECOR_relic_0", DECOR_SIZE, RELIC_FOOT_RATIO),
    CellSpec("P5", 4, "decor", "DECOR_relic_1", DECOR_SIZE, RELIC_FOOT_RATIO),
    CellSpec("P5", 5, "decor", "DECOR_relic_2", DECOR_SIZE, RELIC_FOOT_RATIO),
    CellSpec("P5", 6, "decor", "DECOR_relic_3", DECOR_SIZE, RELIC_FOOT_RATIO),
    CellSpec("P5", 7, "decor", "DECOR_relic_4", DECOR_SIZE, RELIC_FOOT_RATIO),
    # D1: bones + pebbles
    CellSpec("D1", 0, "decor", "DECOR_bone_0", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D1", 1, "decor", "DECOR_bone_1", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D1", 2, "decor", "DECOR_bone_2", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D1", 3, "decor", "DECOR_bone_3", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D1", 4, "decor", "DECOR_pebble_0", DECOR_SIZE, 0.875),
    CellSpec("D1", 5, "decor", "DECOR_pebble_1", DECOR_SIZE, 0.875),
    CellSpec("D1", 6, "decor", "DECOR_pebble_2", DECOR_SIZE, 0.875),
    CellSpec("D1", 7, "decor", "DECOR_pebble_3", DECOR_SIZE, 0.875),
    # D2: dry grass tufts (0-3) + green swamp tufts (4-7)
    CellSpec("D2", 0, "decor", "DECOR_tuft_0", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D2", 1, "decor", "DECOR_tuft_1", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D2", 2, "decor", "DECOR_tuft_2", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D2", 3, "decor", "DECOR_tuft_3", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D2", 4, "decor", "DECOR_tuft_4", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D2", 5, "decor", "DECOR_tuft_5", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D2", 6, "decor", "DECOR_tuft_6", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D2", 7, "decor", "DECOR_tuft_7", DECOR_SIZE, DECOR_FOOT_RATIO),
    # D3: moss patches + ice crystal groups
    CellSpec("D3", 0, "decor", "DECOR_moss_0", DECOR_SIZE, 0.797),
    CellSpec("D3", 1, "decor", "DECOR_moss_1", DECOR_SIZE, 0.797),
    CellSpec("D3", 2, "decor", "DECOR_moss_2", DECOR_SIZE, 0.797),
    CellSpec("D3", 3, "decor", "DECOR_moss_3", DECOR_SIZE, 0.797),
    CellSpec("D3", 4, "decor", "DECOR_frost_0", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D3", 5, "decor", "DECOR_frost_1", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D3", 6, "decor", "DECOR_frost_2", DECOR_SIZE, DECOR_FOOT_RATIO),
    CellSpec("D3", 7, "decor", "DECOR_frost_3", DECOR_SIZE, DECOR_FOOT_RATIO),
    # D4: 8 ground cracks (including ember-glow variants)
    CellSpec("D4", 0, "decor", "DECOR_crack_0", DECOR_SIZE, 0.812),
    CellSpec("D4", 1, "decor", "DECOR_crack_1", DECOR_SIZE, 0.812),
    CellSpec("D4", 2, "decor", "DECOR_crack_2", DECOR_SIZE, 0.812),
    CellSpec("D4", 3, "decor", "DECOR_crack_3", DECOR_SIZE, 0.812),
    CellSpec("D4", 4, "decor", "DECOR_crack_4", DECOR_SIZE, 0.812),
    CellSpec("D4", 5, "decor", "DECOR_crack_5", DECOR_SIZE, 0.812),
    CellSpec("D4", 6, "decor", "DECOR_crack_6", DECOR_SIZE, 0.812),
    CellSpec("D4", 7, "decor", "DECOR_crack_7", DECOR_SIZE, 0.812),
)


def _dilate_mask(mask: np.ndarray, radius: int) -> np.ndarray:
    if radius <= 0:
        return mask
    img = Image.fromarray(mask.astype(np.uint8) * 255, mode="L")
    return np.array(img.filter(ImageFilter.MaxFilter(radius * 2 + 1))) > 127


def _erode_mask(mask: np.ndarray, radius: int) -> np.ndarray:
    if radius <= 0:
        return mask
    img = Image.fromarray(mask.astype(np.uint8) * 255, mode="L")
    return np.array(img.filter(ImageFilter.MinFilter(radius * 2 + 1))) > 127


def _flood_fill_border(candidate: np.ndarray) -> np.ndarray:
    """Returns subset of `candidate` reachable from the cell perimeter (4-connected)."""
    h, w = candidate.shape
    visited = np.zeros((h, w), dtype=bool)
    q: deque[tuple[int, int]] = deque()
    for x in range(w):
        if candidate[0, x] and not visited[0, x]:
            visited[0, x] = True
            q.append((0, x))
        if candidate[h - 1, x] and not visited[h - 1, x]:
            visited[h - 1, x] = True
            q.append((h - 1, x))
    for y in range(h):
        if candidate[y, 0] and not visited[y, 0]:
            visited[y, 0] = True
            q.append((y, 0))
        if candidate[y, w - 1] and not visited[y, w - 1]:
            visited[y, w - 1] = True
            q.append((y, w - 1))
    while q:
        cy, cx = q.popleft()
        if cy > 0 and candidate[cy - 1, cx] and not visited[cy - 1, cx]:
            visited[cy - 1, cx] = True
            q.append((cy - 1, cx))
        if cy + 1 < h and candidate[cy + 1, cx] and not visited[cy + 1, cx]:
            visited[cy + 1, cx] = True
            q.append((cy + 1, cx))
        if cx > 0 and candidate[cy, cx - 1] and not visited[cy, cx - 1]:
            visited[cy, cx - 1] = True
            q.append((cy, cx - 1))
        if cx + 1 < w and candidate[cy, cx + 1] and not visited[cy, cx + 1]:
            visited[cy, cx + 1] = True
            q.append((cy, cx + 1))
    return visited


def _remove_small_components(alpha: np.ndarray, min_area: int = 16) -> np.ndarray:
    """Clears isolated dust specks smaller than `min_area` pixels from the alpha matte."""
    mask = alpha >= 0.08
    h, w = mask.shape
    visited = np.zeros((h, w), dtype=bool)
    keep = np.zeros((h, w), dtype=bool)
    for y in range(h):
        for x in range(w):
            if not mask[y, x] or visited[y, x]:
                continue
            comp: list[tuple[int, int]] = []
            q: deque[tuple[int, int]] = deque([(y, x)])
            visited[y, x] = True
            while q:
                cy, cx = q.popleft()
                comp.append((cy, cx))
                for ny, nx in ((cy - 1, cx), (cy + 1, cx), (cy, cx - 1), (cy, cx + 1)):
                    if 0 <= ny < h and 0 <= nx < w and mask[ny, nx] and not visited[ny, nx]:
                        visited[ny, nx] = True
                        q.append((ny, nx))
            if len(comp) >= min_area:
                for cy, cx in comp:
                    keep[cy, cx] = True
    # Keep soft anti-aliased fringe attached to surviving components
    keep_expanded = _dilate_mask(keep, 2)
    return np.where(keep_expanded, alpha, 0.0)


def slice_cell(sheet: Image.Image, cell_index: int, cols: int = 4, rows: int = 2) -> Image.Image:
    w, h = sheet.size
    col = cell_index % cols
    row = cell_index // cols
    x0 = int(round(col * w / cols))
    x1 = int(round((col + 1) * w / cols))
    y0 = int(round(row * h / rows))
    y1 = int(round((row + 1) * h / rows))
    # Trim 2px inset to avoid cross-cell border compression bleed
    inset = 2 if min(x1 - x0, y1 - y0) > 100 else 0
    return sheet.crop((x0 + inset, y0 + inset, x1 - inset, y1 - inset))


def sample_cell_bg_rgb(rgb: np.ndarray) -> np.ndarray:
    """Estimates exact magenta backdrop RGB from the four cell corners."""
    h, w, _ = rgb.shape
    patch = max(4, min(14, min(h, w) // 20))
    corners = np.concatenate(
        [
            rgb[:patch, :patch].reshape(-1, 3),
            rgb[:patch, -patch:].reshape(-1, 3),
            rgb[-patch:, :patch].reshape(-1, 3),
            rgb[-patch:, -patch:].reshape(-1, 3),
        ],
        axis=0,
    )
    # Keep only magenta-like corner pixels so an encroaching sprite doesn't bias the sample
    m = np.minimum(corners[:, 0], corners[:, 2]) - corners[:, 1]
    good = corners[m > 0.45]
    if len(good) >= 16:
        return np.median(good, axis=0).astype(np.float32)
    return np.array([1.0, 0.0, 1.0], dtype=np.float32)


def key_and_fit_cell(
    cell_img: Image.Image,
    target_size: int,
    foot_ratio: float,
    preserve_violet: bool = False,
) -> Image.Image:
    """Keys magenta backdrop with soft edges, despills pink fringes, trims, and fits to square canvas."""
    rgb = np.array(cell_img.convert("RGB"), dtype=np.float32) / 255.0
    r = rgb[:, :, 0]
    g = rgb[:, :, 1]
    b = rgb[:, :, 2]

    bg = sample_cell_bg_rgb(rgb)
    # Distance to actual magenta backdrop + magenta dominance m = min(r, b) - g
    dist = np.sqrt((r - bg[0]) ** 2 + (g - bg[1]) ** 2 + (b - bg[2]) ** 2)
    m = np.minimum(r, b) - g
    rb_diff = np.abs(r - b)

    # Outer connected magenta background + unmistakable interior pure-magenta holes (arches, tripod gaps)
    bg_candidate = (m > (0.28 if preserve_violet else 0.20)) & (rb_diff < 0.36) & (dist < 0.72)
    exterior_bg = _flood_fill_border(bg_candidate)
    interior_hole = (m > (0.68 if preserve_violet else 0.56)) & (dist < (0.24 if preserve_violet else 0.30)) & (rb_diff < 0.22)
    definite_bg = exterior_bg | interior_hole

    # Soft alpha ramp across the anti-aliased edge around definite background
    m_lo = 0.16 if preserve_violet else 0.10
    m_hi = 0.74
    raw_alpha = np.clip((m_hi - m) / (m_hi - m_lo), 0.0, 1.0)
    near_bg = _dilate_mask(definite_bg, radius=5)
    alpha = np.where(near_bg, raw_alpha, 1.0)
    # Pixels deep inside definite_bg become fully transparent
    deep_bg = _erode_mask(definite_bg, radius=1)
    alpha = np.where(deep_bg | (m > 0.78), 0.0, alpha)
    alpha = np.where(alpha < 0.03, 0.0, alpha)
    alpha = _remove_small_components(alpha, min_area=18)

    # Unmix foreground RGB from sampled magenta key on semi-transparent edges
    semi = (alpha > 0.0) & (alpha < 0.995)
    safe_a = np.maximum(alpha, 0.16)
    bg_w = 1.0 - alpha
    out_r = np.where(semi, (r - bg_w * bg[0]) / safe_a, r)
    out_g = np.where(semi, (g - bg_w * bg[1]) / safe_a, g)
    out_b = np.where(semi, (b - bg_w * bg[2]) / safe_a, b)

    # Remove pink spill along the 3px silhouette rim without harming interior violet runes/crystals
    rim_band = _dilate_mask(alpha < 0.98, radius=3) & (alpha > 0.0)
    spill = np.maximum(0.0, np.minimum(out_r, out_b) - out_g)
    if preserve_violet:
        # On violet props, only despill semi-transparent boundary and pinkish pixels (r >= b * 0.92)
        pink_edge = semi | (rim_band & (out_r >= out_b * 0.92))
        strength = np.where(semi, 0.95, 0.65)
        out_r = np.where(pink_edge, out_r - spill * strength, out_r)
        out_b = np.where(semi, out_b - spill * 0.75, out_b)
    else:
        strength = np.where(semi, 1.0, 0.88)
        out_r = np.where(rim_band, out_r - spill * strength, out_r)
        out_b = np.where(rim_band, out_b - spill * strength, out_b)

    # Extra clean-up on translucent outer anti-alias halo
    tiny_edge = (alpha > 0.0) & (alpha < 0.55)
    rem_spill = np.maximum(0.0, np.minimum(out_r, out_b) - out_g)
    out_r = np.where(tiny_edge, out_r - rem_spill, out_r)
    out_b = np.where(tiny_edge, out_b - rem_spill * (0.65 if preserve_violet else 1.0), out_b)

    visible = alpha > 0.0
    out_r = np.where(visible, np.clip(out_r, 0.0, 1.0), 0.0)
    out_g = np.where(visible, np.clip(out_g, 0.0, 1.0), 0.0)
    out_b = np.where(visible, np.clip(out_b, 0.0, 1.0), 0.0)

    rgba_u8 = np.stack(
        [
            np.round(out_r * 255.0),
            np.round(out_g * 255.0),
            np.round(out_b * 255.0),
            np.round(alpha * 255.0),
        ],
        axis=-1,
    ).astype(np.uint8)

    # Tight trim around meaningful foreground opacity
    ys, xs = np.where(rgba_u8[:, :, 3] >= 22)
    if len(ys) == 0:
        raise ValueError("Cell keyed out completely (no foreground pixels)")
    x0 = max(0, int(xs.min()) - 2)
    x1 = min(rgba_u8.shape[1], int(xs.max()) + 3)
    y0 = max(0, int(ys.min()) - 2)
    y1 = min(rgba_u8.shape[0], int(ys.max()) + 1)
    cropped = rgba_u8[y0:y1, x0:x1]

    # Fit inside safe box with bottom aligned to foot_ratio * target_size
    ch, cw, _ = cropped.shape
    foot_y = int(round(target_size * foot_ratio))
    side_pad = max(8, int(round(target_size * 0.065)))
    top_pad = max(6, int(round(target_size * 0.045)))
    max_w = target_size - side_pad * 2
    max_h = foot_y - top_pad
    scale = min(max_w / float(cw), max_h / float(ch))
    new_w = max(1, int(round(cw * scale)))
    new_h = max(1, int(round(ch * scale)))

    # Premultiply -> Lanczos -> unpremultiply for crisp halo-free edges
    a_f = cropped[:, :, 3:4].astype(np.float32) / 255.0
    pm_u8 = np.clip(cropped[:, :, :3].astype(np.float32) * a_f, 0, 255).astype(np.uint8)
    pm_img = Image.fromarray(pm_u8, mode="RGB").resize((new_w, new_h), Image.Resampling.LANCZOS)
    a_img = Image.fromarray(cropped[:, :, 3], mode="L").resize((new_w, new_h), Image.Resampling.LANCZOS)

    a_out = np.array(a_img, dtype=np.float32) / 255.0
    pm_out = np.array(pm_img, dtype=np.float32)
    nz = a_out > (1.0 / 255.0)
    final_rgb = np.zeros_like(pm_out)
    final_rgb[nz] = np.clip(pm_out[nz] / a_out[nz, None], 0.0, 255.0)

    # Final post-resize tiny despill on translucent edge pixels
    final_semi = (a_out > 0.0) & (a_out < 0.94)
    rf, gf, bf = final_rgb[:, :, 0], final_rgb[:, :, 1], final_rgb[:, :, 2]
    post_spill = np.maximum(0.0, np.minimum(rf, bf) - gf)
    if preserve_violet:
        final_rgb[:, :, 0] = np.where(final_semi, np.clip(rf - post_spill * 0.9, 0, 255), rf)
        final_rgb[:, :, 2] = np.where(final_semi, np.clip(bf - post_spill * 0.6, 0, 255), bf)
    else:
        final_rgb[:, :, 0] = np.where(final_semi, np.clip(rf - post_spill, 0, 255), rf)
        final_rgb[:, :, 2] = np.where(final_semi, np.clip(bf - post_spill, 0, 255), bf)

    a_u8 = np.round(np.clip(a_out, 0.0, 1.0) * 255.0).astype(np.uint8)
    final_rgb[a_u8 == 0] = 0.0

    # Place onto square target_size x target_size canvas with feet at foot_y
    canvas = np.zeros((target_size, target_size, 4), dtype=np.uint8)
    paste_x = (target_size - new_w) // 2
    # Align lowest solid pixel row exactly to foot_y
    solid_rows = np.where(a_u8.max(axis=1) >= 22)[0]
    bottom_row = int(solid_rows[-1]) + 1 if len(solid_rows) > 0 else new_h
    paste_y = max(0, min(target_size - new_h, foot_y - bottom_row))
    canvas[paste_y : paste_y + new_h, paste_x : paste_x + new_w, :3] = np.round(final_rgb).astype(np.uint8)
    canvas[paste_y : paste_y + new_h, paste_x : paste_x + new_w, 3] = a_u8
    return Image.fromarray(canvas, mode="RGBA")


def measure_flame_anchor(img: Image.Image) -> tuple[float, float]:
    """Measures normalized bright flame center (offsetX_from_center, height_above_foot) for a flame prop."""
    rgba = np.array(img.convert("RGBA"), dtype=np.float32)
    h, w, _ = rgba.shape
    alpha = rgba[:, :, 3] / 255.0
    lum = (0.2126 * rgba[:, :, 0] + 0.7152 * rgba[:, :, 1] + 0.0722 * rgba[:, :, 2]) / 255.0
    # Focus on upper 75% of sprite where flames / lantern glass live
    ys_grid, xs_grid = np.mgrid[0:h, 0:w]
    upper = (ys_grid < h * 0.76) & (alpha > 0.35)
    if not np.any(upper):
        return (0.0, 0.56)
    thresh = max(0.55, float(np.percentile(lum[upper], 92)))
    flame = upper & (lum >= thresh)
    if not np.any(flame):
        return (0.0, 0.56)
    weights = (lum[flame] - thresh + 0.05) * alpha[flame]
    cx = float(np.average(xs_grid[flame], weights=weights))
    cy = float(np.average(ys_grid[flame], weights=weights))
    # propLayer draws image at y = sp.y - size * 0.82 -> sp.y corresponds to image row 0.82 * h
    offset_x = (cx - w * 0.5) / float(w)
    height_above_foot = (0.82 * h - cy) / float(h)
    return (round(offset_x, 3), round(height_above_foot, 3))


def save_png_and_webp(img: Image.Image, dst_dir: Path, stem: str) -> tuple[int, int]:
    dst_dir.mkdir(parents=True, exist_ok=True)
    png_path = dst_dir / f"{stem}.png"
    webp_path = dst_dir / f"{stem}.webp"
    img.save(png_path, format="PNG", optimize=True)
    img.save(webp_path, format="WEBP", quality=90, alpha_quality=100, method=6)
    return png_path.stat().st_size, webp_path.stat().st_size


def measure_fringe_ratio(img: Image.Image, preserve_violet: bool = False) -> float:
    """Returns fraction of edge pixels with noticeable pink/magenta fringe."""
    rgba = np.array(img.convert("RGBA"), dtype=np.float32) / 255.0
    a = rgba[:, :, 3]
    edge = _dilate_mask(a < 0.95, 2) & (a > 0.05)
    total = int(np.sum(edge))
    if total == 0:
        return 0.0
    r, g, b = rgba[:, :, 0], rgba[:, :, 1], rgba[:, :, 2]
    m = np.minimum(r, b) - g
    if preserve_violet:
        pink = edge & (m > 0.28) & (r >= b * 0.92)
    else:
        pink = edge & (m > 0.22)
    return float(np.sum(pink)) / float(total)


def render_contact_sheets(
    items: list[tuple[str, Image.Image]],
    preview_dir: Path,
    prefix: str,
    tile_size: int = 160,
    cols: int = 8,
) -> None:
    if not items:
        return
    preview_dir.mkdir(parents=True, exist_ok=True)
    rows = (len(items) + cols - 1) // cols
    label_h = 18
    cell_h = tile_size + label_h
    for bg_name, bg_rgb, txt_rgb in (
        ("dark", (22, 20, 26), (225, 220, 210)),
        ("light", (236, 234, 228), (30, 28, 32)),
    ):
        sheet = Image.new("RGB", (cols * tile_size, rows * cell_h), bg_rgb)
        draw = ImageDraw.Draw(sheet)
        for idx, (name, img) in enumerate(items):
            r = idx // cols
            c = idx % cols
            x0 = c * tile_size
            y0 = r * cell_h
            thumb = img.resize((tile_size, tile_size), Image.Resampling.LANCZOS)
            sheet.paste(thumb, (x0, y0), thumb)
            short = name.replace("PROP_", "").replace("BREAK_", "B_").replace("DECOR_", "")
            draw.text((x0 + 4, y0 + tile_size + 2), short[:20], fill=txt_rgb)
            draw.rectangle([x0, y0, x0 + tile_size - 1, y0 + cell_h - 1], outline=(110, 110, 120))
        sheet.save(preview_dir / f"{prefix}_{bg_name}.jpg", quality=88)


def run_import(
    src_dir: Path,
    props_dst: Path,
    decors_dst: Path,
    preview_dir: Path | None,
    check_only: bool = False,
) -> int:
    sheets_by_name: dict[str, list[CellSpec]] = {}
    for spec in CELL_SPECS:
        sheets_by_name.setdefault(spec.sheet, []).append(spec)

    if check_only:
        errors: list[str] = []
        for spec in CELL_SPECS:
            dst_dir = props_dst if spec.out_kind == "prop" else decors_dst
            for ext in ("png", "webp"):
                p = dst_dir / f"{spec.name}.{ext}"
                if not p.exists():
                    errors.append(f"Missing {p}")
            png_p = dst_dir / f"{spec.name}.png"
            if png_p.exists():
                with Image.open(png_p) as im:
                    if im.size != (spec.size, spec.size):
                        errors.append(f"Wrong size {png_p.name}: {im.size} != {(spec.size, spec.size)}")
                    fringe = measure_fringe_ratio(im, spec.preserve_violet)
                    if fringe > 0.04:
                        errors.append(f"Pink fringe {png_p.name}: {fringe:.3f}")
        if errors:
            for e in errors:
                print(f"[FAIL] {e}")
            return 1
        print(f"[CHECK OK] All {len(CELL_SPECS)} props/decors verified.")
        return 0

    imported_props: list[tuple[str, Image.Image]] = []
    imported_decors: list[tuple[str, Image.Image]] = []
    missing_sheets: list[str] = []
    fringe_warnings: list[str] = []

    for sheet_name, specs in sheets_by_name.items():
        src_path = src_dir / f"{sheet_name}.png"
        if not src_path.exists():
            missing_sheets.append(str(src_path))
            continue
        with Image.open(src_path) as sheet_img:
            sheet_rgb = sheet_img.convert("RGB")
            print(f"[SHEET] {src_path.name}: {sheet_rgb.size[0]}x{sheet_rgb.size[1]}")
            for spec in specs:
                cell = slice_cell(sheet_rgb, spec.cell_index)
                out_img = key_and_fit_cell(cell, spec.size, spec.foot_ratio, spec.preserve_violet)
                dst_dir = props_dst if spec.out_kind == "prop" else decors_dst
                png_sz, webp_sz = save_png_and_webp(out_img, dst_dir, spec.name)
                fringe = measure_fringe_ratio(out_img, spec.preserve_violet)
                extra = ""
                if spec.is_flame:
                    fx, fy = measure_flame_anchor(out_img)
                    extra = f" flame=(dx={fx:+.3f}, h={fy:.3f})"
                flag = " [FRINGE!]" if fringe > 0.025 else ""
                if fringe > 0.025:
                    fringe_warnings.append(f"{spec.name}: fringe={fringe:.3f}")
                print(
                    f"  -> {spec.name:28s} {spec.size}x{spec.size} "
                    f"png={png_sz//1024:3d}KB webp={webp_sz//1024:2d}KB fringe={fringe:.3f}{extra}{flag}"
                )
                if spec.out_kind == "prop":
                    imported_props.append((spec.name, out_img))
                else:
                    imported_decors.append((spec.name, out_img))

    if preview_dir is not None:
        render_contact_sheets(imported_props, preview_dir, "props", tile_size=160, cols=7)
        render_contact_sheets(imported_decors, preview_dir, "decors", tile_size=128, cols=8)
        print(f"[PREVIEWS] Wrote dark/light inspection sheets to {preview_dir}")

    if missing_sheets:
        print(f"[WARN] Missing {len(missing_sheets)} sheet(s): {', '.join(Path(p).name for p in missing_sheets)}")
        return 2
    if fringe_warnings:
        print(f"[WARN] {len(fringe_warnings)} asset(s) above fringe threshold:")
        for w in fringe_warnings:
            print(f"  - {w}")
    print(f"[DONE] Imported {len(imported_props)} props and {len(imported_decors)} decors.")
    return 0


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description="Import painted 4x2 prop and decor sheets.")
    parser.add_argument("--src", type=Path, default=DEFAULT_SRC)
    parser.add_argument("--props-dst", type=Path, default=DEFAULT_PROPS_DST)
    parser.add_argument("--decors-dst", type=Path, default=DEFAULT_DECORS_DST)
    parser.add_argument("--preview-dir", type=Path, default=None)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args(argv)
    return run_import(args.src, args.props_dst, args.decors_dst, args.preview_dir, args.check)


if __name__ == "__main__":
    sys.exit(main())
