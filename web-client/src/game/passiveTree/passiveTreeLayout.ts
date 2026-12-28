import type { CatalogResponse } from "../../api/types";
import type { UiLang } from "../../i18n/uiText";

export type PassiveNode = CatalogResponse["passiveNodes"][number];
export type PassiveNodeTier = "gateway" | "minor" | "notable" | "keystone";
export type PassiveNodeStatus = "allocated" | "available" | "exclusiveLocked" | "locked";
export type LabelSide = "top" | "bottom" | "left" | "right";

export type PassiveGlyphKind =
  | "strength"
  | "agility"
  | "mind"
  | "iron"
  | "grace"
  | "mana"
  | "balance"
  | "tome"
  | "titan"
  | "crown"
  | "force"
  | "aim"
  | "blade"
  | "elemental"
  | "shadow"
  | "crit"
  | "tempo"
  | "pierce"
  | "eye"
  | "shard"
  | "decay"
  | "venom"
  | "ember"
  | "bleed"
  | "rot"
  | "ignite"
  | "blood"
  | "plague"
  | "entropy"
  | "pact"
  | "shelter"
  | "ward"
  | "bastion"
  | "spellward"
  | "voidward"
  | "fleet"
  | "deflect"
  | "lens"
  | "heart"
  | "aegis";

export interface LayoutNode {
  node: PassiveNode;
  x: number;
  y: number;
  tier: PassiveNodeTier;
  radius: number;
  branchKey: string;
  glyph: PassiveGlyphKind;
  labelSide: LabelSide;
}

export interface LayoutEdge {
  fromId: string;
  toId: string;
  kind: "prereq" | "exclusive";
  cx: number;
  cy: number;
  branchKey: string;
}

export interface BranchBanner {
  branch: string;
  title: string;
  roman: string;
  x: number;
  y: number;
  focusX: number;
  focusY: number;
  focusZoom: number;
  accentVar: string;
}

export interface TreeBounds {
  minX: number;
  maxX: number;
  minY: number;
  maxY: number;
}

export interface HybridTether {
  fromId: string;
  toId: string;
  cx: number;
  cy: number;
}

export interface PassiveTreeLayout {
  nodes: LayoutNode[];
  nodeById: Map<string, LayoutNode>;
  edges: LayoutEdge[];
  hybridTethers: HybridTether[];
  banners: BranchBanner[];
  bounds: TreeBounds;
}

interface CuratedPos {
  x: number;
  y: number;
  glyph: PassiveGlyphKind;
  labelSide: LabelSide;
  notable?: boolean;
}

const CURATED_NODES: Record<string, CuratedPos> = {
  // NW Wing — Attributes (Constellation I · Ascendant Might)
  PNS001: { x: -120, y: -68, glyph: "strength", labelSide: "top" },
  PNS002: { x: -206, y: -110, glyph: "agility", labelSide: "bottom" },
  PNS003: { x: -296, y: -152, glyph: "mind", labelSide: "bottom", notable: true },
  PNS004: { x: -258, y: -250, glyph: "iron", labelSide: "top", notable: true },
  PNS005: { x: -362, y: -66, glyph: "grace", labelSide: "bottom", notable: true },
  PNS006: { x: -386, y: -196, glyph: "mana", labelSide: "top" },
  PNS007: { x: -474, y: -238, glyph: "balance", labelSide: "bottom", notable: true },
  PNS008: { x: -442, y: -338, glyph: "tome", labelSide: "top", notable: true },
  PNS009: { x: -560, y: -162, glyph: "titan", labelSide: "bottom", notable: true },
  PNS010: { x: -580, y: -296, glyph: "crown", labelSide: "top" },

  // NE Wing — Combat (Constellation II · Crimson Reaver)
  PNS011: { x: 120, y: -68, glyph: "force", labelSide: "top" },
  PNS012: { x: 206, y: -110, glyph: "aim", labelSide: "bottom" },
  PNS013: { x: 296, y: -152, glyph: "blade", labelSide: "bottom", notable: true },
  PNS014: { x: 258, y: -250, glyph: "elemental", labelSide: "top", notable: true },
  PNS015: { x: 362, y: -66, glyph: "shadow", labelSide: "bottom", notable: true },
  PNS016: { x: 386, y: -196, glyph: "crit", labelSide: "top" },
  PNS017: { x: 474, y: -238, glyph: "tempo", labelSide: "bottom", notable: true },
  PNS018: { x: 442, y: -338, glyph: "pierce", labelSide: "top", notable: true },
  PNS019: { x: 560, y: -162, glyph: "eye", labelSide: "bottom", notable: true },
  PNS020: { x: 580, y: -296, glyph: "shard", labelSide: "top" },

  // SE Wing — DoT (Constellation III · Eldritch Plague)
  PNS021: { x: 118, y: 66, glyph: "decay", labelSide: "bottom" },
  PNS022: { x: 188, y: 100, glyph: "venom", labelSide: "top" },
  PNS023: { x: 258, y: 136, glyph: "ember", labelSide: "bottom" },
  PNS024: { x: 328, y: 172, glyph: "bleed", labelSide: "top", notable: true },
  PNS025: { x: 290, y: 276, glyph: "rot", labelSide: "bottom", notable: true },
  PNS026: { x: 392, y: 88, glyph: "ignite", labelSide: "top", notable: true },
  PNS027: { x: 402, y: 206, glyph: "blood", labelSide: "bottom" },
  PNS028: { x: 474, y: 236, glyph: "plague", labelSide: "top", notable: true },
  PNS029: { x: 548, y: 266, glyph: "entropy", labelSide: "bottom" },
  PNS030: { x: 624, y: 298, glyph: "pact", labelSide: "top" },

  // SW Wing — Utility (Constellation IV · Bastion of Iron)
  PNS031: { x: -118, y: 66, glyph: "shelter", labelSide: "bottom" },
  PNS032: { x: -188, y: 100, glyph: "ward", labelSide: "top" },
  PNS033: { x: -258, y: 136, glyph: "bastion", labelSide: "bottom", notable: true },
  PNS034: { x: -320, y: 56, glyph: "spellward", labelSide: "top", notable: true },
  PNS035: { x: -290, y: 276, glyph: "voidward", labelSide: "bottom", notable: true },
  PNS036: { x: -348, y: 172, glyph: "fleet", labelSide: "top", notable: true },
  PNS037: { x: -428, y: 210, glyph: "deflect", labelSide: "bottom" },
  PNS038: { x: -506, y: 246, glyph: "lens", labelSide: "top", notable: true },
  PNS039: { x: -584, y: 280, glyph: "heart", labelSide: "bottom" },
  PNS040: { x: -666, y: 316, glyph: "aegis", labelSide: "top" },

  // Sub-Cluster 1: Attributes Specialization (NW pocket, PNS041-PNS046)
  PNS041: { x: -168, y: -212, glyph: "mana", labelSide: "top" },
  PNS042: { x: -168, y: -312, glyph: "iron", labelSide: "bottom", notable: true },
  PNS043: { x: -258, y: -364, glyph: "mind", labelSide: "top", notable: true },
  PNS044: { x: -86, y: -362, glyph: "agility", labelSide: "top", notable: true },
  PNS045: { x: -168, y: -414, glyph: "balance", labelSide: "bottom", notable: true },
  PNS046: { x: -262, y: -468, glyph: "crown", labelSide: "top" },

  // Sub-Cluster 2: Combat Specialization (NE pocket, PNS047-PNS052)
  PNS047: { x: 168, y: -212, glyph: "elemental", labelSide: "top" },
  PNS048: { x: 168, y: -312, glyph: "pierce", labelSide: "bottom", notable: true },
  PNS049: { x: 258, y: -364, glyph: "shard", labelSide: "top", notable: true },
  PNS050: { x: 86, y: -362, glyph: "tempo", labelSide: "top", notable: true },
  PNS051: { x: 168, y: -414, glyph: "crit", labelSide: "bottom", notable: true },
  PNS052: { x: 262, y: -468, glyph: "blade", labelSide: "top" },

  // Sub-Cluster 3: DoT Specialization (SE pocket, PNS053-PNS058)
  PNS053: { x: 168, y: 204, glyph: "venom", labelSide: "bottom" },
  PNS054: { x: 168, y: 308, glyph: "ember", labelSide: "top", notable: true },
  PNS055: { x: 262, y: 374, glyph: "plague", labelSide: "bottom", notable: true },
  PNS056: { x: 86, y: 362, glyph: "ignite", labelSide: "bottom", notable: true },
  PNS057: { x: 168, y: 412, glyph: "rot", labelSide: "top", notable: true },
  PNS058: { x: 264, y: 468, glyph: "entropy", labelSide: "bottom" },

  // Sub-Cluster 4: Utility Specialization (SW pocket, PNS059-PNS064)
  PNS059: { x: -168, y: 204, glyph: "spellward", labelSide: "bottom" },
  PNS060: { x: -168, y: 308, glyph: "tempo", labelSide: "top", notable: true },
  PNS061: { x: -262, y: 374, glyph: "fleet", labelSide: "bottom", notable: true },
  PNS062: { x: -86, y: 362, glyph: "bastion", labelSide: "bottom", notable: true },
  PNS063: { x: -168, y: 412, glyph: "ward", labelSide: "top", notable: true },
  PNS064: { x: -264, y: 468, glyph: "aegis", labelSide: "bottom" },

  // Cardinal Hybrid Mastery Bridges (N/E/S/W, PNS065-PNS076)
  PNS065: { x: 0, y: -240, glyph: "blade", labelSide: "top" },
  PNS066: { x: 0, y: -346, glyph: "elemental", labelSide: "bottom", notable: true },
  PNS067: { x: 0, y: -462, glyph: "crown", labelSide: "top" },

  PNS068: { x: 518, y: 0, glyph: "bleed", labelSide: "top" },
  PNS069: { x: 628, y: 0, glyph: "venom", labelSide: "bottom", notable: true },
  PNS070: { x: 742, y: 0, glyph: "pact", labelSide: "top" },

  PNS071: { x: 0, y: 240, glyph: "voidward", labelSide: "bottom" },
  PNS072: { x: 0, y: 346, glyph: "plague", labelSide: "top", notable: true },
  PNS073: { x: 0, y: 462, glyph: "shard", labelSide: "bottom" },

  PNS074: { x: -518, y: 0, glyph: "iron", labelSide: "top" },
  PNS075: { x: -628, y: 0, glyph: "bastion", labelSide: "bottom", notable: true },
  PNS076: { x: -742, y: 0, glyph: "titan", labelSide: "top" },
};

const HYBRID_TETHER_PAIRS: ReadonlyArray<readonly [string, string, number]> = [
  ["PNS065", "PNS047", -0.14],
  ["PNS068", "PNS026", 0.14],
  ["PNS071", "PNS059", 0.14],
  ["PNS074", "PNS005", -0.14],
];

const BRANCH_META: Record<
  string,
  { roman: string; title: string; x: number; y: number; focusX: number; focusY: number; focusZoom: number; accentVar: string; sectorAngle: number }
> = {
  Attributes: {
    roman: "I",
    title: "ASCENDANT MIGHT",
    x: -440,
    y: -522,
    focusX: -320,
    focusY: -265,
    focusZoom: 0.78,
    accentVar: "--text-gold",
    sectorAngle: (-3 * Math.PI) / 4,
  },
  Combat: {
    roman: "II",
    title: "CRIMSON REAVER",
    x: 440,
    y: -522,
    focusX: 355,
    focusY: -260,
    focusZoom: 0.78,
    accentVar: "--res-health-bright",
    sectorAngle: -Math.PI / 4,
  },
  DoT: {
    roman: "III",
    title: "ELDRITCH PLAGUE",
    x: 440,
    y: 526,
    focusX: 345,
    focusY: 265,
    focusZoom: 0.76,
    accentVar: "--dot-violet",
    sectorAngle: Math.PI / 4,
  },
  Utility: {
    roman: "IV",
    title: "BASTION OF IRON",
    x: -440,
    y: 526,
    focusX: -365,
    focusY: 260,
    focusZoom: 0.76,
    accentVar: "--beneficial-teal",
    sectorAngle: (3 * Math.PI) / 4,
  },
};

const BRANCH_TITLES_VI: Readonly<Record<string, string>> = {
  Attributes: "UY LỰC PHI THĂNG",
  Combat: "HUYẾT SÁT CUỒNG ĐỒ",
  DoT: "TÀ DỊCH VIỄN CỔ",
  Utility: "THIẾT LŨY BẤT DIỆT",
};

export function getBranchBannerTitle(branch: string, defaultTitle: string, lang: UiLang = "en"): string {
  if (lang === "vi") return BRANCH_TITLES_VI[branch] ?? defaultTitle;
  return defaultTitle;
}

export function getBranchAccentVar(branch: string): string {
  return BRANCH_META[branch]?.accentVar ?? "--text-gold";
}

function inferGlyph(node: PassiveNode): PassiveGlyphKind {
  const txt = `${node.name} ${node.description}`.toLowerCase();
  if (node.isKeystone) return "crown";
  if (txt.includes("block") || txt.includes("shield") || txt.includes("aegis")) return "bastion";
  if (txt.includes("fire") || txt.includes("ignite") || txt.includes("ember")) return "ember";
  if (txt.includes("poison") || txt.includes("acid") || txt.includes("venom")) return "venom";
  if (txt.includes("chaos") || txt.includes("rot") || txt.includes("plague")) return "plague";
  if (txt.includes("crit") || txt.includes("execution")) return "crit";
  if (txt.includes("evasion") || txt.includes("speed") || txt.includes("cooldown")) return "fleet";
  if (txt.includes("mana") || txt.includes("intelligence")) return "mana";
  if (txt.includes("health") || txt.includes("strength")) return "heart";
  if (txt.includes("dexterity") || txt.includes("accuracy")) return "aim";
  if (txt.includes("resist")) return "spellward";
  return "blade";
}

function resolveTier(node: PassiveNode, curated?: CuratedPos): PassiveNodeTier {
  if (node.isKeystone) return "keystone";
  if (!node.prerequisiteNodeId) return "gateway";
  if (curated?.notable || node.alternativeNodes.length > 0) return "notable";
  return "minor";
}

function tierRadius(tier: PassiveNodeTier): number {
  switch (tier) {
    case "keystone":
      return 27;
    case "gateway":
      return 21;
    case "notable":
      return 18;
    default:
      return 14.5;
  }
}

function curvedControlPoint(
  ax: number,
  ay: number,
  bx: number,
  by: number,
  bendFactor: number
): { cx: number; cy: number } {
  const mx = (ax + bx) * 0.5;
  const my = (ay + by) * 0.5;
  const dx = bx - ax;
  const dy = by - ay;
  const len = Math.hypot(dx, dy) || 1;
  // Normal perpendicular vector
  const nx = -dy / len;
  const ny = dx / len;
  const offset = len * bendFactor;
  return { cx: mx + nx * offset, cy: my + ny * offset };
}

export function computePassiveTreeLayout(nodes: PassiveNode[]): PassiveTreeLayout {
  const nodeById = new Map<string, LayoutNode>();
  const layoutNodes: LayoutNode[] = [];
  const unknownCountsByBranch = new Map<string, number>();

  for (const node of nodes) {
    const curated = CURATED_NODES[node.id];
    const tier = resolveTier(node, curated);
    const radius = tierRadius(tier);
    let x: number;
    let y: number;
    let glyph: PassiveGlyphKind;
    let labelSide: LabelSide;

    if (curated) {
      x = curated.x;
      y = curated.y;
      glyph = curated.glyph;
      labelSide = curated.labelSide;
    } else {
      const idx = unknownCountsByBranch.get(node.branch) ?? 0;
      unknownCountsByBranch.set(node.branch, idx + 1);
      const baseAngle = BRANCH_META[node.branch]?.sectorAngle ?? 0;
      const spread = (idx % 3 - 1) * 0.19;
      const ring = 860 + Math.floor(idx / 3) * 96;
      x = Math.cos(baseAngle + spread) * ring;
      y = Math.sin(baseAngle + spread) * ring;
      glyph = inferGlyph(node);
      labelSide = y < 0 ? "top" : "bottom";
    }

    const ln: LayoutNode = {
      node,
      x,
      y,
      tier,
      radius,
      branchKey: node.branch,
      glyph,
      labelSide,
    };
    layoutNodes.push(ln);
    nodeById.set(node.id, ln);
  }

  const edges: LayoutEdge[] = [];
  for (const ln of layoutNodes) {
    const prereqId = ln.node.prerequisiteNodeId;
    if (prereqId) {
      const parent = nodeById.get(prereqId);
      if (parent) {
        const isBranchOff = ln.node.alternativeNodes.length > 0;
        // Subtle inward/outward curve so conduits read as organic constellation arcs
        const bend = isBranchOff ? (ln.y < parent.y ? -0.14 : 0.14) : 0.04;
        const { cx, cy } = curvedControlPoint(parent.x, parent.y, ln.x, ln.y, bend);
        edges.push({
          fromId: parent.node.id,
          toId: ln.node.id,
          kind: "prereq",
          cx,
          cy,
          branchKey: ln.branchKey,
        });
      }
    }

    for (const altId of ln.node.alternativeNodes) {
      if (ln.node.id < altId) {
        const other = nodeById.get(altId);
        if (other) {
          // Gentle bow away from the origin for mutual-exclusion arcs
          const mx = (ln.x + other.x) * 0.5;
          const my = (ln.y + other.y) * 0.5;
          const mLen = Math.hypot(mx, my) || 1;
          const bow = 26;
          edges.push({
            fromId: ln.node.id,
            toId: other.node.id,
            kind: "exclusive",
            cx: mx + (mx / mLen) * bow,
            cy: my + (my / mLen) * bow,
            branchKey: ln.branchKey,
          });
        }
      }
    }
  }

  const hybridTethers: HybridTether[] = [];
  for (const [fromId, toId, bend] of HYBRID_TETHER_PAIRS) {
    const a = nodeById.get(fromId);
    const b = nodeById.get(toId);
    if (!a || !b) continue;
    const { cx, cy } = curvedControlPoint(a.x, a.y, b.x, b.y, bend);
    hybridTethers.push({ fromId, toId, cx, cy });
  }

  let minX = -810;
  let maxX = 810;
  let minY = -556;
  let maxY = 556;
  for (const ln of layoutNodes) {
    minX = Math.min(minX, ln.x - ln.radius - 48);
    maxX = Math.max(maxX, ln.x + ln.radius + 48);
    minY = Math.min(minY, ln.y - ln.radius - 48);
    maxY = Math.max(maxY, ln.y + ln.radius + 48);
  }

  const branchSet = new Set(nodes.map((n) => n.branch));
  const banners: BranchBanner[] = [];
  for (const branch of branchSet) {
    const meta = BRANCH_META[branch];
    if (meta) {
      banners.push({
        branch,
        title: meta.title,
        roman: meta.roman,
        x: meta.x,
        y: meta.y,
        focusX: meta.focusX,
        focusY: meta.focusY,
        focusZoom: meta.focusZoom,
        accentVar: meta.accentVar,
      });
    } else {
      const bNodes = layoutNodes.filter((n) => n.branchKey === branch);
      const avgX = bNodes.reduce((s, n) => s + n.x, 0) / Math.max(1, bNodes.length);
      const minBY = Math.min(...bNodes.map((n) => n.y));
      banners.push({
        branch,
        title: branch.toUpperCase(),
        roman: "V",
        x: avgX,
        y: minBY - 48,
        focusX: avgX,
        focusY: bNodes.reduce((s, n) => s + n.y, 0) / Math.max(1, bNodes.length),
        focusZoom: 1,
        accentVar: "--text-gold",
      });
    }
  }

  return {
    nodes: layoutNodes,
    nodeById,
    edges,
    hybridTethers,
    banners,
    bounds: { minX, maxX, minY, maxY },
  };
}

export function getNodeStatus(
  node: PassiveNode,
  allocatedSet: ReadonlySet<string>,
  unspentPoints: number
): PassiveNodeStatus {
  if (allocatedSet.has(node.id)) return "allocated";
  if (node.alternativeNodes.some((altId) => allocatedSet.has(altId))) return "exclusiveLocked";
  if (node.prerequisiteNodeId && !allocatedSet.has(node.prerequisiteNodeId)) return "locked";
  return unspentPoints > 0 ? "available" : "locked";
}

export function isNodeAllocatableNow(
  node: PassiveNode,
  allocatedSet: ReadonlySet<string>,
  unspentPoints: number
): boolean {
  return getNodeStatus(node, allocatedSet, unspentPoints) === "available";
}

export interface PrereqChainResult {
  /** Unallocated nodes ordered from earliest required ancestor down to target nodeId. */
  nodeIds: string[];
  /** Edge pairs (`fromId->toId`) belonging to the path preview. */
  edgeKeys: Set<string>;
  /** True if any node on the required path is blocked by a mutually exclusive choice. */
  blockedByExclusive: boolean;
}

export function getPrerequisiteChain(
  nodeId: string,
  nodeById: ReadonlyMap<string, LayoutNode>,
  allocatedSet: ReadonlySet<string>
): PrereqChainResult {
  const chain: string[] = [];
  const edgeKeys = new Set<string>();
  const visited = new Set<string>();
  let blockedByExclusive = false;

  let currentId: string | undefined = nodeId;
  while (currentId && !visited.has(currentId)) {
    visited.add(currentId);
    const ln = nodeById.get(currentId);
    if (!ln) break;
    if (allocatedSet.has(currentId)) break;

    chain.push(currentId);
    if (ln.node.alternativeNodes.some((alt) => allocatedSet.has(alt))) {
      blockedByExclusive = true;
    }

    const parentId = ln.node.prerequisiteNodeId;
    if (parentId && nodeById.has(parentId)) {
      edgeKeys.add(`${parentId}->${currentId}`);
      currentId = parentId;
    } else {
      break;
    }
  }

  chain.reverse();
  return { nodeIds: chain, edgeKeys, blockedByExclusive };
}

/**
 * Mirrors `Rpg.Core.Progression.PassiveTree.RefundWithCascade` root-gateway BFS.
 * Returns all node IDs (including `nodeId`) that will be removed if `nodeId` is refunded.
 */
export function getCascadeRefundSet(
  nodeId: string,
  allocatedSet: ReadonlySet<string>,
  nodes: PassiveNode[]
): Set<string> {
  const result = new Set<string>();
  if (!allocatedSet.has(nodeId)) return result;

  const remaining = new Set<string>(allocatedSet);
  remaining.delete(nodeId);
  result.add(nodeId);

  const byId = new Map<string, PassiveNode>();
  for (const n of nodes) byId.set(n.id, n);

  const reachable = new Set<string>();
  const queue: string[] = [];

  for (const id of remaining) {
    const n = byId.get(id);
    if (n && !n.prerequisiteNodeId) {
      reachable.add(id);
      queue.push(id);
    }
  }

  while (queue.length > 0) {
    const curr = queue.shift()!;
    for (const id of remaining) {
      if (reachable.has(id)) continue;
      const candidate = byId.get(id);
      if (candidate && candidate.prerequisiteNodeId === curr) {
        reachable.add(id);
        queue.push(id);
      }
    }
  }

  for (const id of remaining) {
    if (!reachable.has(id)) {
      result.add(id);
    }
  }

  return result;
}

export function matchesPassiveFilter(
  node: PassiveNode,
  searchQuery: string,
  branchFilter: string | null,
  localizedName?: string,
  localizedDescription?: string
): boolean {
  if (branchFilter && branchFilter !== "ALL" && node.branch !== branchFilter) {
    return false;
  }
  const q = searchQuery.trim().toLowerCase();
  if (!q) return true;
  return (
    node.id.toLowerCase().includes(q) ||
    node.name.toLowerCase().includes(q) ||
    node.description.toLowerCase().includes(q) ||
    (localizedName !== undefined && localizedName.toLowerCase().includes(q)) ||
    (localizedDescription !== undefined && localizedDescription.toLowerCase().includes(q)) ||
    node.branch.toLowerCase().includes(q)
  );
}
