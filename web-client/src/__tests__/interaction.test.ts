import { expect, it } from "vitest";
import {
  INTERACTION_START_GRACE_MS,
  INTERACTION_STOP_CANCEL_MS,
  planInteraction,
  type PendingInteraction,
} from "../game/interaction";
const pending: PendingInteraction = { kind: "interactive", id: "cache", areaId: "AR01", areaSeed: 1, position: { x: 6, y: 2 } };
it("walks before acting, cancels on other orders, death, area changes, and missing targets", () => {
  const revPending: PendingInteraction = { ...pending, orderRevision: 7 };
  const decide = (x: number, alive = true, areaId = "AR01", available = true, areaSeed = 1, rev = 7) =>
    planInteraction(revPending, { x, y: 2 }, alive, areaId, areaSeed, available, rev);
  expect(decide(0)).toBe("walk");
  expect(decide(3)).toBe("act");
  expect(decide(3, true, "AR01", true, 1, 8)).toBe("cancel");
  expect(decide(3, false)).toBe("cancel");
  expect(decide(3, true, "AR02")).toBe("cancel");
  expect(decide(3, true, "AR01", true, 2)).toBe("cancel");
  expect(decide(3, true, "AR01", false)).toBe("cancel");
});
it("uses the server ranges for NPCs, loot and exits", () => {
  for (const [kind, range] of [["npc", 3], ["loot", 3.9], ["portal", 4.2]] as const) {
    const p = { ...pending, kind, position: { x: 0, y: 0 } };
    expect(planInteraction(p, { x: range - 0.01, y: 0 }, true, "AR01", 1, true)).toBe("act");
    expect(planInteraction(p, { x: range + 0.01, y: 0 }, true, "AR01", 1, true)).toBe("walk");
  }
});
it("waits for server round-trip before canceling, then cancels when walk ends out of range", () => {
  const p: PendingInteraction = {
    ...pending,
    orderRevision: 1,
    startedAtMs: 1000,
    lastPosition: { x: 0, y: 2 },
    moveObserved: false,
  };
  // Right after moveTo, moveTarget is still null waiting for server round-trip: must not cancel early.
  expect(planInteraction(p, { x: 0, y: 2 }, true, "AR01", 1, true, 1, null, 1000 + 150)).toBe("walk");
  expect(planInteraction(p, { x: 0, y: 2 }, true, "AR01", 1, true, 1, null, 1000 + INTERACTION_START_GRACE_MS - 10)).toBe("walk");

  // Server acknowledges movement and hero advances, still out of range.
  expect(planInteraction(p, { x: 1, y: 2 }, true, "AR01", 1, true, 1, { x: 6, y: 2 }, 1900)).toBe("walk");
  expect(p.moveObserved).toBe(true);

  // Hero stops out of range (moveTarget becomes null, position unchanged).
  expect(planInteraction(p, { x: 1, y: 2 }, true, "AR01", 1, true, 1, null, 2000)).toBe("walk");
  expect(planInteraction(p, { x: 1, y: 2 }, true, "AR01", 1, true, 1, null, 2000 + INTERACTION_STOP_CANCEL_MS - 10)).toBe("walk");
  expect(planInteraction(p, { x: 1, y: 2 }, true, "AR01", 1, true, 1, null, 2000 + INTERACTION_STOP_CANCEL_MS)).toBe("cancel");
});
it("cancels if move never starts after start grace window", () => {
  const p: PendingInteraction = {
    ...pending,
    orderRevision: 2,
    startedAtMs: 500,
    lastPosition: { x: 0, y: 2 },
    moveObserved: false,
  };
  expect(planInteraction(p, { x: 0, y: 2 }, true, "AR01", 1, true, 2, null, 500 + INTERACTION_START_GRACE_MS - 1)).toBe("walk");
  expect(planInteraction(p, { x: 0, y: 2 }, true, "AR01", 1, true, 2, null, 500 + INTERACTION_START_GRACE_MS)).toBe("cancel");
});
