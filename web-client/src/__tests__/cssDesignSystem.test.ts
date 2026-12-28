import { beforeAll, describe, expect, it } from "vitest";

interface NodeFsLike {
  readdirSync: (path: URL) => string[];
  readFileSync: (path: URL, encoding: "utf8") => string;
  statSync: (path: URL) => { isDirectory: () => boolean };
}

const LOCAL_SCOPED_VARS = new Set([
  "--from-origin",
  "--to-origin",
  "--from-scale",
  "--to-scale",
  "--fill",
  "--text-highlight",
]);

function collectDefinedVars(css: string): Set<string> {
  const vars = new Set<string>();
  for (const m of css.matchAll(/(--[a-zA-Z0-9-]+)\s*:/g)) {
    vars.add(m[1]);
  }
  return vars;
}

describe("CSS design system invariants", () => {
  let sheets: Array<{ name: string; content: string }> = [];
  let tokensCss = "";
  let definedTokens = new Set<string>();

  beforeAll(async () => {
    const fsSpec = "node:fs";
    const fs = (await import(/* @vite-ignore */ fsSpec)) as NodeFsLike;
    const stylesDir = new URL("../styles/", import.meta.url);
    const collectCssFiles = (dir: URL, prefix = ""): Array<{ name: string; content: string }> =>
      fs.readdirSync(dir).flatMap((entry) => {
        const path = new URL(entry, dir);
        const name = `${prefix}${entry}`;
        if (fs.statSync(path).isDirectory()) return collectCssFiles(new URL(`${entry}/`, dir), `${name}/`);
        return entry.endsWith(".css")
          ? [{ name, content: fs.readFileSync(path, "utf8") }]
          : [];
      });
    sheets = collectCssFiles(stylesDir).sort((a, b) => a.name.localeCompare(b.name));
    tokensCss = sheets.find((s) => s.name === "tokens.css")?.content ?? "";
    definedTokens = collectDefinedVars(tokensCss);
  });

  it("loads non-empty stylesheets and defines every referenced CSS custom property", () => {
    expect(sheets.length).toBeGreaterThanOrEqual(10);
    expect(tokensCss.length).toBeGreaterThan(500);
    const missing: string[] = [];
    for (const sheet of sheets) {
      expect(sheet.content.length, `${sheet.name} should not be empty`).toBeGreaterThan(0);
      const localDefs = collectDefinedVars(sheet.content);
      for (const m of sheet.content.matchAll(/var\((--[a-zA-Z0-9-]+)/g)) {
        const token = m[1];
        if (!definedTokens.has(token) && !localDefs.has(token) && !LOCAL_SCOPED_VARS.has(token)) {
          missing.push(`${sheet.name}: ${token}`);
        }
      }
    }
    expect(missing).toEqual([]);
  });

  it("contains zero hardcoded hex color literals outside tokens.css", () => {
    const offenders: string[] = [];
    for (const sheet of sheets) {
      if (sheet.name === "tokens.css") continue;
      for (const m of sheet.content.matchAll(/#[0-9a-fA-F]{3,8}\b/g)) {
        offenders.push(`${sheet.name}: ${m[0]}`);
      }
    }
    expect(offenders).toEqual([]);
  });

  it("avoids layout-thrashing width/height CSS transitions", () => {
    const offenders: string[] = [];
    for (const sheet of sheets) {
      if (/transition\s*:[^;]*\b(width|height)\b/.test(sheet.content)) {
        offenders.push(sheet.name);
      }
    }
    expect(offenders).toEqual([]);
  });

  it("keeps CSS barrels lean and partials below the size limit", () => {
    const barrelNames = ["hud.css", "drawers.css", "character-drawer.css"];
    for (const name of barrelNames) {
      const barrel = sheets.find((sheet) => sheet.name === name);
      expect(barrel, `missing ${name}`).toBeDefined();
      expect(new TextEncoder().encode(barrel!.content).length, `${name} should stay under 1000 bytes`).toBeLessThan(1000);
    }
    for (const sheet of sheets.filter((entry) => entry.name.includes("/"))) {
      expect(new TextEncoder().encode(sheet.content).length, `${sheet.name} should stay at or below 22000 bytes`).toBeLessThanOrEqual(22000);
    }
  });

  it("declares the canonical z-index scale in strictly ascending order", () => {
    const orderedKeys = [
      "--z-vignette",
      "--z-hud",
      "--z-hud-elevated",
      "--z-hud-tooltip",
      "--z-window",
      "--z-dialogue",
      "--z-death",
      "--z-confirm",
      "--z-context-menu",
      "--z-tooltip",
      "--z-loading",
      "--z-cutscene",
    ];
    let prev = -Infinity;
    for (const key of orderedKeys) {
      const match = tokensCss.match(new RegExp(`${key}\\s*:\\s*(\\d+)`));
      expect(match, `missing ${key} in tokens.css`).not.toBeNull();
      const val = Number(match![1]);
      expect(val, `${key} (${val}) must be > ${prev}`).toBeGreaterThan(prev);
      prev = val;
    }
  });

  it("keeps skill pips small, dual panels separate, and the HUD above unblurred window dimming", () => {
    const css = (name: string) => sheets.find((sheet) => sheet.name === name)!.content;
    const pip = css("hud/hud-widgets.css").match(/\.skill-slot\s+\.skill-support-pip\s*\{([^}]*)\}/)?.[1] ?? "";
    expect(pip).toMatch(/\bwidth\s*:\s*11px\s*;/);
    expect(pip).toMatch(/\bheight\s*:\s*11px\s*;/);

    for (const sheet of sheets) {
      for (const media of sheet.content.matchAll(/@media[^{]*\bmin-width\b[^{]*\{((?:[^{}]|\{[^{}]*\})*)\}/g)) {
        expect(media[1], sheet.name).not.toMatch(/[^{}]*\.dual-pane\b[^{}]*\{[^{}]*\bwidth\s*:/);
      }
    }
    const character = css("character/character-shell.css");
    expect(character).toMatch(/\.char-drawer-panel\.is-wide:not\(\.dual-pane\)\s*\{/);
    expect(character).not.toMatch(/\.char-drawer-panel\.is-wide\s*\{/);

    const shell = css("drawers/drawers-shell.css");
    const scrim = shell.match(/\.window-scrim\s*\{([^}]*)\}/)?.[1] ?? "";
    const backdrop = shell.match(/\.drawer-backdrop\s*\{([^}]*)\}/)?.[1] ?? "";
    expect(scrim).toMatch(/z-index\s*:\s*calc\(var\(--z-hud\)\s*-\s*1\)\s*;/);
    expect(scrim).toMatch(/background\s*:\s*rgba\(5,\s*4,\s*3,\s*0\.28\)\s*;/);
    expect(backdrop).toMatch(/background\s*:\s*transparent\s*;/);
    expect(backdrop).not.toMatch(/pointer-events\s*:\s*none\b/);
    for (const block of [scrim, backdrop]) {
      expect(block).not.toMatch(/backdrop-filter\s*:/);
    }
  });

  it("prevents Character Drawer tab bar and status strip from collapsing vertically", () => {
    const charCss = sheets
      .filter((s) => s.name === "character-drawer.css" || s.name.startsWith("character/"))
      .map((s) => s.content)
      .join("\n");
    const charTabsBlock = charCss.match(/\.char-tabs\s*\{([^}]*)\}/)?.[1] ?? "";
    const statusStripBlock = charCss.match(/\.char-status-strip\s*\{([^}]*)\}/)?.[1] ?? "";
    expect(charTabsBlock).toMatch(/flex-shrink\s*:\s*0\s*;/);
    expect(statusStripBlock).toMatch(/flex-shrink\s*:\s*0\s*;/);
  });
  it("keeps currency counts visible and reserves measured scaled HUD space for drawers", () => {
    const css = (name: string) => sheets.find(sheet => sheet.name === name)!.content;
    const inventory = css("drawers/drawers-inventory.css");
    expect(inventory).toMatch(/repeat\(auto-fit,\s*minmax\(min\(150px,\s*100%\),\s*1fr\)\)/);
    const row = inventory.match(/\.inv-orb-cell \.inline-icon-row\s*\{([^}]*)\}/)?.[1] ?? "";
    expect(row).toMatch(/min-width:\s*0/);
    const name = inventory.match(/\.inv-orb-cell span\s*\{([^}]*)\}/)?.[1] ?? "";
    expect(name).toMatch(/text-overflow:\s*ellipsis/);
    expect(name).toMatch(/min-width:\s*0/);
    expect(inventory.match(/\.inv-orb-cell strong\s*\{([^}]*)\}/)?.[1]).toMatch(/flex-shrink:\s*0/);
    const shell = css("drawers/drawers-shell.css");
    expect(shell).toMatch(/bottom:\s*var\(--hud-clearance,/);
    expect(shell).toContain("var(--hud-scale, 1)");
    expect(shell).toMatch(/\.game-root \.drawer-panel\s*\{\s*max-height:\s*100%/);
    expect(shell.match(/\.drawer-body\s*\{([^}]*)\}/)?.[1]).toMatch(/min-height:\s*0/);
  });

});
