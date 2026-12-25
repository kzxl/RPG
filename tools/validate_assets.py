#!/usr/bin/env python3
"""
Automated QA validator for sprite sheets, foot-anchor alignment, WebP parity,
alpha cleanliness, and IP-clean playbook/manifest metadata.
"""

from __future__ import annotations

import json
import re
import sys
from pathlib import Path

from PIL import Image

REPO_ROOT = Path(__file__).resolve().parent.parent
ASSETS_DIR = REPO_ROOT / "assets"
SHEETS_MANIFEST = ASSETS_DIR / "sprites" / "sheets" / "sheets_manifest.json"
CI_WORKFLOW = REPO_ROOT / ".github" / "workflows" / "ci.yml"


def load_ci_ip_pattern() -> re.Pattern[str] | None:
    """Loads the canonical IP compliance regex from `.github/workflows/ci.yml` as single source of truth."""
    if not CI_WORKFLOW.exists():
        return None
    text = CI_WORKFLOW.read_text(encoding="utf-8")
    m = re.search(r'git grep -n -i -E "([^"]+)"', text)
    return re.compile(m.group(1), re.IGNORECASE) if m else None


BANNED_IP_RE = load_ci_ip_pattern()


def bottom_opaque_margin(img: Image.Image, alpha_min: int = 20) -> int:
    rgba = img.convert("RGBA")
    px = rgba.load()
    w, h = rgba.size
    for y in range(h - 1, -1, -1):
        for x in range(w):
            if px[x, y][3] >= alpha_min:
                return (h - 1) - y
    return h


def main() -> int:
    errors: list[str] = []
    warnings: list[str] = []

    # 1. Validate sheets_manifest.json
    if not SHEETS_MANIFEST.exists():
        errors.append(f"Missing sheets manifest: {SHEETS_MANIFEST}")
    else:
        data = json.loads(SHEETS_MANIFEST.read_text(encoding="utf-8"))
        for key, url in data.get("sheets", {}).items():
            p = REPO_ROOT / url.lstrip("/")
            if not p.exists():
                errors.append(f"Sheet missing for '{key}': {p}")
        for key, entry in data.get("entities", {}).items():
            p = REPO_ROOT / entry["url"].lstrip("/")
            if not p.exists():
                errors.append(f"Entity sheet missing for '{key}': {p}")
                continue
            with Image.open(p) as im:
                ew = entry["cols"] * entry["frameWidth"]
                eh = entry["rows"] * entry["frameHeight"]
                if im.size != (ew, eh):
                    errors.append(f"Sheet size mismatch for '{key}': {im.size} != {(ew, eh)}")
                if im.mode != "RGBA":
                    errors.append(f"Sheet mode for '{key}' is {im.mode}, expected RGBA")
            for anim_name, clip in entry.get("animations", {}).items():
                if not (0 <= clip["row"] < entry["rows"]):
                    errors.append(f"Entity '{key}' anim '{anim_name}' row {clip['row']} out of bounds")
        for key, entry in data.get("vfxSheets", {}).items():
            p = REPO_ROOT / entry["url"].lstrip("/")
            if not p.exists():
                errors.append(f"VFX sheet missing for '{key}': {p}")
                continue
            with Image.open(p) as im:
                ew = entry["cols"] * entry["frameWidth"]
                eh = entry["rows"] * entry["frameHeight"]
                if im.size != (ew, eh):
                    errors.append(f"VFX sheet size mismatch for '{key}': {im.size} != {(ew, eh)}")

    # 2. Validate WebP parity across runtime directories
    checked_webp = 0
    for rel in ("sprites", "icons", "ui", "vfx"):
        base = ASSETS_DIR / rel
        if not base.exists():
            continue
        for png in sorted(base.rglob("*.png")):
            webp = png.with_suffix(".webp")
            if not webp.exists():
                errors.append(f"Missing WebP companion: {webp.relative_to(REPO_ROOT)}")
            checked_webp += 1

    # 3. Validate static combatant & NPC cutouts (256x256 RGBA, transparent corners, foot margin <= 16px)
    checked_static = 0
    for folder in (ASSETS_DIR / "sprites" / "combatants", ASSETS_DIR / "sprites" / "npcs"):
        for png in sorted(folder.glob("*.png")):
            with Image.open(png) as im:
                if im.size != (256, 256) or im.mode != "RGBA":
                    errors.append(f"Static sprite {png.name} expected 256x256 RGBA, got {im.size} {im.mode}")
                    continue
                px = im.load()
                corners = [px[0, 0][3], px[255, 0][3], px[0, 255][3], px[255, 255][3]]
                if any(a > 0 for a in corners):
                    errors.append(f"Static sprite {png.name} has non-transparent corner alpha: {corners}")
                bot = bottom_opaque_margin(im)
                if bot > 16:
                    errors.append(f"Static sprite {png.name} floating bottom margin {bot}px > 16px")
                checked_static += 1

    # 4. Validate intra-row foot-anchor jitter on character/monster/boss sprite sheets
    checked_sheets = 0
    for png in sorted((ASSETS_DIR / "sprites" / "sheets").glob("*_SHEET.png")):
        with Image.open(png) as im:
            rgba = im.convert("RGBA")
            fw, fh = rgba.width // 4, rgba.height // 4
            for r in range(2):  # idle & run rows must have tight foot alignment
                bots: list[int] = []
                for c in range(4):
                    cell = rgba.crop((c * fw, r * fh, (c + 1) * fw, (r + 1) * fh))
                    cpx = cell.load()
                    if any(cpx[x, y][3] > 0 for x, y in ((0, 0), (fw - 1, 0), (0, fh - 1), (fw - 1, fh - 1))):
                        errors.append(f"Sheet {png.name} r{r}c{c} has opaque corner")
                    bot = bottom_opaque_margin(cell)
                    if bot < fh:
                        bots.append(bot)
                if bots and (max(bots) - min(bots)) > 4:
                    errors.append(f"Sheet {png.name} row {r} foot jitter {max(bots)-min(bots)}px > 4px ({bots})")
            checked_sheets += 1

    # 5. Validate IP cleanliness in Playbook & sheets_manifest.json
    if BANNED_IP_RE is not None:
        for doc in (ASSETS_DIR / "ASSET_GENERATION_PLAYBOOK.md", SHEETS_MANIFEST):
            if not doc.exists():
                continue
            text = doc.read_text(encoding="utf-8")
            m = BANNED_IP_RE.search(text)
            if m:
                errors.append(f"Banned IP term '{m.group(0)}' found in {doc.relative_to(REPO_ROOT)}")

    for w in warnings:
        print(f"[WARN] {w}")
    for e in errors:
        print(f"[FAIL] {e}")

    if errors:
        print(f"Asset validation FAILED ({len(errors)} errors).")
        return 1

    print(
        f"Asset validation PASSED: {checked_static} static cutouts, {checked_sheets} sheets, "
        f"{checked_webp} WebP pairs, manifest & IP checks clean."
    )
    return 0


if __name__ == "__main__":
    sys.exit(main())
