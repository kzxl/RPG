import { useEffect, useRef, useState } from "react";
import type { GameHubClient } from "../api/gameHub";
import type { MapTerrainSnapshot, NpcDto, WorldTickSnapshot } from "../api/types";
import type { UiLang } from "../i18n/uiText";
import { updateGameAudio } from "../game/gameAudio";
import type { GameSettings } from "../game/gameSettings";
import { EMPTY_PERF_SNAPSHOT, PerfTelemetryCollector, renderPerfGraph, type PerfSnapshot } from "../game/perfTelemetry";
import { type RenderState } from "../game/isoRenderer";
import { WorldRendererController } from "../game/render/worldRenderer";
import { evaluateGroundLoot } from "../game/lootFilter";
import { renderMinimap } from "../game/minimapRenderer";

/** Minimap redraw ceiling (~20 Hz) so 144/240Hz displays do not redraw it every frame. */
const MINIMAP_INTERVAL_MS = 50;
/** Perf graph redraw ceiling (~30 Hz). */
const PERF_GRAPH_INTERVAL_MS = 33;

interface Options {
  canvasRef: React.MutableRefObject<HTMLCanvasElement | null>;
  minimapRef: React.MutableRefObject<HTMLCanvasElement | null>;
  perfCanvasRef: React.MutableRefObject<HTMLCanvasElement | null>;
  hubRef: React.MutableRefObject<GameHubClient | null>;
  terrainRef: React.MutableRefObject<MapTerrainSnapshot>;
  tickRef: React.MutableRefObject<WorldTickSnapshot>;
  renderStateRef: React.MutableRefObject<RenderState>;
  settingsRef: React.MutableRefObject<GameSettings>;
  npcsRef: React.MutableRefObject<NpcDto[]>;
  npcMarkersRef: React.MutableRefObject<Record<string, string> | undefined>;
  langRef?: React.MutableRefObject<UiLang>;
  pausedRef?: React.MutableRefObject<boolean>;
}

export function useGameLoop({
  canvasRef,
  minimapRef,
  perfCanvasRef,
  hubRef,
  terrainRef,
  tickRef,
  renderStateRef,
  settingsRef,
  npcsRef,
  npcMarkersRef,
  langRef,
  pausedRef,
}: Options) {
  const [fps, setFps] = useState(60);
  const [pingMs, setPingMs] = useState(0);
  const [perf, setPerf] = useState<PerfSnapshot>(EMPTY_PERF_SNAPSHOT);
  const lastAutoPickupMsRef = useRef(0);

  useEffect(() => {
    let rafId = 0;
    let lastTime = performance.now();
    let lastFrameDrawn = 0;
    let elapsed = 0;
    let lastServerTick = -1;
    let lastServerTickAt = 0;
    let lastTickGapMs = 0;
    let lastUiUpdateAt = 0;
    let lastMinimapAt = -Infinity;
    let lastMinimapSeed: MapTerrainSnapshot["areaSeed"] | undefined;
    let lastPerfGraphAt = -Infinity;
    let rendererController: WorldRendererController | null = null;
    let attachedCanvas: HTMLCanvasElement | null = null;
    const collector = new PerfTelemetryCollector();

    const frame = (now: number) => {
      if (pausedRef?.current) {
        lastTime = now;
        lastFrameDrawn = now;
        rafId = requestAnimationFrame(frame);
        return;
      }

      const cfg = settingsRef.current;
      if (cfg.fpsCap > 0) {
        // Tight, interval-scaled tolerance so 120/144/165/240 caps pace evenly instead of halving.
        const interval = 1000 / cfg.fpsCap;
        if (now - lastFrameDrawn < interval - Math.min(0.6, interval * 0.12)) {
          rafId = requestAnimationFrame(frame);
          return;
        }
      }
      lastFrameDrawn = now;

      const frameMs = Math.min(250, Math.max(0.1, now - lastTime));
      const dt = Math.min(0.05, Math.max(0.001, (now - lastTime) / 1000));
      lastTime = now;
      elapsed += dt;

      const currentTick = tickRef.current;
      if (currentTick.serverTick !== lastServerTick) {
        if (lastServerTick >= 0) lastTickGapMs = Math.min(250, Math.max(0, now - lastServerTickAt));
        lastServerTick = currentTick.serverTick;
        lastServerTickAt = now;
      }

      updateGameAudio(terrainRef.current, tickRef.current, dt);

      const canvas = canvasRef.current;
      const drawStart = performance.now();
      if (canvas) {
        if (attachedCanvas !== canvas) {
          rendererController?.dispose();
          rendererController = new WorldRendererController(canvas);
          attachedCanvas = canvas;
        }
        const dpr = cfg.dprScale === "0.75"
          ? 0.75
          : cfg.dprScale === "1.0"
            ? 1
            : Math.min(2, window.devicePixelRatio || 1);
        const w = canvas.clientWidth;
        const h = canvas.clientHeight;
        rendererController?.render({
          width: w,
          height: h,
          dpr,
          dt,
          elapsed,
          terrain: terrainRef.current,
          tick: tickRef.current,
          state: renderStateRef.current,
          settings: cfg,
          npcs: npcsRef.current,
          npcQuestMarkers: npcMarkersRef.current,
          lang: langRef?.current ?? "en",
        });
      }

      const mini = minimapRef.current;
      const areaSeed = terrainRef.current.areaSeed;
      if (mini && (areaSeed !== lastMinimapSeed || now - lastMinimapAt >= MINIMAP_INTERVAL_MS)) {
        lastMinimapAt = now;
        lastMinimapSeed = areaSeed;
        const mctx = mini.getContext("2d");
        if (mctx) {
          renderMinimap(mctx, mini.width, mini.height, terrainRef.current, tickRef.current, npcsRef.current, npcMarkersRef.current);
        }
      }

      const renderMs = Math.max(0, performance.now() - drawStart);

      if (cfg.autoPickupFilter !== "off" && hubRef.current && now - lastAutoPickupMsRef.current >= 450) {
        const curTick = tickRef.current;
        const hasNearby = curTick.groundLoot.some((g) => {
          const ev = evaluateGroundLoot(g, cfg.lootFilter, cfg.autoPickupFilter, false);
          if (!ev.autoPickup) return false;
          return Math.hypot(g.position.x - curTick.player.position.x, g.position.y - curTick.player.position.y) <= 3.2;
        });
        if (hasNearby) {
          lastAutoPickupMsRef.current = now;
          hubRef.current.quickInteract(cfg.autoPickupFilter === "rare" ? "Rare" : "Common", cfg.autoPickupFilter);
        }
      }

      const entityCount = tickRef.current.monsters.length + (terrainRef.current.props?.length ?? 0) + (tickRef.current.breakables?.length ?? 0) + npcsRef.current.length + (tickRef.current.otherPlayers?.length ?? 0) + renderStateRef.current.debrisParticles.length;
      const livePing = hubRef.current?.lastPingMs ?? 0;
      collector.push(frameMs, renderMs, livePing, lastTickGapMs, entityCount);

      if (cfg.perfOverlayMode === "graph" && perfCanvasRef.current && now - lastPerfGraphAt >= PERF_GRAPH_INTERVAL_MS) {
        lastPerfGraphAt = now;
        const graphCanvas = perfCanvasRef.current;
        const w = 188;
        const h = 74;
        const dpr = Math.min(2, window.devicePixelRatio || 1);
        if (graphCanvas.width !== Math.floor(w * dpr) || graphCanvas.height !== Math.floor(h * dpr)) {
          graphCanvas.width = Math.floor(w * dpr);
          graphCanvas.height = Math.floor(h * dpr);
        }
        const ctx = graphCanvas.getContext("2d");
        if (ctx) {
          ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
          renderPerfGraph(ctx, w, h, collector);
        }
      }

      if (now - lastUiUpdateAt >= 250) {
        lastUiUpdateAt = now;
        setPingMs((prev) => (prev === livePing ? prev : livePing));
        if (cfg.perfOverlayMode !== "off") {
          const snapshot = collector.getSnapshot();
          setFps(snapshot.fps);
          setPerf(snapshot);
        }
      }

      rafId = requestAnimationFrame(frame);
    };

    rafId = requestAnimationFrame(frame);
    return () => {
      cancelAnimationFrame(rafId);
      rendererController?.dispose();
      rendererController = null;
      attachedCanvas = null;
    };
  }, [canvasRef, minimapRef, perfCanvasRef, hubRef, terrainRef, tickRef, renderStateRef, settingsRef, npcsRef, npcMarkersRef, langRef, pausedRef]);

  return { fps, pingMs, perf };
}
