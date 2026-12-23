import { useEffect, useRef, useState } from "react";
import type { GameHubClient } from "../api/gameHub";
import type { MapTerrainSnapshot, NpcDto, WorldTickSnapshot } from "../api/types";
import { updateGameAudio } from "../game/gameAudio";
import type { GameSettings } from "../game/gameSettings";
import { EMPTY_PERF_SNAPSHOT, PerfTelemetryCollector, renderPerfGraph, type PerfSnapshot } from "../game/perfTelemetry";
import { renderArena, type RenderState } from "../game/isoRenderer";
import { evaluateGroundLoot } from "../game/lootFilter";
import { renderMinimap } from "../game/minimapRenderer";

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
    const collector = new PerfTelemetryCollector();

    const frame = (now: number) => {
      if (pausedRef?.current) {
        lastTime = now;
        lastFrameDrawn = now;
        rafId = requestAnimationFrame(frame);
        return;
      }

      const cfg = settingsRef.current;
      if (cfg.fpsCap > 0 && now - lastFrameDrawn < 1000 / cfg.fpsCap - 1) {
        rafId = requestAnimationFrame(frame);
        return;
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
        const dpr = cfg.dprScale === "0.75"
          ? 0.75
          : cfg.dprScale === "1.0"
            ? 1
            : Math.min(2, window.devicePixelRatio || 1);
        const w = canvas.clientWidth;
        const h = canvas.clientHeight;
        if (canvas.width !== Math.floor(w * dpr) || canvas.height !== Math.floor(h * dpr)) {
          canvas.width = Math.floor(w * dpr);
          canvas.height = Math.floor(h * dpr);
        }
        const ctx = canvas.getContext("2d");
        if (ctx) {
          ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
          renderArena(
            ctx,
            w,
            h,
            dt,
            elapsed,
            terrainRef.current,
            tickRef.current,
            renderStateRef.current,
            cfg,
            npcsRef.current,
            npcMarkersRef.current
          );
        }
      }

      const mini = minimapRef.current;
      if (mini) {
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

      if (cfg.perfOverlayMode === "graph" && perfCanvasRef.current) {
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
    return () => cancelAnimationFrame(rafId);
  }, [canvasRef, minimapRef, perfCanvasRef, hubRef, terrainRef, tickRef, renderStateRef, settingsRef, npcsRef, npcMarkersRef, pausedRef]);

  return { fps, pingMs, perf };
}
