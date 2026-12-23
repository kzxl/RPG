import { afterEach, describe, expect, it, vi } from "vitest";
import { preloadImages } from "../game/assetLoader";
import { preloadAudio } from "../game/soundEngine";
import loadingScreenSrc from "../components/LoadingScreen.tsx?raw";
import loadingCssSrc from "../styles/loading.css?raw";
import gameLoopSrc from "../hooks/useGameLoop.ts?raw";
import gameHubSessionSrc from "../hooks/useGameHubSession.ts?raw";

class FakeImage {
  static activeCount = 0;
  static maxActive = 0;
  private listeners = new Map<string, Array<() => void>>();
  private _src = "";

  addEventListener(type: string, cb: () => void) {
    const list = this.listeners.get(type) ?? [];
    list.push(cb);
    this.listeners.set(type, list);
  }

  decode(): Promise<void> {
    return Promise.resolve();
  }

  get src() {
    return this._src;
  }

  set src(value: string) {
    this._src = value;
    FakeImage.activeCount++;
    FakeImage.maxActive = Math.max(FakeImage.maxActive, FakeImage.activeCount);
    setTimeout(() => {
      FakeImage.activeCount--;
      for (const cb of this.listeners.get("load") ?? []) cb();
    }, 5);
  }
}

describe("loading screen performance & bounded preloading", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    FakeImage.activeCount = 0;
    FakeImage.maxActive = 0;
  });

  it("deduplicates URLs and bounds concurrent image loads", async () => {
    vi.stubGlobal("Image", FakeImage);
    const urls = [
      "/a.png", "/b.png", "/c.png", "/d.png", "/e.png",
      "/a.png", "/f.png", "/g.png", "/h.png", "/b.png",
    ];
    let doneCount = 0;
    await preloadImages(urls, () => {
      doneCount++;
    }, 2);

    expect(doneCount).toBe(8);
    expect(FakeImage.maxActive).toBeLessThanOrEqual(2);
  });

  it("handles empty image and audio preload lists cleanly", async () => {
    const onImage = vi.fn();
    await preloadImages([], onImage);
    expect(onImage).not.toHaveBeenCalled();

    const progress: Array<[number, number]> = [];
    await preloadAudio([], (loaded, total) => progress.push([loaded, total]));
    expect(progress).toEqual([[0, 0]]);
  });

  it("keeps loading screen compositor-only and pauses background loop/ticks", () => {
    expect(loadingScreenSrc).toContain('decoding="async"');
    expect(loadingScreenSrc).toContain("scaleX(");
    expect(loadingScreenSrc).not.toContain("LOADING_KEYART.png");
    expect(loadingCssSrc).not.toContain("transition: width");
    expect(loadingCssSrc).not.toContain("linear-gradient(");
    expect(loadingCssSrc).not.toContain("radial-gradient(");
    expect(gameLoopSrc).toContain("pausedRef?.current");
    expect(gameHubSessionSrc).toContain("suspendUiTicksRef?.current");
  });
});
