import { renderToStaticMarkup } from "react-dom/server";
import { describe, expect, it, vi } from "vitest";
import type { NpcDto, TrackedQuestSummaryDto } from "../api/types";
import {
  consumeBuildRefreshTrigger,
  getTrackedQuestRefreshKey,
  type BuildRefreshCursor,
} from "../components/GameView";
import { TownNpcBar } from "../components/hud/TownNpcBar";
import gameViewSrc from "../components/GameView.tsx?raw";

const ODVAR_STENN: NpcDto = {
  id: "NPC_ODVAR",
  name: "Reeve Odvar Stenn",
  title: "Town Reeve",
  faction: "Hearthfall",
  areaId: "AR04",
  role: "Quest",
  worldX: 4,
  worldY: 4,
  spriteId: "NPC_ODVAR",
  lines: [],
};

describe("NPC quest marker refresh on area and tracked quest changes", () => {
  it("refreshes build markers on area change or tracked quest id/status/completion change, and skips unchanged or count-only ticks", () => {
    const prologueActive: TrackedQuestSummaryDto = {
      questId: "QST_PROLOGUE",
      title: "Into the Ash",
      status: "Active",
      objectiveSummary: "Slay Ash Hounds (0/5)",
      objectiveCurrentCount: 0,
      objectiveRequiredCount: 5,
      isReadyToTurnIn: false,
    };

    const cursor: BuildRefreshCursor = {
      areaId: "AR01",
      trackedQuestKey: getTrackedQuestRefreshKey(prologueActive),
    };
    let markers: Record<string, string> = {};
    const refreshBuild = vi.fn(() => {
      markers = { NPC_ODVAR: "?" };
    });

    const step = (areaId: string, quest: TrackedQuestSummaryDto | null) => {
      if (consumeBuildRefreshTrigger(cursor, areaId, getTrackedQuestRefreshKey(quest))) {
        refreshBuild();
      }
    };

    // Unchanged tick: must not refresh.
    step("AR01", { ...prologueActive });
    expect(refreshBuild).toHaveBeenCalledTimes(0);

    // Count-only objective progress in same area/status: must not refresh.
    step("AR01", {
      ...prologueActive,
      objectiveCurrentCount: 3,
      objectiveSummary: "Slay Ash Hounds (3/5)",
    });
    expect(refreshBuild).toHaveBeenCalledTimes(0);

    // Before arriving in Hearthfall, Stenn has no "?" marker.
    const beforeHtml = renderToStaticMarkup(
      <TownNpcBar
        areaId="AR04"
        isTown
        npcs={[ODVAR_STENN]}
        npcQuestMarkers={markers}
        lang="en"
        onSelectNpc={() => {}}
      />
    );
    expect(beforeHtml).not.toContain("marker-ready");

    // Area changes to Hearthfall (AR04): refreshes build once and shows "?" over Odvar Stenn.
    step("AR04", { ...prologueActive });
    expect(refreshBuild).toHaveBeenCalledTimes(1);

    const afterHtml = renderToStaticMarkup(
      <TownNpcBar
        areaId="AR04"
        isTown
        npcs={[ODVAR_STENN]}
        npcQuestMarkers={markers}
        lang="en"
        onSelectNpc={() => {}}
      />
    );
    expect(afterHtml).toContain("marker-ready");
    expect(afterHtml).toContain(">?<");

    // Repeated unchanged tick in AR04: must not refresh again.
    step("AR04", { ...prologueActive });
    expect(refreshBuild).toHaveBeenCalledTimes(1);

    // Tracked quest becomes ready to turn in on live tick (same area): refreshes once.
    const prologueReady: TrackedQuestSummaryDto = {
      ...prologueActive,
      status: "ReadyToTurnIn",
      isReadyToTurnIn: true,
      objectiveSummary: "Return to Reeve Odvar Stenn",
    };
    step("AR04", prologueReady);
    expect(refreshBuild).toHaveBeenCalledTimes(2);

    // Unchanged ready tick: must not refresh again.
    step("AR04", { ...prologueReady });
    expect(refreshBuild).toHaveBeenCalledTimes(2);

    // Tracked quest id switches to next quest, then clears to null: refreshes once per change.
    step("AR04", {
      questId: "QST_ACT1_01",
      title: "Ashen Borders",
      status: "Active",
      objectiveSummary: "Scout the road",
      isReadyToTurnIn: false,
    });
    expect(refreshBuild).toHaveBeenCalledTimes(3);

    step("AR04", null);
    expect(refreshBuild).toHaveBeenCalledTimes(4);

    step("AR04", null);
    expect(refreshBuild).toHaveBeenCalledTimes(4);

    // GameView wires consumeBuildRefreshTrigger into its existing area effect without depending on build.
    expect(gameViewSrc).toContain(
      "if (consumeBuildRefreshTrigger(buildRefreshCursorRef.current, terrain.areaId, trackedQuestKey))"
    );
    expect(gameViewSrc).toContain("void refreshBuild();");
    expect(gameViewSrc).toContain(
      "}, [catalog, lang, refreshBuild, terrain.areaId, terrain.areaName, terrain.areaNameKey, terrain.effectiveMonsterLevel, tick.monsters, tick.player.level, trackedQuestKey]);"
    );
  });
});
