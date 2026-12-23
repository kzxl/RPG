import { describe, expect, it } from "vitest";
import useDialogA11ySrc from "../hooks/useDialogA11y.ts?raw";
import confirmModalSrc from "../components/hud/ConfirmModal.tsx?raw";
import contextMenuSrc from "../components/ContextMenu.tsx?raw";
import gameViewSrc from "../components/GameView.tsx?raw";

describe("dialog focus stability under live tick rerenders", () => {
  it("keeps callback refs outside effect dependencies in useDialogA11y", () => {
    expect(useDialogA11ySrc).toContain("onCloseRef");
    expect(useDialogA11ySrc).toContain("}, [active, containerRef]);");
    expect(useDialogA11ySrc).toContain("prevFocus?.isConnected");
  });

  it("keeps callback refs outside effect dependencies in ConfirmModal and ContextMenu", () => {
    expect(confirmModalSrc).toContain("onCancelRef");
    expect(confirmModalSrc).toContain("}, [danger]);");
    expect(confirmModalSrc).toContain("prevFocus?.isConnected");

    expect(contextMenuSrc).toContain("onCloseRef");
    expect(contextMenuSrc).toContain("}, [menu]);");
  });

  it("passes memoized close callbacks to drawers in GameView", () => {
    expect(gameViewSrc).toContain("const closeDrawer = useCallback(() => setDrawer(null), []);");
    expect(gameViewSrc).toContain("const closeNpc = useCallback(() => setActiveNpc(null), []);");
    expect(gameViewSrc).toContain("const closeCtxMenu = useCallback(() => setCtxMenu(null), []);");
    expect(gameViewSrc).not.toContain("onClose={() => setDrawer(null)}");
  });
});
