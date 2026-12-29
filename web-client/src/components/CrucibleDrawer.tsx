import { useRef, useState } from "react";
import { Flame, FlaskConical, Hammer, Lock, Sparkles, Trash2, Unlock, X } from "lucide-react";
import { api } from "../api/client";
import type {
  CatalogCrucibleRecipeDto,
  CatalogResponse,
  CrucibleActionResponse,
  InventoryAndBuildSnapshot,
  MaterialMasteryDto,
} from "../api/types";
import { getImageUrlForAsset } from "../game/assetLoader";
import {
  getComponentDescription,
  getComponentDisplayName,
  getCrucibleOutcomeLabel,
  getGatheringProfessionLabel,
  getMaterialDisplayName,
  getWorldRecipeCategoryLabel,
  getWorldRecipeDisplayName,
} from "../game/displayNames";
import { ELIXIR_UI_META, WORLD_RECIPES } from "../game/worldPillar";
import { useDialogA11y } from "../hooks/useDialogA11y";
import { formatApiError, formatStatusToast, t, type UiLang } from "../i18n/uiText";

interface Props {
  instanceId: string;
  build: InventoryAndBuildSnapshot;
  catalog: CatalogResponse | null;
  dock?: "left" | "right";
  dualMode?: boolean;
  lang?: UiLang;
  onBuildUpdated: (build: InventoryAndBuildSnapshot, toast: string) => void;
  onClose: () => void;
}

const MATERIAL_IDS = [
  { id: "MAT_IRONSHARD", family: "IronShard" },
  { id: "MAT_ASHHIDE", family: "AshHide" },
  { id: "MAT_FALLGLASSDUST", family: "FallglassDust" },
  { id: "MAT_VOIDESSENCE", family: "VoidEssence" },
] as const;

const FAMILY_TO_MATERIAL_ID: Record<string, string> = {
  IronShard: "MAT_IRONSHARD",
  AshHide: "MAT_ASHHIDE",
  FallglassDust: "MAT_FALLGLASSDUST",
  VoidEssence: "MAT_VOIDESSENCE",
};

/** Human-readable fallback for unknown material ids: `MAT_STORM_GLASS` -> `Storm Glass`. */
export function humanizeMaterialId(id: string): string {
  const core = id.replace(/^MAT_/i, "");
  if (!core) return id;
  return core
    .split(/[_\s]+/)
    .filter(Boolean)
    .map((w) => w.charAt(0).toUpperCase() + w.slice(1).toLowerCase())
    .join(" ");
}

function matLabel(id: string, lang: UiLang): string {
  const localized = getMaterialDisplayName(id, lang);
  return localized === id ? humanizeMaterialId(id) : localized;
}

function familyLabel(family: string, lang: UiLang): string {
  const matId = FAMILY_TO_MATERIAL_ID[family];
  if (matId) return matLabel(matId, lang);
  return family.replace(/([a-z])([A-Z])/g, "$1 $2");
}

const KNOWN_MATERIAL_ORDER: readonly string[] = MATERIAL_IDS.map((m) => m.id);
const KNOWN_FAMILY_ORDER: readonly string[] = MATERIAL_IDS.map((m) => m.family);

function orderKnownFirst(ids: Iterable<string>, known: readonly string[]): string[] {
  const unique = [...new Set(ids)];
  return unique.sort((a, b) => {
    const ia = known.indexOf(a);
    const ib = known.indexOf(b);
    if (ia >= 0 || ib >= 0) return (ia < 0 ? Number.MAX_SAFE_INTEGER : ia) - (ib < 0 ? Number.MAX_SAFE_INTEGER : ib);
    return a.localeCompare(b);
  });
}

/**
 * Crucible-usable materials: every material referenced by a catalog recipe plus every `MAT_*` the player
 * holds, canonical families first then alphabetical. Falls back to the four base materials when both are empty.
 */
export function deriveCrucibleMaterials(
  recipes: ReadonlyArray<Pick<CatalogCrucibleRecipeDto, "requiredMaterials">>,
  stash: Readonly<Record<string, number>>
): string[] {
  const ids: string[] = [];
  for (const r of recipes) ids.push(...r.requiredMaterials);
  for (const [id, n] of Object.entries(stash)) if (/^MAT_/i.test(id) && n > 0) ids.push(id);
  return ids.length > 0 ? orderKnownFirst(ids, KNOWN_MATERIAL_ORDER) : [...KNOWN_MATERIAL_ORDER];
}

/** Mastery families to display: canonical four + any family seen in recipes or mastery progress. */
export function deriveMasteryFamilies(
  recipes: ReadonlyArray<Pick<CatalogCrucibleRecipeDto, "primaryFamily">>,
  mastery: ReadonlyArray<Pick<MaterialMasteryDto, "family">>
): string[] {
  return orderKnownFirst([...KNOWN_FAMILY_ORDER, ...recipes.map((r) => r.primaryFamily).filter(Boolean), ...mastery.map((m) => m.family)], KNOWN_FAMILY_ORDER);
}

export interface DiscoveryClue {
  key: string;
  kind: "family" | "count" | "material" | "rank";
  text: string;
}

/**
 * Clue pills for a locked blueprint: always the family tag and material count; the leading material is
 * revealed once the player's mastery in that family meets the recipe's rank requirement.
 */
export function buildDiscoveryClues(
  recipe: Pick<CatalogCrucibleRecipeDto, "blueprintId" | "requiredMaterials" | "primaryFamily" | "requiredMasteryRank">,
  familyRank: number,
  lang: UiLang
): DiscoveryClue[] {
  const vi = lang === "vi";
  const clues: DiscoveryClue[] = [
    { key: "family", kind: "family", text: familyLabel(recipe.primaryFamily || "Unknown", lang) },
    { key: "count", kind: "count", text: vi ? `${recipe.requiredMaterials.length} nguyên liệu` : `${recipe.requiredMaterials.length} materials` },
  ];
  const first = recipe.requiredMaterials[0];
  if (first && familyRank >= recipe.requiredMasteryRank) {
    clues.push({ key: "material", kind: "material", text: vi ? `Có: ${matLabel(first, lang)}` : `Contains: ${matLabel(first, lang)}` });
  } else if (recipe.requiredMasteryRank > 0) {
    clues.push({ key: "rank", kind: "rank", text: vi ? `Cần thông thạo R${recipe.requiredMasteryRank}` : `Mastery R${recipe.requiredMasteryRank} reveals more` });
  }
  return clues;
}

export function CrucibleDrawer({
  instanceId,
  build,
  catalog,
  dock,
  dualMode = false,
  lang = "en",
  onBuildUpdated,
  onClose,
}: Props) {
  const [slots, setSlots] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [outcome, setOutcome] = useState<CrucibleActionResponse | null>(null);
  const panelRef = useRef<HTMLDivElement | null>(null);

  useDialogA11y(panelRef, onClose, !dualMode);

  const stash = build.componentStash ?? {};
  const mastery = build.materialMastery ?? [];
  const unlocked = new Set(build.unlockedBlueprintIds ?? []);
  const recipes = catalog?.crucibleRecipes ?? [];
  const materialIds = deriveCrucibleMaterials(recipes, stash);
  const masteryFamilies = deriveMasteryFamilies(recipes, mastery);
  const familyStash = (family: string): number => {
    const known = MATERIAL_IDS.find((m) => m.family === family);
    if (known) return stash[known.id] ?? 0;
    const guess = `MAT_${family.toUpperCase()}`;
    return stash[guess] ?? 0;
  };

  const slotCounts = slots.reduce<Record<string, number>>((acc, id) => {
    acc[id] = (acc[id] ?? 0) + 1;
    return acc;
  }, {});

  function addMaterial(matId: string) {
    if (slots.length >= 4) return;
    const avail = (stash[matId] ?? 0) - (slotCounts[matId] ?? 0);
    if (avail <= 0) return;
    setSlots((prev) => [...prev, matId]);
  }

  function removeSlotAt(index: number) {
    setSlots((prev) => prev.filter((_, i) => i !== index));
  }

  async function runExperiment() {
    if (slots.length === 0 || busy) return;
    setBusy(true);
    setError(null);
    setOutcome(null);
    try {
      const res = await api.experimentCrucible(instanceId, slots);
      setOutcome(res);
      setSlots([]);
      onBuildUpdated(res.build, formatStatusToast(lang, res.messageStructured, res.message));
    } catch (err) {
      setError(formatApiError(lang, err, "crucibleFailed"));
    } finally {
      setBusy(false);
    }
  }

  async function craftRecipe(blueprintId: string) {
    if (busy) return;
    setBusy(true);
    setError(null);
    try {
      const res = await api.craftCrucibleBlueprint(instanceId, blueprintId);
      onBuildUpdated(res.build, formatStatusToast(lang, res.messageStructured, res.message));
    } catch (err) {
      setError(formatApiError(lang, err, "crucibleFailed"));
    } finally {
      setBusy(false);
    }
  }

  function getFamilyRank(family: string): number {
    return mastery.find((m) => m.family === family)?.rank ?? 0;
  }

  return (
    <div className={`drawer-backdrop${dock ? ` dock-${dock}` : ""}`} onClick={onClose}>
      <div
        ref={panelRef}
        className={`drawer-panel crucible-drawer-panel${dualMode ? " dual-pane" : ""}`}
        role="dialog"
        aria-modal="true"
        aria-label={t(lang, "crucibleTitle")}
        onClick={(e) => e.stopPropagation()}
      >
        <div className="drawer-header">
          <h2 className="inline-icon-row">
            <Flame size={16} />
            {t(lang, "crucibleTitle")}
          </h2>
          <button type="button" className="btn btn-icon" onClick={onClose} aria-label={t(lang, "close")}>
            <X size={16} />
          </button>
        </div>

        <div className="drawer-body">
          <p className="muted small-label no-margin">{t(lang, "crucibleHint")}</p>

          {error && <div className="error-banner" role="alert">{error}</div>}

          <section className="satchel-section">
            <div className="field-label no-margin">{t(lang, "materialMastery")}</div>
            <div className="crucible-mastery-grid">
              {masteryFamilies.map((family) => {
                const entry = mastery.find((m) => m.family === family);
                const rank = entry?.rank ?? 0;
                const xp = entry?.xp ?? 0;
                const yieldPct = Math.round(((entry?.yieldMultiplier ?? 1) - 1) * 100);
                const rankProgress = rank >= 5 ? 1 : (xp % 100) / 100;
                const count = familyStash(family);
                return (
                  <div key={family} className="crucible-mastery-card">
                    <div className="drawer-section-head">
                      <strong className="small-label">{familyLabel(family, lang)}</strong>
                      <span className="badge tabular">R{rank}/5</span>
                    </div>
                    <div className="vital-track">
                      <div className="vital-fill xp" style={{ transform: `scaleX(${rankProgress})` }} />
                    </div>
                    <div className="drawer-section-head tiny-label muted tabular">
                      <span>x{count} {t(lang, "inStash")}</span>
                      <span>+{yieldPct}% {t(lang, "yieldLabel")}</span>
                    </div>
                  </div>
                );
              })}
            </div>
          </section>

          <section className="satchel-section crucible-basin-card">
            <div className="drawer-section-head">
              <span className="field-label no-margin inline-icon-row">
                <FlaskConical size={14} />
                {t(lang, "experimentBasin")} ({slots.length}/4)
              </span>
              {slots.length > 0 && (
                <button type="button" className="btn btn-sm" onClick={() => setSlots([])}>
                  <Trash2 size={13} /> {t(lang, "clearSlots")}
                </button>
              )}
            </div>

            <div className="crucible-slots-row">
              {[0, 1, 2, 3].map((idx) => {
                const matId = slots[idx];
                return (
                  <button
                    key={idx}
                    type="button"
                    className={`crucible-slot-btn ${matId ? "filled" : ""}`}
                    onClick={() => matId && removeSlotAt(idx)}
                    disabled={!matId || busy}
                    title={matId ? matLabel(matId, lang) : t(lang, "emptySlot")}
                  >
                    {matId ? (
                      <>
                        <span className="small-label">{matLabel(matId, lang)}</span>
                        <span className="tiny-label muted">×</span>
                      </>
                    ) : (
                      <span className="tiny-label muted">{t(lang, "emptySlot")}</span>
                    )}
                  </button>
                );
              })}
            </div>

            <div className="crucible-picker-row">
              {materialIds.map((id) => {
                const remain = (stash[id] ?? 0) - (slotCounts[id] ?? 0);
                return (
                  <button
                    key={id}
                    type="button"
                    className="btn btn-sm"
                    disabled={busy || slots.length >= 4 || remain <= 0}
                    onClick={() => addMaterial(id)}
                  >
                    <span>+ {matLabel(id, lang)}</span>
                    <span className="badge tabular">{remain}</span>
                  </button>
                );
              })}
            </div>

            <button
              type="button"
              className="btn btn-primary"
              disabled={busy || slots.length === 0}
              onClick={() => void runExperiment()}
            >
              <Sparkles size={14} />
              {t(lang, "experimentAction")}
            </button>

            {outcome && (
              <div className={`crucible-outcome-box outcome-${outcome.outcome.toLowerCase()}`}>
                <strong className="small-label">{getCrucibleOutcomeLabel(outcome.outcome, lang)}</strong>
                <span className="small-label">{formatStatusToast(lang, outcome.messageStructured, outcome.message)}</span>
                {outcome.matchedMaterials > 0 && (
                  <span className="tiny-label tabular muted">
                    {t(lang, "matchedLabel")}: {outcome.matchedMaterials}
                  </span>
                )}
              </div>
            )}
          </section>

          <section className="satchel-section">
            <div className="field-label no-margin">
              {t(lang, "blueprintsLabel")} ({unlocked.size}/{recipes.length})
            </div>
            <div className="crucible-recipe-grid">
              {recipes.map((recipe) => {
                const isUnlocked = unlocked.has(recipe.blueprintId);
                const compName = getComponentDisplayName(recipe.resultComponentId, catalog, lang);
                const compDesc = getComponentDescription(recipe.resultComponentId, catalog, lang);
                const reqMap = recipe.requiredMaterials.reduce<Record<string, number>>((acc, id) => {
                  acc[id] = (acc[id] ?? 0) + 1;
                  return acc;
                }, {});
                const canAfford = Object.entries(reqMap).every(([id, need]) => (stash[id] ?? 0) >= need);
                const rankOk = getFamilyRank(recipe.primaryFamily) >= recipe.requiredMasteryRank;

                return (
                  <div key={recipe.blueprintId} className={`node-card crucible-recipe-card ${isUnlocked ? "unlocked" : "locked"}`}>
                    <div className="drawer-section-head">
                      <div className="inline-icon-row">
                        <img
                          className="item-icon"
                          src={getImageUrlForAsset("component", recipe.resultComponentId)}
                          alt={compName}
                        />
                        <div>
                          <div className="slot-item-name" title={isUnlocked ? compName : undefined}>
                            {isUnlocked ? compName : t(lang, "lockedBlueprint")}
                          </div>
                          <div className="tiny-label muted tabular">
                            {t(lang, "rankReq")} R{recipe.requiredMasteryRank}
                          </div>
                        </div>
                      </div>
                      {isUnlocked ? <Unlock size={14} className="quest-obj-done" /> : <Lock size={14} className="muted" />}
                    </div>

                    {isUnlocked ? (
                      <>
                        {compDesc && <div className="tiny-label muted">{compDesc}</div>}
                        <div className="crucible-req-row">
                          {Object.entries(reqMap).map(([id, need]) => {
                            const have = stash[id] ?? 0;
                            return (
                              <span key={id} className={`badge tabular ${have >= need ? "" : "badge-warn"}`}>
                                {matLabel(id, lang)} {have}/{need}
                              </span>
                            );
                          })}
                        </div>
                        <div className="crucible-preview-strip">
                          <strong>{t(lang, "forgePreview")}</strong>
                          {Object.entries(reqMap).map(([id, need]) => <span key={id} className="badge tabular">{t(lang, "forgeCost")}: {matLabel(id, lang)} {need} · {t(lang, "forgeOwned")}: {stash[id] ?? 0}</span>)}
                          <span className="tiny-label">{t(lang, "forgeTarget")}: {compName}</span>
                          <span className="tiny-label">{t(lang, "forgeOutcome")}: {compName}</span>
                          {!canAfford && <span className="danger-text">{t(lang, "forgeInsufficient")}</span>}
                          {!rankOk && <span className="danger-text">{t(lang, "forgeMasteryRequired")}</span>}
                        </div>
                        <button
                          type="button"
                          className="btn btn-primary btn-sm"
                          disabled={busy || !canAfford || !rankOk}
                          onClick={() => void craftRecipe(recipe.blueprintId)}
                        >
                          <Hammer size={13} />
                          {t(lang, "craftAction")}
                        </button>
                      </>
                    ) : (
                      <>
                        <div className="crucible-req-row" aria-label={lang === "vi" ? "Manh mối khám phá" : "Discovery clues"}>
                          {buildDiscoveryClues(recipe, getFamilyRank(recipe.primaryFamily), lang).map((clue) => (
                            <span key={clue.key} className={`badge crucible-clue-pill clue-${clue.kind}`}>
                              {clue.text}
                            </span>
                          ))}
                        </div>
                        <div className="tiny-label muted">{t(lang, "discoverHint")}</div>
                      </>
                    )}
                  </div>
                );
              })}
            </div>
          </section>

          <section className="satchel-section">
            <div className="drawer-section-head">
              <div className="field-label no-margin inline-icon-row">
                <FlaskConical size={14} />
                {t(lang, "smeltingAlchemyTitle")}
              </div>
              <span className="badge tabular">
                {t(lang, "vigorLabel")}: {build.vigor ?? 200}/{build.maxVigor ?? 200}
              </span>
            </div>

            <div className="crucible-req-row">
              {Object.entries(build.gatheringMastery ?? { Mining: 0, Herbalism: 0, RelicSalvaging: 0 }).map(([prof, rank]) => (
                <span key={prof} className="badge tabular">{getGatheringProfessionLabel(prof, lang)} R{rank}</span>
              ))}
            </div>

            <div className="crucible-recipe-grid">
              {WORLD_RECIPES.map((rec) => {
                const canAfford = Object.entries(rec.inputs).every(([id, need]) => (stash[id] ?? 0) >= need);
                return (
                  <div key={rec.recipeId} className="node-card crucible-recipe-card">
                    <div className="slot-item-name">{getWorldRecipeDisplayName(rec.recipeId, rec.name, lang)}</div>
                    <div className="tiny-label muted tabular">{getWorldRecipeCategoryLabel(rec.category, lang)} · {rec.dustCost} {t(lang, "dustLabel")}</div>
                    <div className="crucible-req-row">
                      {Object.entries(rec.inputs).map(([id, need]) => {
                        const have = stash[id] ?? 0;
                        return (
                          <span key={id} className={`badge tabular ${have >= need ? "" : "badge-warn"}`}>
                            {matLabel(id, lang)} {have}/{need}
                          </span>
                        );
                      })}
                    </div>
                    <button
                      type="button"
                      className="btn btn-primary btn-sm"
                      disabled={busy || !canAfford}
                      onClick={() => {
                        setBusy(true);
                        setError(null);
                        void api.craftWorldRecipe(instanceId, rec.recipeId)
                          .then((res) => { if (res.build) onBuildUpdated(res.build, formatStatusToast(lang, res.messageStructured, res.message)); })
                          .catch((err) => setError(formatApiError(lang, err, "crucibleFailed")))
                          .finally(() => setBusy(false));
                      }}
                    >
                      <Hammer size={13} /> {t(lang, "craftAction")}
                    </button>
                  </div>
                );
              })}
            </div>

            <div className="crucible-recipe-grid">
              {ELIXIR_UI_META.map((elx) => {
                const owned = stash[elx.id] ?? 0;
                const activeSec = build.activeElixirs?.[elx.id] ?? 0;
                return (
                  <div key={elx.id} className="node-card crucible-recipe-card">
                    <div className="slot-item-name">{matLabel(elx.id, lang)}</div>
                    <div className="tiny-label muted">{lang === "vi" ? elx.summaryVi : elx.summaryEn}</div>
                    <div className="drawer-section-head">
                      <span className="badge tabular">{t(lang, "ownedLabel")}: {owned}</span>
                      {activeSec > 0 && <span className="badge badge-warn tabular">{Math.ceil(activeSec)}s</span>}
                    </div>
                    <button
                      type="button"
                      className="btn btn-sm"
                      disabled={busy || owned <= 0}
                      onClick={() => {
                        setBusy(true);
                        setError(null);
                        void api.useElixir(instanceId, elx.id)
                          .then((res) => { if (res.build) onBuildUpdated(res.build, formatStatusToast(lang, res.messageStructured, res.message)); })
                          .catch((err) => setError(formatApiError(lang, err, "crucibleFailed")))
                          .finally(() => setBusy(false));
                      }}
                    >
                      <FlaskConical size={13} /> {t(lang, "drinkAction")}
                    </button>
                  </div>
                );
              })}
            </div>
          </section>
        </div>
      </div>
    </div>
  );
}
