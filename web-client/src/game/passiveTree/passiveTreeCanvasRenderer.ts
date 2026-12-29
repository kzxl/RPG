import {
  getBranchBannerTitle,
  getNodeStatus,
  type LayoutNode,
  type PassiveGlyphKind,
  type PassiveNodeTier,
  type PassiveTreeLayout,
  type TreeBounds,
} from "./passiveTreeLayout";
import { PASSIVE_TREE_FALLBACK_COLORS } from "../render/themeTokens";
import type { UiLang } from "../../i18n/uiText";

export interface CameraState {
  x: number;
  y: number;
  zoom: number;
}

export interface CanvasPalette {
  bgVoid: string;
  bgCanvas: string;
  bgSurface: string;
  bgElevated: string;
  borderSubtle: string;
  borderStrong: string;
  borderGold: string;
  borderCrimson: string;
  textPrimary: string;
  textSecondary: string;
  textMuted: string;
  textGold: string;
  textDanger: string;
  textSuccess: string;
  interactableGold: string;
  beneficialTeal: string;
  dotViolet: string;
  resHealthBright: string;
  resEs: string;
  rarityUnique: string;
  btnPrimaryBg: string;
  fontDisplay: string;
  fontSans: string;
  fontMono: string;
}

interface Star {
  x: number;
  y: number;
  r: number;
  alpha: number;
  phase: number;
  depth: 1 | 2;
  tint: "gold" | "teal" | "white";
}

interface AllocationBurst {
  x: number;
  y: number;
  age: number;
  duration: number;
  color: string;
  isKeystone: boolean;
  particles: Array<{ angle: number; speed: number; size: number }>;
}

export interface PassiveVfxState {
  stars: Star[];
  bursts: AllocationBurst[];
}

export interface RenderPassiveTreeOptions {
  layout: PassiveTreeLayout;
  camera: CameraState;
  viewW: number;
  viewH: number;
  timeSec: number;
  allocatedSet: ReadonlySet<string>;
  unspentPoints: number;
  selectedId: string | null;
  hoveredId: string | null;
  prereqPathNodeIds: ReadonlySet<string>;
  prereqPathEdgeKeys: ReadonlySet<string>;
  prereqPathBlocked: boolean;
  refundPreviewIds: ReadonlySet<string>;
  matchingNodeIds: ReadonlySet<string> | null;
  activeBranchFilter: string | null;
  palette: CanvasPalette;
  vfx: PassiveVfxState;
  reducedMotion: boolean;
  lang?: UiLang;
  nodeLabels?: ReadonlyMap<string, string>;
}

export const MIN_ZOOM = 0.36;
export const MAX_ZOOM = 2.25;

export function resolveCanvasPalette(el?: Element | null): CanvasPalette {
  const target = el ?? (typeof document !== "undefined" ? document.documentElement : null);
  const cs = target && typeof getComputedStyle === "function" ? getComputedStyle(target) : null;
  const read = (name: string, fallback: string) => cs?.getPropertyValue(name).trim() || fallback;

  return {
    bgVoid: read("--bg-void", PASSIVE_TREE_FALLBACK_COLORS.bgVoid),
    bgCanvas: read("--bg-canvas", PASSIVE_TREE_FALLBACK_COLORS.bgCanvas),
    bgSurface: read("--bg-surface", PASSIVE_TREE_FALLBACK_COLORS.bgSurface),
    bgElevated: read("--bg-elevated", PASSIVE_TREE_FALLBACK_COLORS.bgElevated),
    borderSubtle: read("--border-subtle", PASSIVE_TREE_FALLBACK_COLORS.borderSubtle),
    borderStrong: read("--border-strong", PASSIVE_TREE_FALLBACK_COLORS.borderStrong),
    borderGold: read("--border-gold", PASSIVE_TREE_FALLBACK_COLORS.borderGold),
    borderCrimson: read("--border-crimson", PASSIVE_TREE_FALLBACK_COLORS.borderCrimson),
    textPrimary: read("--text-primary", PASSIVE_TREE_FALLBACK_COLORS.textPrimary),
    textSecondary: read("--text-secondary", PASSIVE_TREE_FALLBACK_COLORS.textSecondary),
    textMuted: read("--text-muted", PASSIVE_TREE_FALLBACK_COLORS.textMuted),
    textGold: read("--text-gold", PASSIVE_TREE_FALLBACK_COLORS.textGold),
    textDanger: read("--text-danger", PASSIVE_TREE_FALLBACK_COLORS.textDanger),
    textSuccess: read("--text-success", PASSIVE_TREE_FALLBACK_COLORS.textSuccess),
    interactableGold: read("--interactable-gold", PASSIVE_TREE_FALLBACK_COLORS.interactableGold),
    beneficialTeal: read("--beneficial-teal", PASSIVE_TREE_FALLBACK_COLORS.beneficialTeal),
    dotViolet: read("--dot-violet", PASSIVE_TREE_FALLBACK_COLORS.dotViolet),
    resHealthBright: read("--res-health-bright", PASSIVE_TREE_FALLBACK_COLORS.resHealthBright),
    resEs: read("--res-es", PASSIVE_TREE_FALLBACK_COLORS.resEs),
    rarityUnique: read("--rarity-unique", PASSIVE_TREE_FALLBACK_COLORS.rarityUnique),
    btnPrimaryBg: read("--btn-primary-bg", PASSIVE_TREE_FALLBACK_COLORS.btnPrimaryBg),
    fontDisplay: read("--font-display", "Georgia, serif"),
    fontSans: read("--font-sans", "system-ui, sans-serif"),
    fontMono: read("--font-mono", "ui-monospace, monospace"),
  };
}

function hexToRgba(hex: string, alpha: number): string {
  const clean = hex.trim().replace(/^#/, "");
  if (clean.length === 3) {
    const r = parseInt(clean[0] + clean[0], 16);
    const g = parseInt(clean[1] + clean[1], 16);
    const b = parseInt(clean[2] + clean[2], 16);
    return `rgba(${r}, ${g}, ${b}, ${alpha})`;
  }
  if (clean.length >= 6) {
    const r = parseInt(clean.slice(0, 2), 16);
    const g = parseInt(clean.slice(2, 4), 16);
    const b = parseInt(clean.slice(4, 6), 16);
    if (!Number.isNaN(r) && !Number.isNaN(g) && !Number.isNaN(b)) {
      return `rgba(${r}, ${g}, ${b}, ${alpha})`;
    }
  }
  return `rgba(232, 195, 106, ${alpha})`;
}

function branchAccentColor(branch: string, p: CanvasPalette): string {
  if (branch === "Attributes") return p.textGold;
  if (branch === "Combat") return p.resHealthBright;
  if (branch === "DoT") return p.dotViolet;
  if (branch === "Utility") return p.beneficialTeal;
  return p.textGold;
}

function seededNext(seed: { v: number }): number {
  seed.v = (seed.v * 1664525 + 1013904223) >>> 0;
  return seed.v / 0xffffffff;
}

export function createPassiveVfxState(): PassiveVfxState {
  const seed = { v: 20261223 };
  const stars: Star[] = [];
  for (let i = 0; i < 130; i++) {
    const tintRoll = seededNext(seed);
    stars.push({
      x: (seededNext(seed) - 0.5) * 2.2,
      y: (seededNext(seed) - 0.5) * 2.2,
      r: 0.6 + seededNext(seed) * 1.45,
      alpha: 0.16 + seededNext(seed) * 0.45,
      phase: seededNext(seed) * Math.PI * 2,
      depth: seededNext(seed) > 0.55 ? 2 : 1,
      tint: tintRoll < 0.3 ? "gold" : tintRoll < 0.42 ? "teal" : "white",
    });
  }
  return { stars, bursts: [] };
}

export function spawnAllocationBurst(
  vfx: PassiveVfxState,
  x: number,
  y: number,
  color: string,
  isKeystone: boolean
): void {
  const count = isKeystone ? 22 : 12;
  const particles = Array.from({ length: count }, (_, i) => ({
    angle: (i / count) * Math.PI * 2 + (i % 2 === 0 ? 0.08 : -0.06),
    speed: (isKeystone ? 88 : 54) + (i % 3) * (isKeystone ? 28 : 16),
    size: (isKeystone ? 2.8 : 2.0) + (i % 2) * 0.8,
  }));
  vfx.bursts.push({
    x,
    y,
    age: 0,
    duration: isKeystone ? 0.95 : 0.62,
    color,
    isKeystone,
    particles,
  });
}

export function advancePassiveVfx(vfx: PassiveVfxState, dtSec: number): boolean {
  if (vfx.bursts.length === 0) return false;
  for (let i = vfx.bursts.length - 1; i >= 0; i--) {
    vfx.bursts[i].age += dtSec;
    if (vfx.bursts[i].age >= vfx.bursts[i].duration) {
      vfx.bursts.splice(i, 1);
    }
  }
  return true;
}

export function worldToScreen(
  wx: number,
  wy: number,
  cam: CameraState,
  viewW: number,
  viewH: number
): { sx: number; sy: number } {
  return {
    sx: (wx - cam.x) * cam.zoom + viewW * 0.5,
    sy: (wy - cam.y) * cam.zoom + viewH * 0.5,
  };
}

export function screenToWorld(
  sx: number,
  sy: number,
  cam: CameraState,
  viewW: number,
  viewH: number
): { wx: number; wy: number } {
  return {
    wx: (sx - viewW * 0.5) / cam.zoom + cam.x,
    wy: (sy - viewH * 0.5) / cam.zoom + cam.y,
  };
}

export function computeFitCamera(
  bounds: TreeBounds,
  viewW: number,
  viewH: number,
  paddingPx = 30
): CameraState {
  const bw = Math.max(100, bounds.maxX - bounds.minX);
  const bh = Math.max(100, bounds.maxY - bounds.minY);
  const availW = Math.max(100, viewW - paddingPx * 2);
  const availH = Math.max(100, viewH - paddingPx * 2);
  const zoom = Math.max(MIN_ZOOM, Math.min(1.18, Math.min(availW / bw, availH / bh)));
  return {
    x: (bounds.minX + bounds.maxX) * 0.5,
    y: (bounds.minY + bounds.maxY) * 0.5,
    zoom,
  };
}

export function clampCamera(cam: CameraState): CameraState {
  const zoom = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, cam.zoom));
  return {
    x: Math.max(-920, Math.min(920, cam.x)),
    y: Math.max(-620, Math.min(620, cam.y)),
    zoom,
  };
}

function tierPriority(tier: PassiveNodeTier): number {
  if (tier === "keystone") return 4;
  if (tier === "gateway") return 3;
  if (tier === "notable") return 2;
  return 1;
}

export function hitTestNode(
  sx: number,
  sy: number,
  layout: PassiveTreeLayout,
  cam: CameraState,
  viewW: number,
  viewH: number
): LayoutNode | null {
  const { wx, wy } = screenToWorld(sx, sy, cam, viewW, viewH);
  const pad = 7 / Math.sqrt(Math.max(0.5, cam.zoom));
  let best: LayoutNode | null = null;
  let bestScore = -Infinity;

  for (const ln of layout.nodes) {
    const d = Math.hypot(wx - ln.x, wy - ln.y);
    const hitR = ln.radius + pad;
    if (d <= hitR) {
      const score = tierPriority(ln.tier) * 100 - d;
      if (score > bestScore) {
        bestScore = score;
        best = ln;
      }
    }
  }
  return best;
}

function evalQuadBezier(
  ax: number,
  ay: number,
  cx: number,
  cy: number,
  bx: number,
  by: number,
  t: number
): { x: number; y: number } {
  const inv = 1 - t;
  return {
    x: inv * inv * ax + 2 * inv * t * cx + t * t * bx,
    y: inv * inv * ay + 2 * inv * t * cy + t * t * by,
  };
}

function drawRegularPolygon(
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
  radius: number,
  sides: number,
  rotation: number
): void {
  ctx.beginPath();
  for (let i = 0; i < sides; i++) {
    const a = rotation + (i / sides) * Math.PI * 2;
    const px = x + Math.cos(a) * radius;
    const py = y + Math.sin(a) * radius;
    if (i === 0) ctx.moveTo(px, py);
    else ctx.lineTo(px, py);
  }
  ctx.closePath();
}

function drawStarburst(
  ctx: CanvasRenderingContext2D,
  x: number,
  y: number,
  outerR: number,
  innerR: number,
  points: number,
  rotation = -Math.PI / 2
): void {
  ctx.beginPath();
  const total = points * 2;
  for (let i = 0; i < total; i++) {
    const r = i % 2 === 0 ? outerR : innerR;
    const a = rotation + (i / total) * Math.PI * 2;
    const px = x + Math.cos(a) * r;
    const py = y + Math.sin(a) * r;
    if (i === 0) ctx.moveTo(px, py);
    else ctx.lineTo(px, py);
  }
  ctx.closePath();
}

function drawNodeGlyph(
  ctx: CanvasRenderingContext2D,
  glyph: PassiveGlyphKind,
  x: number,
  y: number,
  s: number,
  color: string
): void {
  ctx.save();
  ctx.translate(x, y);
  ctx.strokeStyle = color;
  ctx.fillStyle = color;
  ctx.lineWidth = Math.max(1.15, s * 0.16);
  ctx.lineCap = "round";
  ctx.lineJoin = "round";

  switch (glyph) {
    case "strength":
    case "force": {
      // Upward chevron / iron fist emblem
      ctx.beginPath();
      ctx.moveTo(-s * 0.55, s * 0.45);
      ctx.lineTo(0, -s * 0.55);
      ctx.lineTo(s * 0.55, s * 0.45);
      ctx.moveTo(-s * 0.35, s * 0.55);
      ctx.lineTo(0, -s * 0.05);
      ctx.lineTo(s * 0.35, s * 0.55);
      ctx.stroke();
      break;
    }
    case "agility":
    case "grace":
    case "fleet": {
      // Swept wing / feather
      ctx.beginPath();
      ctx.moveTo(-s * 0.55, s * 0.45);
      ctx.quadraticCurveTo(-s * 0.1, -s * 0.65, s * 0.6, -s * 0.45);
      ctx.quadraticCurveTo(s * 0.25, s * 0.35, -s * 0.55, s * 0.45);
      ctx.stroke();
      ctx.beginPath();
      ctx.moveTo(-s * 0.45, s * 0.38);
      ctx.lineTo(s * 0.25, -s * 0.22);
      ctx.stroke();
      break;
    }
    case "mind":
    case "tome":
    case "mana": {
      // Four-point astral star / arcane prism
      drawStarburst(ctx, 0, 0, s * 0.66, s * 0.2, 4, -Math.PI / 2);
      ctx.stroke();
      break;
    }
    case "iron":
    case "titan":
    case "shelter":
    case "ward":
    case "bastion":
    case "aegis": {
      // Heraldic shield
      ctx.beginPath();
      ctx.moveTo(0, -s * 0.62);
      ctx.lineTo(s * 0.55, -s * 0.36);
      ctx.lineTo(s * 0.48, s * 0.12);
      ctx.quadraticCurveTo(s * 0.28, s * 0.5, 0, s * 0.66);
      ctx.quadraticCurveTo(-s * 0.28, s * 0.5, -s * 0.48, s * 0.12);
      ctx.lineTo(-s * 0.55, -s * 0.36);
      ctx.closePath();
      ctx.stroke();
      if (glyph === "aegis" || glyph === "bastion") {
        ctx.beginPath();
        ctx.moveTo(0, -s * 0.35);
        ctx.lineTo(0, s * 0.38);
        ctx.moveTo(-s * 0.28, -s * 0.05);
        ctx.lineTo(s * 0.28, -s * 0.05);
        ctx.stroke();
      }
      break;
    }
    case "balance": {
      // Symmetric twin rings / scales
      ctx.beginPath();
      ctx.moveTo(-s * 0.55, 0);
      ctx.lineTo(s * 0.55, 0);
      ctx.moveTo(0, -s * 0.52);
      ctx.lineTo(0, s * 0.52);
      ctx.stroke();
      ctx.beginPath();
      ctx.arc(0, 0, s * 0.32, 0, Math.PI * 2);
      ctx.stroke();
      break;
    }
    case "crown":
    case "pact": {
      // Sovereign crown / relic crest
      ctx.beginPath();
      ctx.moveTo(-s * 0.62, s * 0.4);
      ctx.lineTo(-s * 0.56, -s * 0.32);
      ctx.lineTo(-s * 0.2, s * 0.02);
      ctx.lineTo(0, -s * 0.55);
      ctx.lineTo(s * 0.2, s * 0.02);
      ctx.lineTo(s * 0.56, -s * 0.32);
      ctx.lineTo(s * 0.62, s * 0.4);
      ctx.closePath();
      ctx.stroke();
      break;
    }
    case "aim":
    case "pierce":
    case "eye": {
      // Crosshair / all-seeing eye
      ctx.beginPath();
      ctx.ellipse(0, 0, s * 0.64, s * 0.36, 0, 0, Math.PI * 2);
      ctx.stroke();
      ctx.beginPath();
      ctx.arc(0, 0, s * 0.18, 0, Math.PI * 2);
      ctx.fill();
      if (glyph === "aim" || glyph === "pierce") {
        ctx.beginPath();
        ctx.moveTo(0, -s * 0.6);
        ctx.lineTo(0, -s * 0.34);
        ctx.moveTo(0, s * 0.34);
        ctx.lineTo(0, s * 0.6);
        ctx.stroke();
      }
      break;
    }
    case "blade":
    case "shadow":
    case "crit":
    case "bleed": {
      // Crossed / angled dagger
      ctx.beginPath();
      ctx.moveTo(-s * 0.52, s * 0.52);
      ctx.lineTo(s * 0.52, -s * 0.52);
      ctx.moveTo(-s * 0.2, s * 0.48);
      ctx.lineTo(s * 0.08, s * 0.2);
      ctx.stroke();
      if (glyph === "blade" || glyph === "crit") {
        ctx.beginPath();
        ctx.moveTo(-s * 0.52, -s * 0.52);
        ctx.lineTo(s * 0.52, s * 0.52);
        ctx.stroke();
      }
      break;
    }
    case "elemental":
    case "ember":
    case "ignite": {
      // Flame teardrop
      ctx.beginPath();
      ctx.moveTo(0, -s * 0.64);
      ctx.bezierCurveTo(s * 0.56, -s * 0.08, s * 0.52, s * 0.56, 0, s * 0.62);
      ctx.bezierCurveTo(-s * 0.52, s * 0.56, -s * 0.56, -s * 0.08, 0, -s * 0.64);
      ctx.stroke();
      ctx.beginPath();
      ctx.arc(0, s * 0.18, s * 0.16, 0, Math.PI * 2);
      ctx.fill();
      break;
    }
    case "tempo": {
      // Hourglass
      ctx.beginPath();
      ctx.moveTo(-s * 0.44, -s * 0.54);
      ctx.lineTo(s * 0.44, -s * 0.54);
      ctx.lineTo(-s * 0.44, s * 0.54);
      ctx.lineTo(s * 0.44, s * 0.54);
      ctx.closePath();
      ctx.stroke();
      break;
    }
    case "shard": {
      // Faceted glass shard keystone
      ctx.beginPath();
      ctx.moveTo(0, -s * 0.68);
      ctx.lineTo(s * 0.36, -s * 0.08);
      ctx.lineTo(0, s * 0.68);
      ctx.lineTo(-s * 0.36, -s * 0.08);
      ctx.closePath();
      ctx.stroke();
      ctx.beginPath();
      ctx.moveTo(0, -s * 0.68);
      ctx.lineTo(0, s * 0.68);
      ctx.moveTo(-s * 0.36, -s * 0.08);
      ctx.lineTo(s * 0.36, -s * 0.08);
      ctx.stroke();
      break;
    }
    case "decay":
    case "venom":
    case "blood": {
      // Falling drop
      ctx.beginPath();
      ctx.moveTo(0, -s * 0.62);
      ctx.quadraticCurveTo(s * 0.58, s * 0.1, 0, s * 0.62);
      ctx.quadraticCurveTo(-s * 0.58, s * 0.1, 0, -s * 0.62);
      ctx.stroke();
      break;
    }
    case "rot":
    case "plague":
    case "entropy": {
      // Eldritch triad / bio-spiral
      for (let i = 0; i < 3; i++) {
        const a = (i / 3) * Math.PI * 2 - Math.PI / 2;
        ctx.beginPath();
        ctx.arc(Math.cos(a) * s * 0.25, Math.sin(a) * s * 0.25, s * 0.25, 0, Math.PI * 2);
        ctx.stroke();
      }
      ctx.beginPath();
      ctx.arc(0, 0, s * 0.09, 0, Math.PI * 2);
      ctx.fill();
      break;
    }
    case "spellward":
    case "voidward":
    case "deflect": {
      // Diamond ward rune
      drawRegularPolygon(ctx, 0, 0, s * 0.58, 4, 0);
      ctx.stroke();
      ctx.beginPath();
      ctx.arc(0, 0, s * 0.2, 0, Math.PI * 2);
      ctx.stroke();
      break;
    }
    case "lens": {
      // Focusing crystal circle + diagonal glint
      ctx.beginPath();
      ctx.arc(0, 0, s * 0.5, 0, Math.PI * 2);
      ctx.stroke();
      ctx.beginPath();
      ctx.moveTo(-s * 0.22, -s * 0.22);
      ctx.lineTo(s * 0.22, s * 0.22);
      ctx.stroke();
      break;
    }
    case "heart": {
      // Compact vitality heart
      ctx.beginPath();
      ctx.moveTo(0, s * 0.54);
      ctx.bezierCurveTo(-s * 0.72, s * 0.05, -s * 0.66, -s * 0.58, 0, -s * 0.22);
      ctx.bezierCurveTo(s * 0.66, -s * 0.58, s * 0.72, s * 0.05, 0, s * 0.54);
      ctx.stroke();
      break;
    }
  }

  ctx.restore();
}

function drawAstrolabeBackdrop(
  ctx: CanvasRenderingContext2D,
  opts: RenderPassiveTreeOptions
): void {
  const { viewW, viewH, camera, palette, vfx, timeSec, reducedMotion } = opts;

  // 1. Deep astral void base
  const bgGrad = ctx.createRadialGradient(
    viewW * 0.5,
    viewH * 0.5,
    Math.min(viewW, viewH) * 0.08,
    viewW * 0.5,
    viewH * 0.5,
    Math.max(viewW, viewH) * 0.76
  );
  bgGrad.addColorStop(0, PASSIVE_TREE_FALLBACK_COLORS.bgGradientCenter);
  bgGrad.addColorStop(0.54, PASSIVE_TREE_FALLBACK_COLORS.bgGradientMid);
  bgGrad.addColorStop(1, palette.bgVoid);
  ctx.fillStyle = bgGrad;
  ctx.fillRect(0, 0, viewW, viewH);

  // 2. Wing-anchored subtle nebulae in world space
  ctx.save();
  ctx.translate(viewW * 0.5, viewH * 0.5);
  ctx.scale(camera.zoom, camera.zoom);
  ctx.translate(-camera.x, -camera.y);

  const nebulae: Array<{ x: number; y: number; r: number; color: string; a: number }> = [
    { x: -340, y: -195, r: 340, color: palette.textGold, a: 0.085 },
    { x: 340, y: -195, r: 340, color: palette.resHealthBright, a: 0.075 },
    { x: 365, y: 190, r: 350, color: palette.dotViolet, a: 0.09 },
    { x: -365, y: 190, r: 350, color: palette.beneficialTeal, a: 0.085 },
  ];
  for (const nb of nebulae) {
    const g = ctx.createRadialGradient(nb.x, nb.y, 18, nb.x, nb.y, nb.r);
    g.addColorStop(0, hexToRgba(nb.color, nb.a));
    g.addColorStop(1, hexToRgba(nb.color, 0));
    ctx.fillStyle = g;
    ctx.beginPath();
    ctx.arc(nb.x, nb.y, nb.r, 0, Math.PI * 2);
    ctx.fill();
  }
  ctx.restore();

  // 3. Multi-depth parallax starfield
  for (const st of vfx.stars) {
    const parallax = st.depth === 2 ? 0.09 : 0.04;
    let sx = (st.x * 0.5 + 0.5) * viewW - camera.x * parallax;
    let sy = (st.y * 0.5 + 0.5) * viewH - camera.y * parallax;
    sx = ((sx % viewW) + viewW) % viewW;
    sy = ((sy % viewH) + viewH) % viewH;
    const twinkle = reducedMotion ? 1 : 0.72 + 0.28 * Math.sin(timeSec * (1.2 + st.depth * 0.6) + st.phase);
    ctx.fillStyle =
      st.tint === "gold"
        ? hexToRgba(palette.interactableGold, st.alpha * twinkle)
        : st.tint === "teal"
          ? hexToRgba(palette.textSuccess, st.alpha * twinkle * 0.85)
          : `rgba(237, 231, 219, ${st.alpha * twinkle})`;
    ctx.beginPath();
    ctx.arc(sx, sy, st.r, 0, Math.PI * 2);
    ctx.fill();
  }
}

function drawAstrolabeGeometry(
  ctx: CanvasRenderingContext2D,
  opts: RenderPassiveTreeOptions
): void {
  const { layout, palette, timeSec, reducedMotion, allocatedSet } = opts;

  // Concentric engraved rings for 8-point compass rose (76-node astrolabe)
  const rings: Array<{ r: number; dash: number[]; alpha: number; color: string; lw: number }> = [
    { r: 115, dash: [], alpha: 0.24, color: palette.borderGold, lw: 1.1 },
    { r: 255, dash: [6, 8], alpha: 0.16, color: palette.borderStrong, lw: 0.9 },
    { r: 410, dash: [], alpha: 0.19, color: palette.borderGold, lw: 1.0 },
    { r: 575, dash: [3, 6], alpha: 0.15, color: palette.borderStrong, lw: 0.9 },
    { r: 745, dash: [10, 10], alpha: 0.13, color: palette.borderGold, lw: 1.0 },
  ];

  for (const ring of rings) {
    ctx.save();
    ctx.strokeStyle = hexToRgba(ring.color, ring.alpha);
    ctx.lineWidth = ring.lw;
    ctx.setLineDash(ring.dash);
    ctx.beginPath();
    ctx.arc(0, 0, ring.r, 0, Math.PI * 2);
    ctx.stroke();
    ctx.restore();
  }

  // Degree tick marks around R = 410 ring
  ctx.save();
  ctx.strokeStyle = hexToRgba(palette.borderGold, 0.22);
  ctx.lineWidth = 1;
  for (let i = 0; i < 64; i++) {
    const a = (i / 64) * Math.PI * 2;
    const isMajor = i % 8 === 0;
    const r0 = isMajor ? 401 : 406;
    const r1 = isMajor ? 419 : 414;
    ctx.beginPath();
    ctx.moveTo(Math.cos(a) * r0, Math.sin(a) * r0);
    ctx.lineTo(Math.cos(a) * r1, Math.sin(a) * r1);
    ctx.stroke();
  }
  ctx.restore();

  // Faint compass rose axis lines (N/E/S/W hybrid mastery axes)
  ctx.save();
  ctx.strokeStyle = hexToRgba(palette.borderGold, 0.15);
  ctx.lineWidth = 1;
  ctx.setLineDash([4, 8]);
  ctx.beginPath();
  ctx.moveTo(-795, 0);
  ctx.lineTo(795, 0);
  ctx.moveTo(0, -525);
  ctx.lineTo(0, 525);
  ctx.stroke();
  ctx.restore();

  // Decorative resonance tethers linking cardinal hybrid bridges to adjacent wings
  for (const tether of layout.hybridTethers) {
    const a = layout.nodeById.get(tether.fromId);
    const b = layout.nodeById.get(tether.toId);
    if (!a || !b) continue;
    const both = allocatedSet.has(tether.fromId) && allocatedSet.has(tether.toId);
    ctx.save();
    ctx.strokeStyle = both
      ? hexToRgba(palette.interactableGold, 0.48)
      : hexToRgba(palette.borderGold, 0.18);
    ctx.lineWidth = both ? 1.6 : 1.0;
    ctx.setLineDash([3, 6]);
    ctx.beginPath();
    ctx.moveTo(a.x, a.y);
    ctx.quadraticCurveTo(tether.cx, tether.cy, b.x, b.y);
    ctx.stroke();
    ctx.restore();
  }

  // Central Heart of Ash hub tethers to gateways
  const gateways = layout.nodes.filter((n) => n.tier === "gateway");
  for (const gw of gateways) {
    const active = allocatedSet.has(gw.node.id);
    const accent = branchAccentColor(gw.branchKey, palette);
    ctx.save();
    ctx.strokeStyle = active ? hexToRgba(accent, 0.56) : hexToRgba(palette.borderGold, 0.22);
    ctx.lineWidth = active ? 2.0 : 1.1;
    if (!active) ctx.setLineDash([4, 5]);
    ctx.beginPath();
    ctx.moveTo(0, 0);
    ctx.quadraticCurveTo(gw.x * 0.52, gw.y * 0.34, gw.x, gw.y);
    ctx.stroke();
    ctx.restore();
  }

  // Heart of Ash central emblem
  const rot = reducedMotion ? 0 : timeSec * 0.16;
  const pulse = reducedMotion ? 1 : 0.9 + 0.1 * Math.sin(timeSec * 2.1);

  const coreGlow = ctx.createRadialGradient(0, 0, 4, 0, 0, 56);
  coreGlow.addColorStop(0, hexToRgba(palette.interactableGold, 0.36 * pulse));
  coreGlow.addColorStop(0.5, hexToRgba(palette.borderGold, 0.12));
  coreGlow.addColorStop(1, hexToRgba(palette.borderGold, 0));
  ctx.fillStyle = coreGlow;
  ctx.beginPath();
  ctx.arc(0, 0, 56, 0, Math.PI * 2);
  ctx.fill();

  ctx.save();
  ctx.rotate(rot);
  ctx.strokeStyle = hexToRgba(palette.borderGold, 0.58);
  ctx.lineWidth = 1.4;
  drawRegularPolygon(ctx, 0, 0, 36, 8, Math.PI / 8);
  ctx.stroke();
  ctx.setLineDash([5, 5]);
  ctx.strokeStyle = hexToRgba(palette.textGold, 0.38);
  ctx.beginPath();
  ctx.arc(0, 0, 29, 0, Math.PI * 2);
  ctx.stroke();
  ctx.restore();

  ctx.save();
  ctx.rotate(-rot * 1.4);
  ctx.fillStyle = palette.bgVoid;
  ctx.strokeStyle = palette.borderGold;
  ctx.lineWidth = 1.8;
  drawStarburst(ctx, 0, 0, 21, 11, 8);
  ctx.fill();
  ctx.stroke();
  ctx.restore();

  // Inner glowing ash crystal
  const emberGrad = ctx.createRadialGradient(-2, -3, 1, 0, 0, 10);
  emberGrad.addColorStop(0, palette.interactableGold);
  emberGrad.addColorStop(0.65, palette.borderGold);
  emberGrad.addColorStop(1, palette.btnPrimaryBg);
  ctx.fillStyle = emberGrad;
  ctx.beginPath();
  ctx.arc(0, 0, 8.5, 0, Math.PI * 2);
  ctx.fill();

  // Constellation Wing Banners
  for (const b of layout.banners) {
    const bNodes = layout.nodes.filter((n) => n.branchKey === b.branch);
    const allocCount = bNodes.filter((n) => allocatedSet.has(n.node.id)).length;
    const accent = branchAccentColor(b.branch, palette);
    const dimmed = opts.activeBranchFilter && opts.activeBranchFilter !== "ALL" && opts.activeBranchFilter !== b.branch;

    ctx.save();
    ctx.globalAlpha = dimmed ? 0.3 : 0.92;
    ctx.font = `700 12px ${palette.fontDisplay}`;
    ctx.textAlign = "center";
    ctx.textBaseline = "middle";
    const bannerTitle = getBranchBannerTitle(b.branch, b.title, opts.lang ?? "en");
    const text = `${b.roman} · ${bannerTitle}  ${allocCount}/${bNodes.length}`;
    ctx.lineWidth = 4;
    ctx.strokeStyle = palette.bgVoid;
    ctx.strokeText(text, b.x, b.y);
    ctx.fillStyle = accent;
    ctx.fillText(text, b.x, b.y);

    // Subtle decorative underline
    const tw = ctx.measureText(text).width;
    ctx.strokeStyle = hexToRgba(accent, 0.35);
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(b.x - tw * 0.52, b.y + 10);
    ctx.lineTo(b.x + tw * 0.52, b.y + 10);
    ctx.stroke();
    ctx.restore();
  }
}

function drawEdgesLayer(
  ctx: CanvasRenderingContext2D,
  opts: RenderPassiveTreeOptions
): void {
  const {
    layout,
    allocatedSet,
    prereqPathEdgeKeys,
    prereqPathBlocked,
    refundPreviewIds,
    matchingNodeIds,
    palette,
    timeSec,
    reducedMotion,
  } = opts;

  for (const edge of layout.edges) {
    const a = layout.nodeById.get(edge.fromId);
    const b = layout.nodeById.get(edge.toId);
    if (!a || !b) continue;

    const dimmed =
      matchingNodeIds !== null &&
      !matchingNodeIds.has(edge.fromId) &&
      !matchingNodeIds.has(edge.toId);

    ctx.save();
    if (dimmed) ctx.globalAlpha = 0.25;

    if (edge.kind === "exclusive") {
      const bothBlocked = allocatedSet.has(edge.fromId) || allocatedSet.has(edge.toId);
      ctx.strokeStyle = hexToRgba(palette.textDanger, bothBlocked ? 0.8 : 0.58);
      ctx.lineWidth = bothBlocked ? 1.8 : 1.4;
      ctx.setLineDash([6, 5]);
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.quadraticCurveTo(edge.cx, edge.cy, b.x, b.y);
      ctx.stroke();

      // Tiny lock diamond at midpoint
      const mid = evalQuadBezier(a.x, a.y, edge.cx, edge.cy, b.x, b.y, 0.5);
      ctx.setLineDash([]);
      ctx.fillStyle = palette.bgVoid;
      ctx.strokeStyle = hexToRgba(palette.textDanger, 0.82);
      ctx.lineWidth = 1.2;
      drawRegularPolygon(ctx, mid.x, mid.y, 5.2, 4, 0);
      ctx.fill();
      ctx.stroke();
      ctx.restore();
      continue;
    }

    const bothAlloc = allocatedSet.has(edge.fromId) && allocatedSet.has(edge.toId);
    const parentAlloc = !bothAlloc && allocatedSet.has(edge.fromId);
    const inRefund = refundPreviewIds.has(edge.fromId) || refundPreviewIds.has(edge.toId);
    const inPrereqPreview =
      prereqPathEdgeKeys.has(`${edge.fromId}->${edge.toId}`) && !bothAlloc;
    const accent = branchAccentColor(edge.branchKey, palette);

    // Recessed track under every edge
    ctx.strokeStyle = hexToRgba(palette.bgVoid, 0.85);
    ctx.lineWidth = bothAlloc ? 6.5 : 4.2;
    ctx.lineCap = "round";
    ctx.beginPath();
    ctx.moveTo(a.x, a.y);
    ctx.quadraticCurveTo(edge.cx, edge.cy, b.x, b.y);
    ctx.stroke();

    if (bothAlloc) {
      // Soft outer energy aura
      ctx.strokeStyle = inRefund
        ? hexToRgba(palette.textDanger, 0.42)
        : hexToRgba(accent, 0.34);
      ctx.lineWidth = 6.2;
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.quadraticCurveTo(edge.cx, edge.cy, b.x, b.y);
      ctx.stroke();

      // Core beam
      ctx.strokeStyle = inRefund ? palette.textDanger : palette.textGold;
      ctx.lineWidth = 2.4;
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.quadraticCurveTo(edge.cx, edge.cy, b.x, b.y);
      ctx.stroke();

      // Flowing energy spark along allocated conduit
      if (!reducedMotion && !inRefund) {
        const t = ((timeSec * 0.45 + (a.x * 0.003 + a.y * 0.002)) % 1 + 1) % 1;
        const sp = evalQuadBezier(a.x, a.y, edge.cx, edge.cy, b.x, b.y, t);
        ctx.fillStyle = palette.interactableGold;
        ctx.beginPath();
        ctx.arc(sp.x, sp.y, 2.2, 0, Math.PI * 2);
        ctx.fill();
      }
    } else if (inPrereqPreview) {
      ctx.strokeStyle = prereqPathBlocked
        ? hexToRgba(palette.textDanger, 0.85)
        : hexToRgba(palette.interactableGold, 0.88);
      ctx.lineWidth = 2.4;
      ctx.setLineDash([7, 5]);
      ctx.lineDashOffset = reducedMotion ? 0 : -timeSec * 28;
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.quadraticCurveTo(edge.cx, edge.cy, b.x, b.y);
      ctx.stroke();
    } else if (parentAlloc) {
      ctx.strokeStyle = hexToRgba(palette.beneficialTeal, 0.68);
      ctx.lineWidth = 2.0;
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.quadraticCurveTo(edge.cx, edge.cy, b.x, b.y);
      ctx.stroke();
    } else {
      ctx.strokeStyle = hexToRgba(palette.borderSubtle, 0.66);
      ctx.lineWidth = 1.65;
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.quadraticCurveTo(edge.cx, edge.cy, b.x, b.y);
      ctx.stroke();
    }

    ctx.restore();
  }
}

function drawNodeFramePath(
  ctx: CanvasRenderingContext2D,
  tier: PassiveNodeTier,
  x: number,
  y: number,
  r: number
): void {
  if (tier === "keystone") {
    drawStarburst(ctx, x, y, r, r * 0.72, 8, -Math.PI / 8);
  } else if (tier === "notable") {
    drawRegularPolygon(ctx, x, y, r, 8, Math.PI / 8);
  } else {
    ctx.beginPath();
    ctx.arc(x, y, r, 0, Math.PI * 2);
  }
}

function drawNodesLayer(
  ctx: CanvasRenderingContext2D,
  opts: RenderPassiveTreeOptions
): void {
  const {
    layout,
    allocatedSet,
    unspentPoints,
    selectedId,
    hoveredId,
    prereqPathNodeIds,
    prereqPathBlocked,
    refundPreviewIds,
    matchingNodeIds,
    palette,
    timeSec,
    reducedMotion,
  } = opts;

  const breathe = reducedMotion ? 1 : 0.84 + 0.16 * Math.sin(timeSec * 3.1);

  for (const ln of layout.nodes) {
    const { node, x, y, tier, radius, glyph } = ln;
    const status = getNodeStatus(node, allocatedSet, unspentPoints);
    const isSel = selectedId === node.id;
    const isHover = hoveredId === node.id;
    const inRefund = refundPreviewIds.has(node.id);
    const inPreview = prereqPathNodeIds.has(node.id) && status !== "allocated";
    const isSearchMatch = matchingNodeIds !== null && matchingNodeIds.has(node.id);
    const dimmed =
      matchingNodeIds !== null &&
      !isSearchMatch &&
      !isSel &&
      !isHover &&
      !inPreview &&
      !inRefund;

    const accent = branchAccentColor(ln.branchKey, palette);

    ctx.save();
    if (dimmed) ctx.globalAlpha = 0.24;

    const scale = isHover ? 1.08 : 1;
    if (scale !== 1) {
      ctx.translate(x, y);
      ctx.scale(scale, scale);
      ctx.translate(-x, -y);
    }

    // Ambient halo
    if (inRefund) {
      const hg = ctx.createRadialGradient(x, y, radius * 0.5, x, y, radius + 18);
      hg.addColorStop(0, hexToRgba(palette.textDanger, 0.52 * breathe));
      hg.addColorStop(1, hexToRgba(palette.textDanger, 0));
      ctx.fillStyle = hg;
      ctx.beginPath();
      ctx.arc(x, y, radius + 18, 0, Math.PI * 2);
      ctx.fill();
    } else if (status === "allocated") {
      const hg = ctx.createRadialGradient(x, y, radius * 0.4, x, y, radius + (tier === "keystone" ? 22 : 14));
      hg.addColorStop(0, hexToRgba(accent, 0.46));
      hg.addColorStop(1, hexToRgba(accent, 0));
      ctx.fillStyle = hg;
      ctx.beginPath();
      ctx.arc(x, y, radius + (tier === "keystone" ? 22 : 14), 0, Math.PI * 2);
      ctx.fill();
    } else if (status === "available") {
      const hg = ctx.createRadialGradient(x, y, radius * 0.45, x, y, radius + 16);
      hg.addColorStop(0, hexToRgba(palette.beneficialTeal, 0.44 * breathe));
      hg.addColorStop(1, hexToRgba(palette.beneficialTeal, 0));
      ctx.fillStyle = hg;
      ctx.beginPath();
      ctx.arc(x, y, radius + 16, 0, Math.PI * 2);
      ctx.fill();
    }

    // Search match pulsing beacon
    if (isSearchMatch) {
      ctx.save();
      ctx.strokeStyle = hexToRgba(palette.interactableGold, 0.85 * breathe);
      ctx.lineWidth = 1.8;
      ctx.beginPath();
      ctx.arc(x, y, radius + 9 + (reducedMotion ? 0 : Math.sin(timeSec * 4) * 2), 0, Math.PI * 2);
      ctx.stroke();
      ctx.restore();
    }

    // Path preview ring
    if (inPreview && !inRefund) {
      ctx.save();
      ctx.strokeStyle = prereqPathBlocked
        ? hexToRgba(palette.textDanger, 0.85)
        : hexToRgba(palette.interactableGold, 0.88);
      ctx.lineWidth = 1.6;
      ctx.setLineDash([4, 3]);
      ctx.beginPath();
      ctx.arc(x, y, radius + 7, 0, Math.PI * 2);
      ctx.stroke();
      ctx.restore();
    }

    // Keystone rotating outer halo arc
    if (tier === "keystone") {
      ctx.save();
      ctx.translate(x, y);
      if (!reducedMotion) ctx.rotate(timeSec * (status === "allocated" ? 0.35 : 0.1));
      ctx.strokeStyle =
        status === "allocated"
          ? hexToRgba(palette.interactableGold, 0.65)
          : hexToRgba(palette.borderGold, 0.38);
      ctx.lineWidth = 1.2;
      ctx.setLineDash([8, 6]);
      ctx.beginPath();
      ctx.arc(0, 0, radius + 6, 0, Math.PI * 2);
      ctx.stroke();
      ctx.restore();
    }

    // Gateway compass lugs
    if (tier === "gateway") {
      ctx.strokeStyle =
        status === "allocated" ? palette.textGold : status === "available" ? palette.beneficialTeal : palette.borderGold;
      ctx.lineWidth = 1.8;
      for (let i = 0; i < 4; i++) {
        const a = (i / 4) * Math.PI * 2;
        ctx.beginPath();
        ctx.moveTo(x + Math.cos(a) * (radius - 2), y + Math.sin(a) * (radius - 2));
        ctx.lineTo(x + Math.cos(a) * (radius + 4.5), y + Math.sin(a) * (radius + 4.5));
        ctx.stroke();
      }
    }

    // Drop shadow for bevel depth
    ctx.fillStyle = "rgba(0, 0, 0, 0.62)";
    drawNodeFramePath(ctx, tier, x, y + 2.2, radius);
    ctx.fill();

    // Outer forged bezel
    const bezelStroke = inRefund
      ? palette.textDanger
      : isSel
        ? palette.interactableGold
        : isHover
          ? palette.textPrimary
          : status === "allocated"
            ? palette.textGold
            : status === "available"
              ? palette.beneficialTeal
              : status === "exclusiveLocked"
                ? palette.borderCrimson
                : tier === "keystone" || tier === "gateway"
                  ? palette.borderGold
                  : palette.borderStrong;

    ctx.fillStyle = palette.bgVoid;
    ctx.strokeStyle = bezelStroke;
    ctx.lineWidth = tier === "keystone" || isSel ? 2.2 : 1.8;
    drawNodeFramePath(ctx, tier, x, y, radius);
    ctx.fill();
    ctx.stroke();

    // Inner metallic socket gradient
    const innerR = tier === "keystone" ? radius - 6 : radius - 4.2;
    const coreGrad = ctx.createRadialGradient(
      x - innerR * 0.28,
      y - innerR * 0.3,
      innerR * 0.1,
      x,
      y,
      innerR
    );
    if (status === "allocated") {
      coreGrad.addColorStop(0, palette.interactableGold);
      coreGrad.addColorStop(0.55, accent === palette.textGold ? palette.borderGold : accent);
      coreGrad.addColorStop(1, palette.btnPrimaryBg);
    } else if (status === "available") {
      coreGrad.addColorStop(0, palette.textSuccess);
      coreGrad.addColorStop(0.56, palette.beneficialTeal);
      coreGrad.addColorStop(1, palette.bgSurface);
    } else if (status === "exclusiveLocked") {
      coreGrad.addColorStop(0, PASSIVE_TREE_FALLBACK_COLORS.nodeExclusiveCore);
      coreGrad.addColorStop(0.7, PASSIVE_TREE_FALLBACK_COLORS.nodeExclusiveEdge);
      coreGrad.addColorStop(1, palette.bgVoid);
    } else {
      coreGrad.addColorStop(0, PASSIVE_TREE_FALLBACK_COLORS.nodeLockedCore);
      coreGrad.addColorStop(0.65, palette.bgElevated);
      coreGrad.addColorStop(1, palette.bgVoid);
    }

    ctx.fillStyle = coreGrad;
    ctx.strokeStyle =
      status === "allocated"
        ? palette.interactableGold
        : status === "available"
          ? hexToRgba(palette.textSuccess, 0.8)
          : hexToRgba(palette.borderSubtle, 0.9);
    ctx.lineWidth = 1;
    drawNodeFramePath(ctx, tier === "keystone" ? "notable" : tier, x, y, innerR);
    ctx.fill();
    ctx.stroke();

    // Procedural vector icon glyph inside node
    const glyphColor =
      status === "allocated"
        ? palette.bgVoid
        : status === "available"
          ? palette.bgVoid
          : status === "exclusiveLocked"
            ? hexToRgba(palette.textDanger, 0.6)
            : hexToRgba(palette.textSecondary, 0.82);
    const glyphSize = tier === "keystone" ? 13 : tier === "gateway" ? 10.5 : tier === "notable" ? 9.5 : 8;
    drawNodeGlyph(ctx, glyph, x, y, glyphSize, glyphColor);

    // Selected dashed reticle
    if (isSel) {
      ctx.save();
      ctx.strokeStyle = palette.interactableGold;
      ctx.lineWidth = 1.6;
      ctx.setLineDash([4, 3]);
      ctx.beginPath();
      ctx.arc(x, y, radius + 6.5, 0, Math.PI * 2);
      ctx.stroke();
      ctx.restore();
    }

    ctx.restore();
  }
}

function drawLabelsLayer(
  ctx: CanvasRenderingContext2D,
  opts: RenderPassiveTreeOptions
): void {
  const {
    layout,
    camera,
    allocatedSet,
    unspentPoints,
    selectedId,
    hoveredId,
    matchingNodeIds,
    refundPreviewIds,
    palette,
  } = opts;

  const showAll = camera.zoom >= 0.56;

  ctx.save();
  ctx.textAlign = "center";
  ctx.lineJoin = "round";

  for (const ln of layout.nodes) {
    const { node, x, y, tier, radius, labelSide } = ln;
    const isSel = selectedId === node.id;
    const isHover = hoveredId === node.id;
    const isMatch = matchingNodeIds !== null && matchingNodeIds.has(node.id);
    const isImportant = tier === "keystone" || tier === "gateway";

    if (!showAll && !isImportant && !isSel && !isHover && !isMatch) continue;

    const status = getNodeStatus(node, allocatedSet, unspentPoints);
    const dimmed =
      matchingNodeIds !== null &&
      !isMatch &&
      !isSel &&
      !isHover &&
      !refundPreviewIds.has(node.id);

    ctx.globalAlpha = dimmed ? 0.22 : 1;

    const fontSize = tier === "keystone" ? 11.5 : tier === "gateway" ? 10.5 : 9.5;
    const weight = tier === "keystone" || status === "allocated" || isSel ? "700" : "500";
    ctx.font = `${weight} ${fontSize}px ${palette.fontSans}`;

    const rawLabel = opts.nodeLabels?.get(node.id) ?? node.name;
    const label = rawLabel.length > 22 ? `${rawLabel.slice(0, 21)}…` : rawLabel;
    const offset = radius + (tier === "keystone" ? 14 : 11);
    const ly = labelSide === "top" ? y - offset : y + offset;
    ctx.textBaseline = labelSide === "top" ? "bottom" : "top";

    ctx.lineWidth = 3.5;
    ctx.strokeStyle = palette.bgVoid;
    ctx.strokeText(label, x, ly);

    ctx.fillStyle = refundPreviewIds.has(node.id)
      ? palette.textDanger
      : status === "allocated"
        ? palette.textGold
        : status === "available"
          ? palette.textSuccess
          : status === "exclusiveLocked"
            ? palette.textMuted
            : isSel || isHover
              ? palette.textPrimary
              : palette.textSecondary;
    ctx.fillText(label, x, ly);
  }

  ctx.restore();
}

function drawBurstsLayer(
  ctx: CanvasRenderingContext2D,
  vfx: PassiveVfxState
): void {
  for (const b of vfx.bursts) {
    const p = Math.min(1, b.age / b.duration);
    const ease = 1 - Math.pow(1 - p, 3);
    const alpha = Math.max(0, 1 - p);

    ctx.save();
    // Expanding shockwave ring
    ctx.strokeStyle = hexToRgba(b.color, alpha * 0.9);
    ctx.lineWidth = (b.isKeystone ? 3.2 : 2.2) * (1 - p * 0.65);
    ctx.beginPath();
    ctx.arc(b.x, b.y, 12 + ease * (b.isKeystone ? 88 : 52), 0, Math.PI * 2);
    ctx.stroke();

    // Radial sparks
    ctx.fillStyle = hexToRgba(b.color, alpha);
    for (const pt of b.particles) {
      const dist = ease * pt.speed;
      const px = b.x + Math.cos(pt.angle) * dist;
      const py = b.y + Math.sin(pt.angle) * dist;
      ctx.beginPath();
      ctx.arc(px, py, Math.max(0.6, pt.size * (1 - p * 0.5)), 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.restore();
  }
}

function drawScreenVignette(
  ctx: CanvasRenderingContext2D,
  viewW: number,
  viewH: number,
  palette: CanvasPalette
): void {
  const vig = ctx.createRadialGradient(
    viewW * 0.5,
    viewH * 0.5,
    Math.min(viewW, viewH) * 0.36,
    viewW * 0.5,
    viewH * 0.5,
    Math.max(viewW, viewH) * 0.72
  );
  vig.addColorStop(0, "rgba(0, 0, 0, 0)");
  vig.addColorStop(1, "rgba(6, 5, 4, 0.52)");
  ctx.fillStyle = vig;
  ctx.fillRect(0, 0, viewW, viewH);

  // Engraved forged-brass corner brackets
  const m = 10;
  const len = 18;
  ctx.strokeStyle = hexToRgba(palette.borderGold, 0.55);
  ctx.lineWidth = 1.5;
  ctx.beginPath();
  ctx.moveTo(m, m + len); ctx.lineTo(m, m); ctx.lineTo(m + len, m);
  ctx.moveTo(viewW - m - len, m); ctx.lineTo(viewW - m, m); ctx.lineTo(viewW - m, m + len);
  ctx.moveTo(m, viewH - m - len); ctx.lineTo(m, viewH - m); ctx.lineTo(m + len, viewH - m);
  ctx.moveTo(viewW - m - len, viewH - m); ctx.lineTo(viewW - m, viewH - m); ctx.lineTo(viewW - m, viewH - m - len);
  ctx.stroke();
}

export function renderPassiveTreeCanvas(
  ctx: CanvasRenderingContext2D,
  opts: RenderPassiveTreeOptions
): void {
  const { viewW, viewH, camera } = opts;
  if (viewW <= 0 || viewH <= 0) return;

  drawAstrolabeBackdrop(ctx, opts);

  ctx.save();
  ctx.translate(viewW * 0.5, viewH * 0.5);
  ctx.scale(camera.zoom, camera.zoom);
  ctx.translate(-camera.x, -camera.y);

  drawAstrolabeGeometry(ctx, opts);
  drawEdgesLayer(ctx, opts);
  drawNodesLayer(ctx, opts);
  drawLabelsLayer(ctx, opts);
  drawBurstsLayer(ctx, opts.vfx);

  ctx.restore();

  drawScreenVignette(ctx, viewW, viewH, opts.palette);
}
