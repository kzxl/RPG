import { describe, expect, it } from "vitest";
import { predictPlayerPosition } from "../game/render/isoMath";

describe("predictPlayerPosition", () => {
  const pos = { x: 10, y: 10 };

  it("stays on the server position without a move target", () => {
    expect(predictPlayerPosition(pos, null, 4, 0.1)).toEqual(pos);
  });

  it("leads toward the move target at the server speed, capped", () => {
    const p = predictPlayerPosition(pos, { x: 20, y: 10 }, 4, 0.05);
    expect(p.x).toBeCloseTo(10.2);
    expect(p.y).toBeCloseTo(10);
    expect(predictPlayerPosition(pos, { x: 20, y: 10 }, 4, 5).x).toBeCloseTo(10.6);
  });

  it("never overshoots the move target", () => {
    expect(predictPlayerPosition(pos, { x: 10.1, y: 10 }, 4, 0.1)).toEqual({ x: 10.1, y: 10 });
  });

  it("has the same lead length for straight and diagonal headings", () => {
    const straight = predictPlayerPosition(pos, { x: 20, y: 10 }, 4, 0.1);
    const diagonal = predictPlayerPosition(pos, { x: 20, y: 20 }, 4, 0.1);
    const len = (p: { x: number; y: number }) => Math.hypot(p.x - pos.x, p.y - pos.y);
    expect(len(diagonal)).toBeCloseTo(len(straight));
  });

  it("never leads backward when the heading reverses", () => {
    const p = predictPlayerPosition(pos, { x: 0, y: 10 }, 4, 0.1);
    expect(p.x).toBeLessThan(pos.x);
    expect(p.y).toBeCloseTo(pos.y);
  });
});
