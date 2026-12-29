import { useCallback, useEffect, useMemo, useRef, useState } from "react";
import { Minus, Plus, RotateCcw, Search, Sparkles, Undo2, X } from "lucide-react";
import {
  computePassiveTreeLayout,
  getCascadeRefundSet,
  getNodeStatus,
  getPrerequisiteChain,
  isNodeAllocatableNow,
  matchesPassiveFilter,
  type PassiveNode,
  type PassiveNodeTier,
} from "../game/passiveTree/passiveTreeLayout";
import {
  advancePassiveVfx,
  clampCamera,
  computeFitCamera,
  createPassiveVfxState,
  hitTestNode,
  MAX_ZOOM,
  MIN_ZOOM,
  renderPassiveTreeCanvas,
  resolveCanvasPalette,
  screenToWorld,
  spawnAllocationBurst,
  worldToScreen,
  type CameraState,
  type CanvasPalette,
} from "../game/passiveTree/passiveTreeCanvasRenderer";
import { getPassiveNodeDescription, getPassiveNodeName } from "../game/displayNames";
import { playSfx } from "../game/soundEngine";
import { getServerLocaleRevision, t, type UiLang } from "../i18n/uiText";

export interface PassiveTreeCanvasProps {
  nodes: PassiveNode[];
  allocatedIds: string[];
  unspentPoints: number;
  totalPointsEarned?: number;
  characterLevel?: number;
  busy: boolean;
  onAllocate: (id: string) => void;
  onRefund?: (id: string) => void;
  onUndo?: () => void;
  lang?: UiLang;
}

const DEFAULT_BRANCH_ORDER = ["Attributes", "Combat", "DoT", "Utility"] as const;

export function PassiveTreeCanvas({
  nodes,
  allocatedIds,
  unspentPoints,
  totalPointsEarned,
  characterLevel,
  busy,
  onAllocate,
  onRefund,
  onUndo,
  lang = "en",
}: PassiveTreeCanvasProps) {
  const stageRef = useRef<HTMLDivElement | null>(null);
  const canvasRef = useRef<HTMLCanvasElement | null>(null);

  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [hoveredId, setHoveredId] = useState<string | null>(null);
  const [previewRefundId, setPreviewRefundId] = useState<string | null>(null);
  const [branchFilter, setBranchFilter] = useState<string>("ALL");
  const [searchQuery, setSearchQuery] = useState<string>("");
  const [zoomPct, setZoomPct] = useState<number>(100);
  const [isDragging, setIsDragging] = useState(false);

  const layout = useMemo(() => computePassiveTreeLayout(nodes), [nodes]);
  const allocatedSet = useMemo(() => new Set(allocatedIds), [allocatedIds]);

  const branchList = useMemo(() => {
    const present = new Set(nodes.map((n) => n.branch));
    const ordered: string[] = [];
    for (const b of DEFAULT_BRANCH_ORDER) {
      if (present.has(b)) ordered.push(b);
    }
    for (const b of present) {
      if (!ordered.includes(b)) ordered.push(b);
    }
    return ordered;
  }, [nodes]);

  const branchCounts = useMemo(() => {
    const counts: Record<string, { alloc: number; total: number }> = {};
    for (const n of nodes) {
      if (!counts[n.branch]) counts[n.branch] = { alloc: 0, total: 0 };
      counts[n.branch].total += 1;
      if (allocatedSet.has(n.id)) counts[n.branch].alloc += 1;
    }
    return counts;
  }, [allocatedSet, nodes]);

  const localeRev = getServerLocaleRevision();
  const localizedNodeLabels = useMemo(() => {
    const map = new Map<string, string>();
    for (const n of nodes) {
      map.set(n.id, getPassiveNodeName(n, lang));
    }
    return map;
  }, [nodes, lang, localeRev]);

  const matchingNodeIds = useMemo(() => {
    const hasFilter = searchQuery.trim().length > 0 || branchFilter !== "ALL";
    if (!hasFilter) return null;
    const set = new Set<string>();
    for (const n of nodes) {
      const locName = localizedNodeLabels.get(n.id);
      const locDesc = getPassiveNodeDescription(n, lang);
      if (matchesPassiveFilter(n, searchQuery, branchFilter, locName, locDesc)) {
        set.add(n.id);
      }
    }
    return set;
  }, [branchFilter, lang, localizedNodeLabels, nodes, searchQuery]);

  const activePathNodeId = hoveredId ?? selectedId;
  const prereqChain = useMemo(() => {
    if (!activePathNodeId) {
      return { nodeIds: new Set<string>(), edgeKeys: new Set<string>(), blocked: false };
    }
    if (allocatedSet.has(activePathNodeId)) {
      return { nodeIds: new Set<string>(), edgeKeys: new Set<string>(), blocked: false };
    }
    const res = getPrerequisiteChain(activePathNodeId, layout.nodeById, allocatedSet);
    return {
      nodeIds: new Set(res.nodeIds),
      edgeKeys: res.edgeKeys,
      blocked: res.blockedByExclusive,
    };
  }, [activePathNodeId, allocatedSet, layout.nodeById]);

  const refundPreviewIds = useMemo(() => {
    if (!previewRefundId || !allocatedSet.has(previewRefundId)) return new Set<string>();
    return getCascadeRefundSet(previewRefundId, allocatedSet, nodes);
  }, [allocatedSet, nodes, previewRefundId]);

  const selectedRefundCascade = useMemo(() => {
    if (!selectedId || !allocatedSet.has(selectedId)) return new Set<string>();
    return getCascadeRefundSet(selectedId, allocatedSet, nodes);
  }, [allocatedSet, nodes, selectedId]);

  // Mutable animation & camera refs for zero-overhead 60fps canvas rendering
  const camRef = useRef<CameraState>({ x: 0, y: 0, zoom: 0.72 });
  const targetCamRef = useRef<CameraState>({ x: 0, y: 0, zoom: 0.72 });
  const velRef = useRef<{ vx: number; vy: number }>({ vx: 0, vy: 0 });
  const sizeRef = useRef<{ w: number; h: number }>({ w: 960, h: 520 });
  const hasFittedRef = useRef(false);
  const vfxRef = useRef(createPassiveVfxState());
  const paletteRef = useRef<CanvasPalette | null>(null);
  const dragRef = useRef<{
    pointerId: number;
    startX: number;
    startY: number;
    lastX: number;
    lastY: number;
    lastTs: number;
    camStartX: number;
    camStartY: number;
    moved: boolean;
  } | null>(null);

  const reducedMotionRef = useRef<boolean>(false);
  useEffect(() => {
    if (typeof window === "undefined" || typeof window.matchMedia !== "function") return;
    const mq = window.matchMedia("(prefers-reduced-motion: reduce)");
    reducedMotionRef.current = mq.matches;
    const onChange = (e: MediaQueryListEvent) => {
      reducedMotionRef.current = e.matches;
    };
    mq.addEventListener?.("change", onChange);
    return () => mq.removeEventListener?.("change", onChange);
  }, []);

  // Keep latest render props in a ref so the rAF loop stays mounted smoothly
  const stateRef = useRef({
    layout,
    allocatedSet,
    unspentPoints,
    selectedId,
    hoveredId,
    prereqChain,
    refundPreviewIds,
    matchingNodeIds,
    branchFilter,
    lang,
    localizedNodeLabels,
  });
  stateRef.current = {
    layout,
    allocatedSet,
    unspentPoints,
    selectedId,
    hoveredId,
    prereqChain,
    refundPreviewIds,
    matchingNodeIds,
    branchFilter,
    lang,
    localizedNodeLabels,
  };

  // Detect newly allocated nodes to spawn celebratory starburst VFX
  const prevAllocatedRef = useRef<Set<string>>(new Set(allocatedIds));
  useEffect(() => {
    const prev = prevAllocatedRef.current;
    const palette = paletteRef.current ?? resolveCanvasPalette(stageRef.current);
    for (const id of allocatedIds) {
      if (!prev.has(id)) {
        const ln = layout.nodeById.get(id);
        if (ln) {
          const color =
            ln.branchKey === "Combat"
              ? palette.resHealthBright
              : ln.branchKey === "DoT"
                ? palette.dotViolet
                : ln.branchKey === "Utility"
                  ? palette.beneficialTeal
                  : palette.interactableGold;
          spawnAllocationBurst(
            vfxRef.current,
            ln.x,
            ln.y,
            ln.tier === "keystone" ? palette.interactableGold : color,
            ln.tier === "keystone"
          );
          if (ln.tier === "keystone") {
            playSfx("SFX_LEVEL_UP");
          }
        }
      }
    }
    prevAllocatedRef.current = new Set(allocatedIds);
  }, [allocatedIds, layout.nodeById]);

  // Clear refund preview if node is no longer allocated
  useEffect(() => {
    if (previewRefundId && !allocatedSet.has(previewRefundId)) {
      setPreviewRefundId(null);
    }
  }, [allocatedSet, previewRefundId]);

  const fitView = useCallback((instant = false) => {
    const { w, h } = sizeRef.current;
    const fit = computeFitCamera(layout.bounds, w, h, 26);
    targetCamRef.current = fit;
    velRef.current = { vx: 0, vy: 0 };
    if (instant || reducedMotionRef.current) {
      camRef.current = { ...fit };
      setZoomPct(Math.round(fit.zoom * 100));
    }
  }, [layout.bounds]);

  const focusBranch = useCallback((branch: string) => {
    setBranchFilter(branch);
    playSfx("UI_CLICK");
    if (branch === "ALL") {
      fitView(false);
      return;
    }
    const banner = layout.banners.find((b) => b.branch === branch);
    if (banner) {
      const target = clampCamera({
        x: banner.focusX,
        y: banner.focusY,
        zoom: banner.focusZoom,
      });
      targetCamRef.current = target;
      velRef.current = { vx: 0, vy: 0 };
      if (reducedMotionRef.current) {
        camRef.current = { ...target };
        setZoomPct(Math.round(target.zoom * 100));
      }
    }
  }, [fitView, layout.banners]);

  const zoomBy = useCallback((delta: number) => {
    const next = clampCamera({
      ...targetCamRef.current,
      zoom: targetCamRef.current.zoom + delta,
    });
    targetCamRef.current = next;
    if (reducedMotionRef.current) {
      camRef.current = { ...next };
      setZoomPct(Math.round(next.zoom * 100));
    }
  }, []);

  // ResizeObserver for crisp High-DPI sizing + initial fit-to-view
  useEffect(() => {
    const stage = stageRef.current;
    const canvas = canvasRef.current;
    if (!stage || !canvas) return;

    const applySize = () => {
      const rect = stage.getBoundingClientRect();
      const w = Math.max(240, Math.round(rect.width));
      const h = Math.max(260, Math.round(rect.height));
      const dpr = Math.min(2, window.devicePixelRatio || 1);
      sizeRef.current = { w, h };
      if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
        canvas.width = Math.round(w * dpr);
        canvas.height = Math.round(h * dpr);
      }
      if (!hasFittedRef.current && w > 0 && h > 0) {
        hasFittedRef.current = true;
        fitView(true);
      }
    };

    paletteRef.current = resolveCanvasPalette(stage);
    applySize();

    if (typeof ResizeObserver !== "undefined") {
      const ro = new ResizeObserver(applySize);
      ro.observe(stage);
      return () => ro.disconnect();
    }
    window.addEventListener("resize", applySize);
    return () => window.removeEventListener("resize", applySize);
  }, [fitView]);

  // Native non-passive wheel handler for smooth zoom-to-cursor
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const onWheel = (e: WheelEvent) => {
      e.preventDefault();
      const rect = canvas.getBoundingClientRect();
      const sx = e.clientX - rect.left;
      const sy = e.clientY - rect.top;
      const { w, h } = sizeRef.current;
      const prev = targetCamRef.current;
      const factor = e.deltaY < 0 ? 1.12 : 1 / 1.12;
      const nextZoom = Math.max(MIN_ZOOM, Math.min(MAX_ZOOM, prev.zoom * factor));
      const anchorBefore = screenToWorld(sx, sy, prev, w, h);
      const nextX = anchorBefore.wx - (sx - w * 0.5) / nextZoom;
      const nextY = anchorBefore.wy - (sy - h * 0.5) / nextZoom;
      const next = clampCamera({ x: nextX, y: nextY, zoom: nextZoom });
      targetCamRef.current = next;
      velRef.current = { vx: 0, vy: 0 };
      if (reducedMotionRef.current) {
        camRef.current = { ...next };
        setZoomPct(Math.round(next.zoom * 100));
      }
    };
    canvas.addEventListener("wheel", onWheel, { passive: false });
    return () => canvas.removeEventListener("wheel", onWheel);
  }, []);

  // 60fps render loop
  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext("2d");
    if (!ctx) return;

    let rafId = 0;
    let lastTime = performance.now();
    let lastReportedZoom = Math.round(camRef.current.zoom * 100);

    const frame = (now: number) => {
      const dt = Math.min(0.05, Math.max(0.001, (now - lastTime) / 1000));
      lastTime = now;

      // Apply drag inertia when released
      if (!dragRef.current) {
        const vel = velRef.current;
        if (Math.abs(vel.vx) > 2 || Math.abs(vel.vy) > 2) {
          targetCamRef.current = clampCamera({
            ...targetCamRef.current,
            x: targetCamRef.current.x - vel.vx * dt,
            y: targetCamRef.current.y - vel.vy * dt,
          });
          const decay = Math.exp(-7.5 * dt);
          vel.vx *= decay;
          vel.vy *= decay;
        } else {
          vel.vx = 0;
          vel.vy = 0;
        }
      }

      // Smooth camera interpolation
      const cur = camRef.current;
      const tgt = targetCamRef.current;
      const lerp = reducedMotionRef.current || dragRef.current ? 1 : 1 - Math.exp(-13 * dt);
      cur.x += (tgt.x - cur.x) * lerp;
      cur.y += (tgt.y - cur.y) * lerp;
      cur.zoom += (tgt.zoom - cur.zoom) * lerp;

      const nextPct = Math.round(cur.zoom * 100);
      if (nextPct !== lastReportedZoom) {
        lastReportedZoom = nextPct;
        setZoomPct(nextPct);
      }

      advancePassiveVfx(vfxRef.current, dt);

      const { w, h } = sizeRef.current;
      const dpr = Math.min(2, window.devicePixelRatio || 1);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

      const s = stateRef.current;
      renderPassiveTreeCanvas(ctx, {
        layout: s.layout,
        camera: cur,
        viewW: w,
        viewH: h,
        timeSec: now * 0.001,
        allocatedSet: s.allocatedSet,
        unspentPoints: s.unspentPoints,
        selectedId: s.selectedId,
        hoveredId: s.hoveredId,
        prereqPathNodeIds: s.prereqChain.nodeIds,
        prereqPathEdgeKeys: s.prereqChain.edgeKeys,
        prereqPathBlocked: s.prereqChain.blocked,
        refundPreviewIds: s.refundPreviewIds,
        matchingNodeIds: s.matchingNodeIds,
        activeBranchFilter: s.branchFilter,
        palette: paletteRef.current ?? resolveCanvasPalette(stageRef.current),
        vfx: vfxRef.current,
        reducedMotion: reducedMotionRef.current,
        lang: s.lang,
        nodeLabels: s.localizedNodeLabels,
      });

      rafId = requestAnimationFrame(frame);
    };

    rafId = requestAnimationFrame(frame);
    return () => cancelAnimationFrame(rafId);
  }, []);

  const getAllocBlockReason = useCallback((node: PassiveNode): string | null => {
    if (allocatedSet.has(node.id)) return t(lang, "alreadyAllocated");
    if (node.alternativeNodes.some((altId) => allocatedSet.has(altId))) return t(lang, "exclusiveBlocked");
    if (node.prerequisiteNodeId && !allocatedSet.has(node.prerequisiteNodeId)) return t(lang, "prereqRequired");
    if (unspentPoints < 1) return t(lang, "noPassivePoints");
    return null;
  }, [allocatedSet, lang, unspentPoints]);

  const branchLabel = (branch: string) => {
    if (branch === "Attributes") return t(lang, "branchAttributes");
    if (branch === "Combat") return t(lang, "branchCombat");
    if (branch === "DoT") return t(lang, "branchDoT");
    if (branch === "Utility") return t(lang, "branchUtility");
    return branch;
  };

  const tierLabel = (tier: PassiveNodeTier) => {
    if (tier === "keystone") return t(lang, "keystoneBadge");
    if (tier === "gateway") return t(lang, "tierGateway");
    if (tier === "notable") return t(lang, "tierNotable");
    return t(lang, "tierMinor");
  };

  const handlePointerDown = (e: React.PointerEvent<HTMLCanvasElement>) => {
    if (e.button !== 0 && e.button !== 1) return;
    velRef.current = { vx: 0, vy: 0 };
    dragRef.current = {
      pointerId: e.pointerId,
      startX: e.clientX,
      startY: e.clientY,
      lastX: e.clientX,
      lastY: e.clientY,
      lastTs: performance.now(),
      camStartX: targetCamRef.current.x,
      camStartY: targetCamRef.current.y,
      moved: false,
    };
    setIsDragging(true);
    e.currentTarget.setPointerCapture(e.pointerId);
  };

  const handlePointerMove = (e: React.PointerEvent<HTMLCanvasElement>) => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    const sx = e.clientX - rect.left;
    const sy = e.clientY - rect.top;

    if (dragRef.current && dragRef.current.pointerId === e.pointerId) {
      const dx = e.clientX - dragRef.current.startX;
      const dy = e.clientY - dragRef.current.startY;
      if (Math.hypot(dx, dy) > 5) {
        dragRef.current.moved = true;
      }
      const zoom = camRef.current.zoom || 1;
      const next = clampCamera({
        x: dragRef.current.camStartX - dx / zoom,
        y: dragRef.current.camStartY - dy / zoom,
        zoom: targetCamRef.current.zoom,
      });
      targetCamRef.current = next;
      camRef.current.x = next.x;
      camRef.current.y = next.y;

      const now = performance.now();
      const dt = Math.max(8, now - dragRef.current.lastTs) / 1000;
      velRef.current = {
        vx: (e.clientX - dragRef.current.lastX) / (dt * zoom),
        vy: (e.clientY - dragRef.current.lastY) / (dt * zoom),
      };
      dragRef.current.lastX = e.clientX;
      dragRef.current.lastY = e.clientY;
      dragRef.current.lastTs = now;
      return;
    }

    const hit = hitTestNode(sx, sy, layout, camRef.current, sizeRef.current.w, sizeRef.current.h);
    setHoveredId(hit ? hit.node.id : null);
  };

  const handlePointerUp = (e: React.PointerEvent<HTMLCanvasElement>) => {
    const drag = dragRef.current;
    dragRef.current = null;
    setIsDragging(false);
    if (!drag || drag.moved) return;

    const canvas = canvasRef.current;
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    const hit = hitTestNode(
      e.clientX - rect.left,
      e.clientY - rect.top,
      layout,
      camRef.current,
      sizeRef.current.w,
      sizeRef.current.h
    );
    if (hit) {
      setSelectedId(hit.node.id);
      setPreviewRefundId(null);
      playSfx("UI_CLICK");
    } else {
      setSelectedId(null);
      setPreviewRefundId(null);
    }
  };

  const handleDoubleClick = (e: React.MouseEvent<HTMLCanvasElement>) => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    const hit = hitTestNode(
      e.clientX - rect.left,
      e.clientY - rect.top,
      layout,
      camRef.current,
      sizeRef.current.w,
      sizeRef.current.h
    );
    if (!hit) return;
    setSelectedId(hit.node.id);
    if (!busy && isNodeAllocatableNow(hit.node, allocatedSet, unspentPoints)) {
      playSfx("UI_CONFIRM");
      onAllocate(hit.node.id);
    }
  };

  const handleContextMenu = (e: React.MouseEvent<HTMLCanvasElement>) => {
    e.preventDefault();
    const canvas = canvasRef.current;
    if (!canvas) return;
    const rect = canvas.getBoundingClientRect();
    const hit = hitTestNode(
      e.clientX - rect.left,
      e.clientY - rect.top,
      layout,
      camRef.current,
      sizeRef.current.w,
      sizeRef.current.h
    );
    if (hit && allocatedSet.has(hit.node.id)) {
      setSelectedId(hit.node.id);
      setPreviewRefundId((prev) => (prev === hit.node.id ? null : hit.node.id));
      playSfx("UI_CLICK");
    }
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLCanvasElement>) => {
    if (e.key === "+" || e.key === "=") {
      e.preventDefault();
      zoomBy(0.18);
    } else if (e.key === "-") {
      e.preventDefault();
      zoomBy(-0.18);
    } else if (e.key === "0") {
      e.preventDefault();
      fitView(false);
    } else if (e.key === "ArrowLeft") {
      e.preventDefault();
      targetCamRef.current = clampCamera({ ...targetCamRef.current, x: targetCamRef.current.x - 60 });
    } else if (e.key === "ArrowRight") {
      e.preventDefault();
      targetCamRef.current = clampCamera({ ...targetCamRef.current, x: targetCamRef.current.x + 60 });
    } else if (e.key === "ArrowUp") {
      e.preventDefault();
      targetCamRef.current = clampCamera({ ...targetCamRef.current, y: targetCamRef.current.y - 60 });
    } else if (e.key === "ArrowDown") {
      e.preventDefault();
      targetCamRef.current = clampCamera({ ...targetCamRef.current, y: targetCamRef.current.y + 60 });
    } else if (e.key === "Enter" && selectedId && !busy) {
      const ln = layout.nodeById.get(selectedId);
      if (ln && isNodeAllocatableNow(ln.node, allocatedSet, unspentPoints)) {
        e.preventDefault();
        playSfx("UI_CONFIRM");
        onAllocate(selectedId);
      }
    }
  };

  const selectedLayout = selectedId ? layout.nodeById.get(selectedId) ?? null : null;
  const selectedNode = selectedLayout?.node ?? null;
  const selectedBlockReason = selectedNode ? getAllocBlockReason(selectedNode) : null;
  const selectedIsAllocated = selectedNode ? allocatedSet.has(selectedNode.id) : false;

  const hoveredLayout = hoveredId ? layout.nodeById.get(hoveredId) ?? null : null;
  const hoveredTooltipStyle = useMemo(() => {
    if (!hoveredLayout || isDragging) return null;
    const { w, h } = sizeRef.current;
    const { sx, sy } = worldToScreen(hoveredLayout.x, hoveredLayout.y, camRef.current, w, h);
    const tipW = 248;
    const tipH = 128;
    const offset = hoveredLayout.radius * camRef.current.zoom + 16;
    const left = sx + offset + tipW > w - 8 ? Math.max(8, sx - offset - tipW) : Math.max(8, sx + offset);
    const top = Math.max(8, Math.min(h - tipH - 8, sy - tipH * 0.45));
    return { left, top };
  }, [hoveredLayout, isDragging]);

  const hoveredStatus = hoveredLayout
    ? getNodeStatus(hoveredLayout.node, allocatedSet, unspentPoints)
    : null;

  const keystoneStats = useMemo(() => {
    const keystones = nodes.filter((n) => n.isKeystone);
    const alloc = keystones.filter((n) => allocatedSet.has(n.id)).length;
    return { alloc, total: keystones.length };
  }, [allocatedSet, nodes]);

  const budgetTooltip = useMemo(() => {
    const total = totalPointsEarned ?? allocatedIds.length + unspentPoints;
    const lvPts = characterLevel ? Math.min(40, Math.max(1, Math.ceil(characterLevel / 2))) : null;
    const bonusPts = lvPts !== null ? Math.max(0, total - lvPts) : null;
    if (lvPts !== null && bonusPts !== null) {
      return `${t(lang, "passiveBudgetBreakdown")}: Lv.${characterLevel} (${lvPts}/40) + ${t(lang, "bonusPointsLabel")} (${bonusPts}/20) = ${total}/60`;
    }
    return `${t(lang, "passiveBudgetBreakdown")}: ${total}/60`;
  }, [allocatedIds.length, characterLevel, lang, totalPointsEarned, unspentPoints]);

  return (
    <section className="tree-section">
      {/* ── Top Control Header ── */}
      <div className="char-tree-header">
        <div className="char-tree-meta">
          <span className="badge tabular">
            {t(lang, "allocatedCount")}: {allocatedIds.length}/{nodes.length}
          </span>
          <span className="badge tabular">
            {t(lang, "keystonesCount")}: {keystoneStats.alloc}/{keystoneStats.total}
          </span>
          <span
            className={`char-status-pill ${unspentPoints > 0 ? "ok" : ""}`}
            title={budgetTooltip}
          >
            {t(lang, "unspentPassiveShort")}: {unspentPoints}/{totalPointsEarned ?? allocatedIds.length + unspentPoints}
          </span>
          {onUndo && (
            <button
              className="btn btn-sm"
              type="button"
              disabled={busy || allocatedIds.length === 0}
              onClick={() => {
                playSfx("UI_CANCEL");
                onUndo();
              }}
              title={t(lang, "undoLast")}
            >
              <Undo2 size={12} aria-hidden="true" />
              {t(lang, "undoLast")}
            </button>
          )}
        </div>

        <div className="char-tree-controls">
          <button
            className="btn btn-icon btn-sm"
            type="button"
            aria-label={t(lang, "zoomOut")}
            onClick={() => zoomBy(-0.18)}
          >
            <Minus size={12} aria-hidden="true" />
          </button>
          <span className="char-tree-zoom-label">{zoomPct}%</span>
          <button
            className="btn btn-icon btn-sm"
            type="button"
            aria-label={t(lang, "zoomIn")}
            onClick={() => zoomBy(0.18)}
          >
            <Plus size={12} aria-hidden="true" />
          </button>
          <button
            className="btn btn-sm"
            type="button"
            aria-label={t(lang, "fitView")}
            onClick={() => {
              playSfx("UI_CLICK");
              fitView(false);
            }}
          >
            <RotateCcw size={12} aria-hidden="true" />
            {t(lang, "fitView")}
          </button>
        </div>
      </div>

      {/* ── Branch Focus Pills + Search ── */}
      <div className="passive-toolbar-row">
        <div className="passive-branch-pills" role="group" aria-label={t(lang, "passives")}>
          <button
            type="button"
            className={`filter-pill passive-branch-pill ${branchFilter === "ALL" ? "active" : ""}`}
            onClick={() => focusBranch("ALL")}
          >
            <span>{t(lang, "branchAll")}</span>
            <span className="char-fishbone-rank-badge">
              {allocatedIds.length}/{nodes.length}
            </span>
          </button>
          {branchList.map((branch) => {
            const c = branchCounts[branch] ?? { alloc: 0, total: 0 };
            return (
              <button
                key={branch}
                type="button"
                className={`filter-pill passive-branch-pill branch-${branch.toLowerCase()} ${branchFilter === branch ? "active" : ""}`}
                onClick={() => focusBranch(branch)}
              >
                <span className="passive-branch-dot" aria-hidden="true" />
                <span>{branchLabel(branch)}</span>
                <span className="char-fishbone-rank-badge">
                  {c.alloc}/{c.total}
                </span>
              </button>
            );
          })}
        </div>

        <div className="passive-search-wrap">
          <Search size={13} className="passive-search-icon" aria-hidden="true" />
          <input
            type="text"
            className="input passive-search-input"
            value={searchQuery}
            placeholder={t(lang, "searchPassives")}
            aria-label={t(lang, "searchPassives")}
            onChange={(e) => setSearchQuery(e.target.value)}
            onKeyDown={(e) => {
              if (e.key === "Escape" && searchQuery) {
                e.stopPropagation();
                setSearchQuery("");
              }
            }}
          />
          {searchQuery && (
            <button
              type="button"
              className="passive-search-clear"
              aria-label={t(lang, "clearSlots")}
              onClick={() => setSearchQuery("")}
            >
              <X size={12} aria-hidden="true" />
            </button>
          )}
        </div>
      </div>

      {/* ── Legend ── */}
      <div className="char-tree-legend">
        <span className="char-legend-item">
          <span className="char-legend-dot allocated" aria-hidden="true" />
          {t(lang, "legendAllocated")}
        </span>
        <span className="char-legend-item">
          <span className="char-legend-dot available" aria-hidden="true" />
          {t(lang, "legendAvailable")}
        </span>
        <span className="char-legend-item">
          <span className="char-legend-dot notable" aria-hidden="true" />
          {t(lang, "tierNotable")}
        </span>
        <span className="char-legend-item">
          <span className="char-legend-dot keystone" aria-hidden="true" />
          {t(lang, "legendKeystone")}
        </span>
        <span className="char-legend-item">
          <span className="char-legend-dot exclusive" aria-hidden="true" />
          {t(lang, "legendExclusive")}
        </span>
        <span className="passive-canvas-hint">{t(lang, "passiveCanvasHint")}</span>
      </div>

      {/* ── Interactive High-DPI Astrolabe Canvas ── */}
      <div ref={stageRef} className="passive-canvas-stage">
        <canvas
          ref={canvasRef}
          className={`passive-tree-canvas${isDragging ? " dragging" : ""}${hoveredId ? " hovering-node" : ""}`}
          tabIndex={0}
          role="application"
          aria-label={t(lang, "passives")}
          onPointerDown={handlePointerDown}
          onPointerMove={handlePointerMove}
          onPointerUp={handlePointerUp}
          onPointerCancel={handlePointerUp}
          onPointerLeave={() => {
            if (!dragRef.current) setHoveredId(null);
          }}
          onDoubleClick={handleDoubleClick}
          onContextMenu={handleContextMenu}
          onKeyDown={handleKeyDown}
        />

        {hoveredLayout && hoveredTooltipStyle && hoveredStatus && (
          <div
            className={`passive-canvas-tooltip tier-${hoveredLayout.tier}`}
            style={{ left: hoveredTooltipStyle.left, top: hoveredTooltipStyle.top }}
            aria-hidden="true"
          >
            <div className="passive-tip-head">
              <strong className="passive-tip-title">{getPassiveNodeName(hoveredLayout.node, lang)}</strong>
              <span className={`char-status-pill ${hoveredLayout.tier === "keystone" ? "keystone" : ""}`}>
                {tierLabel(hoveredLayout.tier)}
              </span>
            </div>
            <div className="passive-tip-desc">{getPassiveNodeDescription(hoveredLayout.node, lang)}</div>
            <div className="passive-tip-foot">
              <span className="badge">{branchLabel(hoveredLayout.node.branch)}</span>
              {hoveredStatus === "allocated" ? (
                <span className="char-status-pill ok">{t(lang, "allocated")}</span>
              ) : hoveredStatus === "available" ? (
                <span className="char-status-pill ok">{t(lang, "doubleClickAllocate")}</span>
              ) : hoveredStatus === "exclusiveLocked" ? (
                <span className="char-status-pill warn">{t(lang, "exclusiveBlocked")}</span>
              ) : (
                <span className="char-status-pill">
                  {t(lang, "pathCost")}: {prereqChain.nodeIds.size}
                </span>
              )}
            </div>
          </div>
        )}
      </div>

      {/* ── Bottom Node Inspector ── */}
      <div className="char-tree-inspector">
        {selectedNode && selectedLayout ? (
          <>
            <div className="drawer-section-head">
              <div className="inline-icon-row wrap">
                <strong>{getPassiveNodeName(selectedNode, lang)}</strong>
                <span className={`char-status-pill ${selectedLayout.tier === "keystone" ? "keystone" : ""}`}>
                  {selectedLayout.tier === "keystone" && <Sparkles size={11} aria-hidden="true" />}
                  {tierLabel(selectedLayout.tier)}
                </span>
              </div>
              <span className="badge">{branchLabel(selectedNode.branch)}</span>
            </div>

            <div className="muted small-label">{getPassiveNodeDescription(selectedNode, lang)}</div>

            <div className="drawer-section-head">
              <div className="inline-icon-row wrap">
                {selectedIsAllocated ? (
                  <span className="char-status-pill ok">{t(lang, "allocated")}</span>
                ) : selectedBlockReason ? (
                  <span className="char-status-pill warn">{selectedBlockReason}</span>
                ) : (
                  <span className="char-status-pill ok">{t(lang, "legendAvailable")}</span>
                )}
                {!selectedIsAllocated && prereqChain.nodeIds.size > 1 && !prereqChain.blocked && (
                  <span className="char-status-pill">
                    {t(lang, "pathCost")}: {prereqChain.nodeIds.size}
                  </span>
                )}
                {selectedIsAllocated && selectedRefundCascade.size > 1 && (
                  <span className="char-status-pill warn">
                    {t(lang, "refundCascadeNote")}: {selectedRefundCascade.size}
                  </span>
                )}
              </div>

              <div className="inline-icon-row">
                {selectedIsAllocated && onRefund && (
                  <button
                    className="btn btn-danger btn-sm"
                    type="button"
                    disabled={busy}
                    onMouseEnter={() => setPreviewRefundId(selectedNode.id)}
                    onMouseLeave={() => setPreviewRefundId(null)}
                    onFocus={() => setPreviewRefundId(selectedNode.id)}
                    onBlur={() => setPreviewRefundId(null)}
                    onClick={() => {
                      playSfx("UI_CANCEL");
                      setPreviewRefundId(null);
                      onRefund(selectedNode.id);
                    }}
                  >
                    {selectedRefundCascade.size > 1
                      ? `${t(lang, "refund")} (${selectedRefundCascade.size})`
                      : t(lang, "refund")}
                  </button>
                )}
                <button
                  className="btn btn-primary btn-sm"
                  type="button"
                  disabled={busy || selectedBlockReason !== null}
                  title={selectedBlockReason ?? t(lang, "allocate")}
                  onClick={() => {
                    playSfx("UI_CONFIRM");
                    onAllocate(selectedNode.id);
                  }}
                >
                  {selectedIsAllocated ? t(lang, "allocated") : t(lang, "allocate")}
                </button>
              </div>
            </div>
          </>
        ) : (
          <span className="muted small-label">{t(lang, "selectNodeHint")}</span>
        )}
      </div>
    </section>
  );
}
