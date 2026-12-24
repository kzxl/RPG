import { describe, expect, it } from "vitest";
import { planBasicAttack } from "../game/basicAttack";

describe("planBasicAttack", () => {
  const origin = { x: 0, y: 0 };

  it("attacks when the target is in range and the attack is ready", () => {
    expect(planBasicAttack(origin, { x: 2, y: 0 }, 2.5, 0, false)).toBe("attack");
  });

  it("waits out the cooldown while in range", () => {
    expect(planBasicAttack(origin, { x: 2, y: 0 }, 2.5, 0.3, false)).toBe("wait");
  });

  it("chases a target beyond weapon range", () => {
    expect(planBasicAttack(origin, { x: 6, y: 0 }, 2.5, 0, false)).toBe("chase");
  });

  it("holds position instead of chasing when standing still", () => {
    expect(planBasicAttack(origin, { x: 6, y: 0 }, 2.5, 0, true)).toBe("wait");
  });

  it("lets ranged weapons attack from afar", () => {
    expect(planBasicAttack(origin, { x: 9, y: 4 }, 12, 0, false)).toBe("attack");
  });
});
