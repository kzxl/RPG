#!/usr/bin/env python3
"""Build anchored animation atlases from magenta-backed original artwork.

Requires Pillow and numpy. Examples (paths are supplied by the caller)::

    python tools/build_anim_sheets.py --raw RAW --preview PREVIEW --check
    python tools/build_anim_sheets.py MON001 --raw RAW --allow-shrink --check
    python tools/build_anim_sheets.py MON001 --raw RAW --stills MON001

Heroes require both <ID>_combat.png (4x4) and <ID>_run.png (4x2).
Multiple --raw directories are supported. Duplicate sources are rejected;
names containing _tryN are ignored. --check alone checks existing atlases.
Geometry and check JSON records are written to the preview directory only.
"""
from __future__ import annotations

import argparse
import json
import math
import re
import sys
import time
from concurrent.futures import ProcessPoolExecutor, as_completed
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parents[1]
CELL, FOOT, OPAQUE = 256, 236, 128
MONSTER_ROWS = ("idle", "move", "attack", "hit_death")
HERO_ROWS = ("idle", "run", "attack", "cast", "hit_death")
# Measured per-hero multipliers over the 256 px-normalised still scale so that
# idle frame 0 body height (hood/helmet crown without horns or staff, to sole)
# lands at 156 px +-3 across all five heroes; monsters keep the still rule.
HERO_SCALE_FACTORS: dict[str, float] = {
    "HERO_ASHWALKER_MALE": 0.993,
    "HERO_ASHWALKER_FEMALE": 1.011,
    "HERO_ASSASSIN": 0.907,
    "HERO_VANGUARD": 0.950,
    "HERO_ARCANIST": 0.942,
}
# Measured run-to-combat scale ratios so run frames keep the same head size as
# combat frames; factors multiply combat-image scale.
RUN_SCALE_OVERRIDES: dict[str, float] = {
    "HERO_ASHWALKER_MALE": 0.86,
    "HERO_ASHWALKER_FEMALE": 0.69,
    "HERO_ASSASSIN": 0.75,
    "HERO_VANGUARD": 0.64,
    "HERO_ARCANIST": 0.72,
}
# Optional per-ID attack/cast-to-combat scale overrides (multiply combat scale)
# when visual overlay against idle frame 0 differs by more than 2%.
ATTACK_SCALE_OVERRIDES: dict[str, float] = {}
CAST_SCALE_OVERRIDES: dict[str, float] = {}


def opacity_threshold(alpha: Image.Image):
    # Entirely translucent figures still need measurable geometry.
    return min(OPAQUE, max(24, round(alpha.getextrema()[1] * .5)))


def alpha_box(alpha: Image.Image):
    threshold = opacity_threshold(alpha)
    return alpha.point(lambda a: 255 if a >= threshold else 0).getbbox()


def opaque_box(image: Image.Image):
    return alpha_box(image.getchannel("A"))


def hue_saturation(rgb):
    """Vector HSV hue in degrees and saturation (RGB may be float)."""
    hi, lo = rgb.max(axis=2), rgb.min(axis=2)
    delta = hi - lo
    hue = np.zeros_like(hi, dtype=np.float32)
    for channel, offset in ((0, 0), (1, 2), (2, 4)):
        selected = (rgb[..., channel] == hi) & (delta > 0)
        value = (rgb[..., (channel+1) % 3] - rgb[..., (channel+2) % 3])
        hue[selected] = (value[selected] / delta[selected] + offset) * 60
    return hue % 360, delta / np.maximum(hi, 1)


def box_mean(values, radius):
    padded = np.pad(values, ((radius+1, radius), (radius+1, radius), (0, 0)))
    # Float64 is essential: subtracting large float32 prefix sums creates
    # coloured errors when a thin feature has only one or two nearby seeds.
    summed = padded.cumsum(axis=0, dtype=np.float64).cumsum(axis=1)
    width = 2 * radius + 1
    return (summed[width:, width:] - summed[:-width, width:]
            - summed[width:, :-width] + summed[:-width, :-width]) / (width * width)


def interior_estimate(rgb, seeds):
    """Normalised local paint, expanding only where narrow features lack a core.

    Integral box sums keep the work linear in image area; no per-pixel Python
    loops, global colour replacement, or propagation across entire sheets.
    """
    weighted = np.concatenate((rgb * seeds[..., None], seeds[..., None]), axis=2)
    estimate = rgb.copy()
    known = seeds.copy()
    for radius in (3, 7, 15, 31):
        average = box_mean(weighted, radius)
        fill = ~known & (average[..., 3] > .004)
        estimate[fill] = average[fill, :3] / average[fill, 3, None]
        known |= fill
    return estimate, known


def key_image(image: Image.Image) -> Image.Image:
    """Solve C = alpha*F + (1-alpha)*B against measured backdrop colour.

    Reliable nearby opaque paint estimates F. Key-coloured pixels are excluded
    from that estimate even several pixels inside a narrow finger or cape hem.
    Hue alone never removes paint: proximity to the key, local colour contrast,
    and alignment with the foreground/background mixing line also matter.
    """
    source = np.asarray(image.convert("RGBA"), dtype=np.float32)
    rgb, original_alpha = source[..., :3], source[..., 3] / 255
    # The dominant saturated magenta in a sparse sample is compression-safe.
    sample = rgb[::4, ::4].reshape(-1, 3)
    candidates = sample[(sample[:, 0] > 180) & (sample[:, 2] > 180) & (sample[:, 1] < 70)]
    if not len(candidates):
        return image.convert("RGBA")
    colours, counts = np.unique(candidates.astype(np.uint8), axis=0, return_counts=True)
    background = colours[counts.argmax()].astype(np.float32)
    distance = np.max(np.abs(rgb - background), axis=2)
    hue, saturation = hue_saturation(rgb)
    key_hue = (hue >= 285) & (hue <= 325) & (saturation > .35)
    support = (distance > 20) & (original_alpha > 0)
    core = np.asarray(Image.fromarray(support.astype(np.uint8)*255).filter(ImageFilter.MinFilter(7))) > 0
    seed_core = np.asarray(Image.fromarray(support.astype(np.uint8)*255).filter(ImageFilter.MinFilter(3))) > 0
    seeds = seed_core & (distance > 105) & ~((hue >= 280) & (hue <= 330) & (saturation > .22))
    estimate, known = interior_estimate(rgb, seeds)
    direction = estimate - background
    alpha = np.clip(np.sum((rgb-background)*direction, axis=2) /
                    np.maximum(np.sum(direction*direction, axis=2), 1), 0, 1)
    predicted = background + alpha[..., None]*direction
    residual = rgb - predicted
    contrast = np.linalg.norm(rgb-estimate, axis=2)
    fit = np.linalg.norm(residual, axis=2)
    # Full-colour violet/blue effects and low-saturation purple skin stay paint.
    spill = ((hue >= 280) & (hue <= 330) & (saturation > .22)
             & (distance < 250) & (contrast > 18))
    near_edge = np.asarray(Image.fromarray(support.astype(np.uint8)*255).filter(ImageFilter.MinFilter(17))) == 0
    excess = ((rgb[..., 0]+rgb[..., 2])/2-rgb[..., 1]
              - (estimate[..., 0]+estimate[..., 2])/2+estimate[..., 1])
    spill |= near_edge & (excess > 12) & (alpha < .97) & (fit < 120) & (distance < 245)
    edge = ~core & known & (fit < 65)
    solve = known & (edge | spill)
    matte = np.clip((distance-10)/90, 0, 1)
    matte = matte*matte*(3-2*matte)
    matte[solve] = alpha[solve] * np.clip((distance[solve]-10)/15, 0, 1)
    # Regularise F to the local paint estimate: dividing the residual by small
    # alpha amplifies channel noise into complementary green. Interior texture
    # remains original; only uncertain edges and detected spill use this prior.
    recovered = estimate.copy()
    # Source art can also carry a complementary green fringe. Only replace
    # green that disagrees with the deeper interior, preserving green paint.
    green = (hue >= 75) & (hue <= 165) & (saturation > .35) & near_edge
    if green.any():
        deep, deep_known = interior_estimate(rgb, core)
        green_excess = (rgb[..., 1]-(rgb[..., 0]+rgb[..., 2])/2
                        - deep[..., 1]+(deep[..., 0]+deep[..., 2])/2)
        green &= deep_known & (green_excess > 30) & (np.linalg.norm(rgb-deep, axis=2) > 40)
        recovered[green] = deep[green]
        solve |= green
    result = source.copy()
    result[solve, :3] = recovered[solve]
    matte[distance <= 15] = 0
    result[..., 3] = np.rint(matte*original_alpha*255)
    result = np.clip(result, 0, 255).astype(np.uint8)
    # Thick bright magenta-mixed halos (e.g. glowing cast crystals) become a
    # clean soft cyan-white glow; MinFilter(7) leaves normal AA edges untouched.
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    halo_cand = (r > 150) & (b > 175) & ((r + b) * .5 - g > 12) & (result[..., 3] > 0)
    halo_core = np.asarray(Image.fromarray(halo_cand.astype(np.uint8) * 255).filter(ImageFilter.MinFilter(7))) > 0
    if halo_core.any():
        zone = np.asarray(Image.fromarray(halo_core.astype(np.uint8) * 255).filter(ImageFilter.MaxFilter(41))) > 0
        kr, kg, kb = result[..., 0].astype(np.float32), result[..., 1].astype(np.float32), result[..., 2].astype(np.float32)
        kmag = (kr + kb) * .5 - kg
        halo = (halo_cand & zone) | (zone & (kmag > 10) & (result[..., 3] < 245))
        glow_a = np.rint((np.clip((g - 25) / 230, 0, 1) ** 1.5) * 175).astype(np.uint8)
        result[halo, :3] = (175, 245, 255)
        result[halo, 3] = np.minimum(result[halo, 3], glow_a[halo])
        near_halo = np.asarray(Image.fromarray(halo.astype(np.uint8) * 255).filter(ImageFilter.MaxFilter(5))) > 0
        fringe = near_halo & ~halo & (result[..., 3] > 0) & (kmag > 8) & (kr > kg + 5)
        if fringe.any():
            result[fringe, 0] = np.minimum(result[fringe, 0], result[fringe, 1])
    result[result[..., 3] == 0, :3] = 0
    return Image.fromarray(result)


def spill_measure(image):
    """Visible-pixel shares of locally anomalous magenta and green at edges.

    Six-pixel band includes narrow parts in their entirety. Compare with a
    nearby eroded interior, excluding highly saturated key/green candidates.
    The 0.08% limit catches the original MON001 while allowing isolated codec
    noise. Blue/violet fire and uniformly purple materials are not anomalies.
    """
    arr = np.asarray(image.convert("RGBA"))
    rgb = arr[..., :3].astype(np.float32)
    visible = arr[..., 3] > 40
    mask = Image.fromarray(visible.astype(np.uint8)*255)
    band = visible & (np.asarray(mask.filter(ImageFilter.MinFilter(13))) == 0)
    hue, saturation = hue_saturation(rgb)
    pink = (hue >= 285) & (hue <= 325) & (saturation > .35)
    green = (hue >= 75) & (hue <= 165) & (saturation > .35)
    core = np.asarray(mask.filter(ImageFilter.MinFilter(7))) > 0
    # Ignore edge green when that hue already occurs in the opaque interior
    # (genuine green paint such as assassin blades or cyan-green ice).
    interior = (arr[..., 3] >= OPAQUE) & core & (saturation > .30)
    if interior.any() and green.any():
        hist = np.bincount(np.floor(hue[interior]).astype(np.int32) % 360, minlength=360)
        window = np.convolve(np.concatenate((hist[-10:], hist, hist[:10])),
                             np.ones(21, dtype=np.int32), mode="valid")
        green &= ~(window >= 20)[np.floor(hue).astype(np.int32) % 360]
    estimate, known = interior_estimate(rgb, core)
    local_hue, local_sat = hue_saturation(estimate)
    hue_delta = np.abs((hue-local_hue+180) % 360-180)
    contrast = np.linalg.norm(rgb-estimate, axis=2)
    anomaly = band & known & (contrast > 40) & ((hue_delta > 28) | (saturation-local_sat > .22))
    chroma = (rgb[..., 0]+rgb[..., 2])/2-rgb[..., 1]
    local_chroma = (estimate[..., 0]+estimate[..., 2])/2-estimate[..., 1]
    pink &= chroma-local_chroma > 30
    green &= local_chroma-chroma > 30
    count = max(1, int(visible.sum()))
    return {"visible_pixels": count, "magenta_spill_pixels": int((pink & anomaly).sum()),
            "green_spill_pixels": int((green & anomaly).sum()),
            "magenta_spill_ratio": float((pink & anomaly).sum()/count),
            "green_spill_ratio": float((green & anomaly).sum()/count)}


def components(mask: np.ndarray):
    """Eight-connected components using scanline runs and union/find.

    No grid crops: a component can cross the nominal cell boundary intact.
    Scanline runs also avoid a Python object/queue entry for every pixel.
    """
    parent, runs, previous = [], [], []

    def find(n):
        while parent[n] != n:
            parent[n] = parent[parent[n]]
            n = parent[n]
        return n

    for y, line in enumerate(mask):
        changes = np.diff(np.pad(line.astype(np.int8), (1, 1)))
        starts, ends = np.flatnonzero(changes == 1), np.flatnonzero(changes == -1)
        current, j = [], 0
        for x0, x1 in zip(starts.tolist(), ends.tolist()):
            n = len(parent)
            parent.append(n)
            runs.append((y, x0, x1))
            while j < len(previous) and previous[j][1] < x0:
                j += 1
            k = j
            while k < len(previous) and previous[k][0] <= x1:
                parent[find(previous[k][2])] = find(n)
                k += 1
            current.append((x0, x1, n))
        previous = current
    groups = {}
    for n, run in enumerate(runs):
        groups.setdefault(find(n), []).append(run)
    output = []
    for group in groups.values():
        area = sum(x1 - x0 for _, x0, x1 in group)
        box = (min(x0 for _, x0, _ in group), group[0][0],
               max(x1 for _, _, x1 in group), group[-1][0] + 1)
        cx = sum((x0 + x1 - 1) * .5 * (x1 - x0) for _, x0, x1 in group) / area
        cy = sum(y * (x1 - x0) for y, x0, x1 in group) / area
        output.append({"area": area, "box": box, "centre": (cx, cy), "runs": group})
    return sorted(output, key=lambda c: c["area"], reverse=True)


def body_geometry(image: Image.Image):
    alpha = np.asarray(image.getchannel("A"))
    box = opaque_box(image)
    if box is None:
        raise ValueError("frame has no opaque body")
    x0, y0, x1, y1 = box
    threshold = opacity_threshold(image.getchannel("A"))
    solid = Image.fromarray(np.uint8(alpha >= threshold) * 255)
    eroded = np.asarray(solid.filter(ImageFilter.MinFilter(5))) > 0
    band = eroded.copy()
    band[:y0 + round((y1 - y0) * .18)] = False
    band[y0 + round((y1 - y0) * .68):] = False
    # Squared column mass favours a thick torso over thin weapons and capes.
    weights = band.sum(axis=0).astype(float) ** 2
    centre = float(np.dot(np.arange(image.width), weights) / weights.sum()) if weights.sum() else (x0 + x1 - 1) / 2
    foot = y1 - 1
    # Upper-body area-equivalent length is less sensitive to a single sword.
    upper = eroded[y0:y0 + max(1, round((y1 - y0) * .35))]
    shoulder = math.sqrt(max(1, int(upper.sum())))
    return centre, foot, shoulder


def split_image(path: Path, rows: int):
    with Image.open(path) as raw:
        keyed = key_image(raw)
    w, h = keyed.size
    alpha = np.asarray(keyed.getchannel("A"))
    pieces = components(alpha >= 24)
    minimum = w / 4 * h / rows * .025
    figures = [c for c in pieces if c["area"] >= minimum]
    if len(figures) != 4 * rows:
        sizes = [c["area"] for c in pieces[:4 * rows + 5]]
        raise ValueError(f"{path.name}: expected {4 * rows} figures, found {len(figures)} "
                         f"(major component threshold {minimum:.0f}; largest areas {sizes}). "
                         "Touching figures or disconnected large effects require source cleanup.")
    assigned = {}
    for figure in figures:
        cx, cy = figure["centre"]
        cell = (min(rows - 1, int(cy / h * rows)), min(3, int(cx / w * 4)))
        if cell in assigned:
            raise ValueError(f"{path.name}: multiple figures have centres in row {cell[0]+1}, column {cell[1]+1}")
        assigned[cell] = [figure]
    if len(assigned) != rows * 4:
        raise ValueError(f"{path.name}: missing figure centres in the expected grid")
    dropped = 0
    for piece in pieces:
        if piece["area"] >= minimum:
            continue
        if piece["area"] < max(4, w * h / 1_000_000 * 2):
            dropped += piece["area"]
            continue
        # Closest figure silhouette (not a blindly sliced grid cell).
        px, py = piece["centre"]
        def separation(cell):
            return min(max(x0 - px, 0, px - (x1 - 1)) ** 2 + (y - py) ** 2
                       for y, x0, x1 in assigned[cell][0]["runs"])
        nearest = min(assigned, key=separation)
        assigned[nearest].append(piece)
    rgba = np.asarray(keyed)
    frames = []
    for row in range(rows):
        for col in range(4):
            parts = assigned[row, col]
            x0 = max(0, min(c["box"][0] for c in parts) - 3)
            y0 = max(0, min(c["box"][1] for c in parts) - 3)
            x1 = min(w, max(c["box"][2] for c in parts) + 3)
            y1 = min(h, max(c["box"][3] for c in parts) + 3)
            ownership = Image.new("L", (x1 - x0, y1 - y0))
            draw = ImageDraw.Draw(ownership)
            for part in parts:
                for y, a, b in part["runs"]:
                    draw.line((a - x0, y - y0, b - 1 - x0, y - y0), fill=255)
            support = np.asarray(ownership.filter(ImageFilter.MaxFilter(7))) > 0
            crop = rgba[y0:y1, x0:x1].copy()
            crop[~support] = 0
            frame = Image.fromarray(crop)
            # Geometry uses the major figure only, excluding loose effects.
            main = parts[0]
            main_mask = Image.new("L", frame.size)
            draw = ImageDraw.Draw(main_mask)
            for y, a, b in main["runs"]:
                draw.line((a - x0, y - y0, b - 1 - x0, y - y0), fill=255)
            body = crop.copy()
            body[np.asarray(main_mask) == 0] = 0
            body_image = Image.fromarray(body)
            cx, foot, shoulder = body_geometry(body_image)
            frames.append({"image": frame, "origin": (x0, y0), "centre": cx,
                           "foot": foot, "shoulder": shoulder, "row": row, "col": col,
                           "source": path.name, "body_alpha": body_image.getchannel("A")})
    print(f"{path.name}: {len(figures)} figures, {sum(len(v)-1 for v in assigned.values())} loose parts, {dropped} speck pixels dropped")
    return frames


def reference_size(path: Path):
    with Image.open(path) as image:
        box = opaque_box(image.convert("RGBA"))
        if box is None:
            raise ValueError(f"{path}: still has no opaque pixels")
        w, h = image.size
        norm_w = (box[2] - box[0]) * (CELL / w)
        norm_h = (box[3] - box[1]) * (CELL / h)
        return (norm_w + norm_h) / 2, box


def body_height(frame):
    """Crown-to-sole height in the central body strip, ignoring side weapons/capes."""
    alpha = np.asarray(frame["body_alpha"])
    threshold = opacity_threshold(frame["body_alpha"])
    box = alpha_box(frame["body_alpha"])
    half = (box[3] - box[1]) * .20
    x0 = max(0, int(round(frame["centre"] - half)))
    x1 = min(alpha.shape[1], int(round(frame["centre"] + half)))
    ys = np.nonzero(alpha[:, x0:x1] >= threshold)[0]
    return int(ys.max()) - int(ys.min()) + 1 if len(ys) else box[3] - box[1]


def stance_geometry(frame):
    """Midpoint and sole y of the planted legs, ignoring weapons and capes."""
    alpha = np.asarray(frame["body_alpha"])
    threshold = opacity_threshold(frame["body_alpha"])
    solid = Image.fromarray(np.uint8(alpha >= threshold) * 255)
    eroded = np.asarray(solid.filter(ImageFilter.MinFilter(5))) > 0
    box = alpha_box(frame["body_alpha"])
    y0, y1 = box[1], box[3]
    h = y1 - y0
    band = eroded[y1 - round(h * .28):y1, :]
    touches_ground = eroded[y1 - round(h * .10):y1, :].any(axis=0)
    col_sum = band.sum(axis=0)
    leg_cols = (col_sum >= band.shape[0] * .45) & touches_ground
    if not leg_cols.any():
        leg_cols = (col_sum >= band.shape[0] * .25) & touches_ground
    changes = np.diff(np.pad(leg_cols.astype(np.int8), (1, 1)))
    starts, ends = np.flatnonzero(changes == 1), np.flatnonzero(changes == -1)
    segs = [(int(s), int(e), (s + e - 1) / 2.0) for s, e in zip(starts, ends) if e - s >= 5]
    if not segs:
        return frame["centre"], frame["foot"]
    cx = frame["centre"]
    left = [s for s in segs if s[2] <= cx]
    right = [s for s in segs if s[2] > cx]
    if left and right:
        chosen = [max(left, key=lambda s: s[2]), min(right, key=lambda s: s[2])]
    else:
        chosen = sorted(segs, key=lambda s: abs(s[2] - cx))[:2]
    mid = (chosen[0][2] + chosen[-1][2]) / 2.0
    foot_cols = np.zeros(alpha.shape[1], dtype=bool)
    for s, e, _ in chosen:
        foot_cols[max(0, s - 16):min(alpha.shape[1], e + 24)] = True
    ys = np.nonzero((alpha >= threshold) & foot_cols[None, :])[0]
    foot = int(ys.max()) if len(ys) else frame["foot"]
    return mid, foot


def anchor_action_row(frames):
    """Anchor an 8-frame attack/cast row by planted stance so guard matches idle."""
    f0_mid, _ = stance_geometry(frames[0])
    offset = frames[0]["centre"] - f0_mid
    for frame in frames:
        mid, foot = stance_geometry(frame)
        frame["centre"] = mid + offset
        frame["foot"] = foot


def placement(frame, scale, ground, allow_shift=False):
    image = frame["image"]
    width, height = max(1, round(image.width * scale)), max(1, round(image.height * scale))
    sx, sy = width / image.width, height / image.height
    x = round(128 - frame["centre"] * sx)
    resized = image.resize((width, height), Image.Resampling.LANCZOS)
    body_alpha = frame["body_alpha"].resize((width, height), Image.Resampling.LANCZOS)
    body_box = alpha_box(body_alpha)
    src_body_foot = alpha_box(frame["body_alpha"])[3] - 1
    foot_offset = round((src_body_foot - frame["foot"]) * sy) if frame["foot"] != src_body_foot else 0
    # Anchor the resampled silhouette, avoiding a one-pixel rounding drift.
    lift = round((ground - frame["origin"][1] - frame["foot"]) * sy)
    y = FOOT - (body_box[3] - 1) + foot_offset - lift
    # Discard almost invisible resampling ringing; retain all visible soft alpha.
    arr = np.array(resized)
    arr[arr[..., 3] < 4] = 0
    resized = Image.fromarray(arr)
    box = resized.getbbox()
    bounds = (x + box[0], y + box[1], x + box[2], y + box[3])
    raw_overflow = (max(0, 1 - bounds[0]), max(0, 1 - bounds[1]),
                    max(0, bounds[2] - 255), max(0, bounds[3] - 255))
    shift_x = 0
    if allow_shift and (bounds[0] < 1 or bounds[2] > 255) and (box[2] - box[0]) <= 254:
        shift_x = (1 - bounds[0]) if bounds[0] < 1 else (255 - bounds[2])
        x += shift_x
        bounds = (x + box[0], y + box[1], x + box[2], y + box[3])
    overflow = (max(0, 1 - bounds[0]), max(0, 1 - bounds[1]),
                max(0, bounds[2] - 255), max(0, bounds[3] - 255))
    return resized, x, y, overflow, FOOT - lift, shift_x, raw_overflow


def build_character(character, sources, args):
    hero = character.startswith("HERO_")
    combat_key = "combat" if hero else "all"
    if combat_key not in sources or (hero and "run" not in sources):
        raise ValueError(f"{character}: need {'both _combat.png and _run.png' if hero else '_all.png'}; incomplete atlas will not be written")
    if not hero and "cast" in sources:
        raise ValueError(f"{character}: _cast sheet is only supported for heroes")
    combat = split_image(sources[combat_key], 4)
    still = args.still_dir / f"{character}.png"
    mean_size, still_box = reference_size(still)
    idle_box = opaque_box(combat[0]["image"])
    idle_mean = ((idle_box[2] - idle_box[0]) + (idle_box[3] - idle_box[1])) / 2
    hero_factor = HERO_SCALE_FACTORS.get(character, 1.0) if hero else 1.0
    target_idle_mean = mean_size * .72 * hero_factor
    combat_scale = target_idle_mean / idle_mean
    scales = {combat_key: combat_scale}
    row_groups = [combat_key] * (5 if hero else 4)
    if hero:
        run = split_image(sources["run"], 2)
        # Median over idle and run poses rejects a single raised arm/weapon.
        ratio = float(np.median([f["shoulder"] for f in combat[:4]]) /
                      np.median([f["shoulder"] for f in run]))
        scales["run"] = combat_scale * RUN_SCALE_OVERRIDES.get(character, ratio)
        rows = [combat[:4], run, combat[4:8], combat[8:12], combat[12:16]]
        row_groups[1] = "run"
    else:
        rows = [combat[i:i+4] for i in range(0, 16, 4)]
    for kind, row_idx, overrides in (("attack", 2, ATTACK_SCALE_OVERRIDES),
                                     ("cast", 3, CAST_SCALE_OVERRIDES)):
        if kind in sources:
            frames = split_image(sources[kind], 2)
            ratio = body_height(combat[0]) / body_height(frames[0])
            scales[kind] = combat_scale * overrides.get(character, ratio)
            anchor_action_row(frames)
            rows[row_idx] = frames
            row_groups[row_idx] = kind
    entries = []
    for row, frames in enumerate(rows):
        if row == len(rows) - 1:
            for frame in frames:
                frame["body_alpha"] = frame["image"].getchannel("A")
                frame["foot"] = opaque_box(frame["image"])[3] - 1
        group = row_groups[row]
        for col, frame in enumerate(frames):
            # Run's two source rows become one eight-frame output row. Each
            # source row has its own coordinate origin and ground reference.
            peers = [f for f in frames if f["row"] == frame["row"]]
            ground = max(f["origin"][1] + f["foot"] for f in peers)
            own_ground = frame["origin"][1] + frame["foot"]
            use_own = row == len(rows) - 1 or group in ("attack", "cast")
            entries.append((row, col, frame, group, own_ground if use_own else ground))
    shrink = 1.0
    while True:
        failures = []
        for row, col, frame, group, ground in entries:
            allow_shift = hero or group in ("attack", "cast")
            result = placement(frame, scales[group] * shrink, ground, allow_shift=allow_shift)
            if any(result[3]):
                failures.append((frame["source"], row, col, result[3]))
        if not failures:
            break
        if (not args.allow_shrink and not hero) or shrink < .1:
            source, row, col, overflow = failures[0]
            raise ValueError(f"{source}: output row {row+1}, column {col+1} overflows "
                             f"left/top/right/bottom by {overflow} pixels. Use --allow-shrink to record a smaller character scale.")
        shrink *= .985
    cols = max(len(row) for row in rows)
    sheet = Image.new("RGBA", (CELL * cols, CELL * len(rows)))
    records, shifted = [], []
    row_names = HERO_ROWS if hero else MONSTER_ROWS
    for row, col, frame, group, ground in entries:
        allow_shift = hero or group in ("attack", "cast")
        resized, x, y, _, foot, shift_x, raw_overflow = placement(frame, scales[group] * shrink, ground, allow_shift=allow_shift)
        cell = Image.new("RGBA", (CELL, CELL))
        cell.alpha_composite(resized, (x, y))
        sheet.paste(cell, (col * CELL, row * CELL))
        if shift_x or any(raw_overflow):
            shifted.append({"row": row, "row_name": row_names[row], "column": col,
                            "shift_x": shift_x, "raw_overflow": list(raw_overflow)})
        records.append({"row": row, "column": col, "source": frame["source"],
                        "source_row": frame["row"], "source_column": frame["col"],
                        "foot_y": foot, "opaque_box": opaque_box(cell), "shift_x": shift_x,
                        "raw_overflow": list(raw_overflow),
                        "body_centre_x": round(x + frame["centre"] * resized.width / frame["image"].width, 3)})
    out = args.output / f"{character}.webp"
    out.parent.mkdir(parents=True, exist_ok=True)
    sheet.save(out, "WEBP", lossless=True, method=3, exact=True)
    with Image.open(out) as decoded:
        if not np.array_equal(np.asarray(decoded.convert("RGBA"))[..., 3], np.asarray(sheet)[..., 3]):
            raise ValueError(f"{out}: WebP alpha did not round-trip exactly")
    metadata = {"id": character, "size": list(sheet.size), "cell_size": CELL,
                "rows": list(row_names),
                "expected_counts": [len(row) for row in rows], "scales": scales,
                "hero_scale_factor": hero_factor,
                "shrink_factor": shrink, "effective_scales": {k: v * shrink for k, v in scales.items()},
                "still_opaque_box": still_box, "target_idle_mean": target_idle_mean,
                "actual_idle_mean": sum((records[0]["opaque_box"][i+2] - records[0]["opaque_box"][i]) for i in (0, 1)) / 2,
                "shifted_frames": shifted,
                "frames": records, "alpha_roundtrip_exact": True}
    if args.preview:
        args.preview.mkdir(parents=True, exist_ok=True)
        (args.preview / f"{character}.json").write_text(json.dumps(metadata, indent=2) + "\n", encoding="utf-8")
    if args.preview:
        previews(sheet, metadata, args.preview)
    notes = []
    if shifted:
        notes.append("shifted " + ", ".join(f"{s['row_name']}[{s['column']}] {s['shift_x']:+d}px" for s in shifted))
    if shrink < 1.0:
        notes.append(f"shrunk {shrink:.5f}")
    extra = f" ({'; '.join(notes)})" if notes else ""
    print(f"{character}: {sheet.width}x{sheet.height}, idle target/actual {target_idle_mean:.2f}/{metadata['actual_idle_mean']:.2f}px, shrink {shrink:.5f}{extra}")
    return combat[0]["image"], still_box, metadata


def previews(sheet, metadata, directory):
    directory.mkdir(parents=True, exist_ok=True)
    character = metadata["id"]
    contact = Image.new("RGB", (sheet.width, sheet.height + 24 * len(metadata["rows"])), "#808080")
    draw = ImageDraw.Draw(contact)
    for row, name in enumerate(metadata["rows"]):
        y = row * (CELL + 24)
        draw.text((8, y + 5), f"{character}: {name}", fill="white")
        for col in range(sheet.width // CELL):
            frame = sheet.crop((col*CELL, row*CELL, (col+1)*CELL, (row+1)*CELL))
            contact.paste(frame, (col*CELL, y+24), frame)
            draw.line((col*CELL, y+24+FOOT, (col+1)*CELL-1, y+24+FOOT), fill="#929292")
            draw.line((col*CELL+128, y+24, col*CELL+128, y+24+CELL-1), fill="#898989")
    contact.save(directory / f"{character}_contact.png")
    for row, count in enumerate(metadata["expected_counts"]):
        frames = []
        for col in range(count):
            frame = sheet.crop((col*CELL, row*CELL, (col+1)*CELL, (row+1)*CELL))
            bg = Image.new("RGB", frame.size, "#808080")
            bg.paste(frame, mask=frame.getchannel("A"))
            frames.append(bg)
        name = metadata["rows"][row]
        duration = 140 if name == "idle" else 110 if name == "hit_death" else 90
        frames[0].save(directory / f"{character}_{name}.gif", save_all=True,
                       append_images=frames[1:], duration=duration, loop=0, disposal=2)
    # Dark and bright composites expose key spill that a grey preview can hide.
    comparison = Image.new("RGB", (CELL*8, CELL*2))
    for r, colour in enumerate(("#101010", "#f8f8f8")):
        for c in range(8):
            i = round(c * (len(metadata["frames"])-1) / 7)
            record = metadata["frames"][i]
            x, y = record["column"]*CELL, record["row"]*CELL
            frame = sheet.crop((x, y, x+CELL, y+CELL))
            bg = Image.new("RGB", frame.size, colour)
            bg.paste(frame, mask=frame.getchannel("A"))
            comparison.paste(bg, (c*CELL, r*CELL))
    comparison.save(directory / f"{character}_edges.png")


def check_sheet(path: Path, meta=None, preview=None):
    if meta is None:
        record_path = (preview / path.with_suffix(".json").name) if preview else path.with_suffix(".json")
        meta = json.loads(record_path.read_text(encoding="utf-8")) if record_path.exists() else None
    with Image.open(path) as opened:
        sheet = opened.convert("RGBA")
    hero = path.stem.startswith("HERO_")
    valid_sizes = ((2048, 1280),) if hero else ((1024, 1024), (2048, 1024))
    cols = sheet.width // CELL
    if hero:
        valid_counts = ([4, 8, a, c, 4] for a in (4, 8) for c in (4, 8))
        valid_counts = list(valid_counts)
    else:
        valid_counts = [[4, 4, 8, 4]] if sheet.size == (2048, 1024) else [[4, 4, 4, 4]]
    if meta and meta.get("expected_counts") in valid_counts:
        expected_counts = meta["expected_counts"]
    elif hero:
        def row_count(r):
            tail = sheet.crop((4 * CELL, r * CELL, 8 * CELL, (r + 1) * CELL)).getchannel("A")
            return 8 if tail.getbbox() else 4
        expected_counts = [4, 8, row_count(2), row_count(3), 4]
    else:
        expected_counts = valid_counts[0]
    errors, magenta, occupied, centre_error = [], 0, 0, 0
    if sheet.size not in valid_sizes or (meta and meta["expected_counts"] not in valid_counts):
        errors.append("wrong atlas dimensions or expected frame counts")
    records = {(f["row"], f["column"]): f for f in meta["frames"]} if meta else {}
    for row, count in enumerate(expected_counts):
        for col in range(cols):
            cell = sheet.crop((col*CELL, row*CELL, (col+1)*CELL, (row+1)*CELL))
            arr = np.asarray(cell)
            alpha = arr[..., 3]
            if col >= count:
                if alpha.any():
                    errors.append(f"row {row+1} column {col+1}: unused cell not empty")
                continue
            label = f"row {row+1} column {col+1}"
            box = opaque_box(cell)
            if box is None:
                errors.append(f"{label}: empty expected cell")
                continue
            if np.any(alpha[[0, -1], :] >= OPAQUE) or np.any(alpha[:, [0, -1]] >= OPAQUE):
                errors.append(f"{label}: opaque edge pixel")
            if meta is None:
                if row == len(expected_counts)-1 and abs(box[3]-1-FOOT) > 1:
                    errors.append(f"{label}: final-row lowest point is not at {FOOT}")
                continue
            record = records.get((row, col))
            if record is None:
                errors.append(f"{label}: missing geometry record")
                continue
            if tuple(box) != tuple(record["opaque_box"]):
                errors.append(f"{label}: decoded alpha bounds disagree with recorded geometry")
            foot = record["foot_y"]
            if foot > FOOT+1 or (row == len(expected_counts)-1 and abs(foot-FOOT)>1):
                errors.append(f"{label}: invalid foot anchor {foot}")
            if row == len(expected_counts)-1 and abs(box[3]-1-FOOT) > 1:
                errors.append(f"{label}: final-row lowest point is not at {FOOT}")
            threshold = opacity_threshold(cell.getchannel("A"))
            if not 0 <= foot < CELL or not np.any(alpha[max(0, foot-2):min(CELL, foot+3)] >= threshold):
                errors.append(f"{label}: recorded foot has no opaque support")
            centre_error = max(centre_error, abs(record["body_centre_x"] - (128 + record.get("shift_x", 0))))
            if centre_error > .51:
                errors.append(f"{label}: body centre outside half-pixel tolerance")
            solid = alpha >= 64
            pink = (arr[..., 0] > 180) & (arr[..., 2] > 180) & (arr[..., 1] < 70)
            pink &= np.abs(arr[..., 0].astype(int) - arr[..., 2].astype(int)) < 45
            magenta += int((pink & solid).sum())
            occupied += int(solid.sum())
        feet = [f["foot_y"] for f in meta["frames"] if f["row"] == row] if meta else [FOOT]
        if not feet or abs(max(feet) - FOOT) > 1:
            errors.append(f"row {row+1}: no grounded frame at {FOOT}")
    ratio = magenta / max(1, occupied)
    if ratio > .001:
        errors.append(f"leftover magenta {ratio:.3%} exceeds 0.1%")
    if meta and abs(meta["actual_idle_mean"] - meta["target_idle_mean"] * meta["shrink_factor"]) > 2:
        errors.append("idle scale differs from reference target by more than 2 pixels")
    spill = spill_measure(sheet)
    for colour in ("magenta", "green"):
        if spill[f"{colour}_spill_ratio"] > .0008:
            errors.append(f"{colour} edge spill {spill[f'{colour}_spill_ratio']:.3%} exceeds 0.08%")
    report = {**spill, "file": path.name, "passed": not errors, "errors": errors,
              "occupied_pixels": occupied, "magenta_pixels": magenta,
              "magenta_ratio": ratio, "max_body_centre_error": round(centre_error, 3),
              "frames": len(records) if meta else sum(expected_counts),
              "geometry_records_available": meta is not None,
              "foot_range": [min(f["foot_y"] for f in meta["frames"]), max(f["foot_y"] for f in meta["frames"])] if meta else None}
    if preview:
        preview.mkdir(parents=True, exist_ok=True)
        (preview / path.with_suffix(".check.json").name).write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report))
    if errors:
        raise ValueError(f"{path.name}: verification failed: {'; '.join(errors)}")


def rebuild_still(character, idle, box, directory):
    # Keep exactly the current opaque box; do not invoke unless explicitly named.
    source_box = opaque_box(idle)
    cropped = idle.crop(source_box)
    resized = cropped.resize((box[2]-box[0], box[3]-box[1]), Image.Resampling.LANCZOS)
    canvas = Image.new("RGBA", (CELL, CELL))
    canvas.paste(resized, (box[0], box[1]))
    if opaque_box(canvas) != tuple(box):
        raise ValueError(f"{character}: rebuilt still would change its opaque box")
    canvas.save(directory / f"{character}.png")
    canvas.save(directory / f"{character}.webp", "WEBP", quality=90, exact=True, method=6)


def process_character(character, sources, args):
    metadata = None
    if args.raw:
        idle, box, metadata = build_character(character, sources, args)
        if character in args.stills:
            rebuild_still(character, idle, box, args.still_dir)
    elif not args.check:
        raise ValueError("use --raw to build or --check to validate existing atlases")
    if args.check:
        check_sheet(args.output / f"{character}.webp", metadata, args.preview)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("ids", nargs="*", help="optional exact IDs to build/check")
    parser.add_argument("--raw", type=Path, action="append", default=[], help="raw directory; repeatable")
    parser.add_argument("--output", type=Path, default=ROOT / "assets/sprites/anim")
    parser.add_argument("--still-dir", type=Path, default=ROOT / "assets/sprites/combatants")
    parser.add_argument("--allow-shrink", action="store_true", help="reduce all scales for a character together to avoid overflow")
    parser.add_argument("--stills", nargs="+", default=[], metavar="ID", help="explicit IDs whose existing stills may be rebuilt")
    parser.add_argument("--preview", type=Path)
    parser.add_argument("--jobs", type=int, choices=range(1, 5), default=4, help="worker processes (1-4)")
    parser.add_argument("--check", action="store_true", help="validate generated or existing sheets; nonzero on any failure")
    args = parser.parse_args(argv)
    sources = {}
    for directory in args.raw:
        if not directory.is_dir():
            parser.error(f"raw directory does not exist: {directory}")
        for path in sorted(directory.iterdir()):
            if re.search(r"_try\d+", path.stem, re.I):
                continue
            match = re.fullmatch(r"(.+)_(all|combat|run|attack|cast)\.(png|jpe?g|webp)", path.name, re.I)
            if not match:
                continue
            character, kind = match[1], match[2].lower()
            bucket = sources.setdefault(character, {})
            if kind in bucket:
                parser.error(f"duplicate source for {character} {kind}: {bucket[kind]} and {path}")
            bucket[kind] = path
    available = sorted(sources) if args.raw else sorted(p.stem for p in args.output.glob("*.webp"))
    ids = args.ids or available
    if not ids:
        parser.error("no matching characters; provide --raw or existing output sheets")
    if set(args.stills) - set(ids):
        parser.error("--stills IDs must also be selected for building")
    if args.stills and not args.raw:
        parser.error("--stills requires --raw")
    failures = []
    started = time.perf_counter()
    with ProcessPoolExecutor(max_workers=min(4, args.jobs, len(ids))) as pool:
        pending = {pool.submit(process_character, character, sources.get(character, {}), args): character for character in ids}
        for future in as_completed(pending):
            character = pending[future]
            try:
                future.result()
            except (ValueError, OSError, KeyError) as exc:
                failures.append(character)
                print(f"ERROR: {character}: {exc}", file=sys.stderr)
    print(f"Processed {len(ids)} characters in {time.perf_counter()-started:.2f}s ({min(4, args.jobs, len(ids))} workers)")
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
