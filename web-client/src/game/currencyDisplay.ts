import { tServer, type UiLang } from "../i18n/uiText";

export interface CanonicalCurrencyMeta {
  canonicalId: string;
  legacyOrb: string;
  displayName: string;
  nameKey: string;
  descriptionKey: string;
  iconId: string;
  subunitValue: number;
  isCraftingOrb: boolean;
  burnFeePercent: number;
  isPrimaryTradeUnit?: boolean;
}

export interface ServerCanonicalCurrencyDto {
  id: string;
  displayName: string;
  nameKey?: string | null;
  descriptionKey?: string | null;
  iconId: string;
  legacyOrb?: string | null;
  isCraftingOrb: boolean;
  burnFeePercent: number;
  subunitValue: number;
  isPrimaryTradeUnit?: boolean;
}

export const FLAME_CRYSTAL_SUBUNIT = 100;
export const SOVEREIGN_CORE_SUBUNIT = 10_000;
export let MARKET_BURN_FEE_PERCENT = 3;

const DEFAULT_CURRENCIES: readonly CanonicalCurrencyMeta[] = [
  { canonicalId: "CUR_KINDLING_MARK", legacyOrb: "Transmutation", displayName: "Kindling Mark", nameKey: "loc.cur.cur_kindling_mark.name", descriptionKey: "loc.cur.cur_kindling_mark.desc", iconId: "Transmutation", subunitValue: 1, isCraftingOrb: true, burnFeePercent: 3 },
  { canonicalId: "CUR_CINDERWAKE_SPARK", legacyOrb: "Alteration", displayName: "Cinderwake Spark", nameKey: "loc.cur.cur_cinderwake_spark.name", descriptionKey: "loc.cur.cur_cinderwake_spark.desc", iconId: "Alteration", subunitValue: 2, isCraftingOrb: true, burnFeePercent: 3 },
  { canonicalId: "CUR_ASHEN_SEAL", legacyOrb: "Regal", displayName: "Ashen Seal", nameKey: "loc.cur.cur_ashen_seal.name", descriptionKey: "loc.cur.cur_ashen_seal.desc", iconId: "Regal", subunitValue: 10, isCraftingOrb: true, burnFeePercent: 3 },
  { canonicalId: "CUR_FURNACE_BLOOM", legacyOrb: "Alchemy", displayName: "Furnace Bloom", nameKey: "loc.cur.cur_furnace_bloom.name", descriptionKey: "loc.cur.cur_furnace_bloom.desc", iconId: "Alchemy", subunitValue: 10, isCraftingOrb: true, burnFeePercent: 3 },
  { canonicalId: "CUR_SUNDERING_EMBER", legacyOrb: "Chaos", displayName: "Sundering Ember", nameKey: "loc.cur.cur_sundering_ember.name", descriptionKey: "loc.cur.cur_sundering_ember.desc", iconId: "Chaos", subunitValue: 25, isCraftingOrb: true, burnFeePercent: 3 },
  { canonicalId: "CUR_SOVEREIGN_BRAND", legacyOrb: "Exalted", displayName: "Sovereign Brand", nameKey: "loc.cur.cur_sovereign_brand.name", descriptionKey: "loc.cur.cur_sovereign_brand.desc", iconId: "Exalted", subunitValue: 100, isCraftingOrb: true, burnFeePercent: 3 },
  { canonicalId: "CUR_FLAME_DUST", legacyOrb: "FlameDust", displayName: "Flame Dust", nameKey: "loc.cur.cur_flame_dust.name", descriptionKey: "loc.cur.cur_flame_dust.desc", iconId: "FlameDust", subunitValue: 1, isCraftingOrb: false, burnFeePercent: 3 },
  { canonicalId: "CUR_FLAME_SAND", legacyOrb: "FlameSand", displayName: "Flame Sand", nameKey: "loc.cur.cur_flame_sand.name", descriptionKey: "loc.cur.cur_flame_sand.desc", iconId: "FlameSand", subunitValue: 10, isCraftingOrb: false, burnFeePercent: 3 },
  { canonicalId: "CUR_FLAME_CRYSTAL", legacyOrb: "FlameCrystal", displayName: "Flame Crystal", nameKey: "loc.cur.cur_flame_crystal.name", descriptionKey: "loc.cur.cur_flame_crystal.desc", iconId: "FlameCrystal", subunitValue: 100, isCraftingOrb: false, burnFeePercent: 3, isPrimaryTradeUnit: true },
  { canonicalId: "CUR_SOVEREIGN_CORE", legacyOrb: "SovereignFlameCore", displayName: "Sovereign Flame Core", nameKey: "loc.cur.cur_sovereign_core.name", descriptionKey: "loc.cur.cur_sovereign_core.desc", iconId: "SovereignFlameCore", subunitValue: 10_000, isCraftingOrb: false, burnFeePercent: 3 },
];

export const CANONICAL_CRAFTING_CURRENCIES: CanonicalCurrencyMeta[] = DEFAULT_CURRENCIES.filter((c) => c.isCraftingOrb);
export const CANONICAL_TRADE_CURRENCIES: CanonicalCurrencyMeta[] = DEFAULT_CURRENCIES.filter(
  (c) => c.isCraftingOrb || c.canonicalId === "CUR_FLAME_CRYSTAL" || c.canonicalId === "CUR_SOVEREIGN_CORE"
);

const LOOKUP = new Map<string, CanonicalCurrencyMeta>();

function rebuildLookup(entries: readonly CanonicalCurrencyMeta[]): void {
  LOOKUP.clear();
  for (const entry of entries) {
    LOOKUP.set(entry.canonicalId.toLowerCase(), entry);
    if (entry.legacyOrb) LOOKUP.set(entry.legacyOrb.toLowerCase(), entry);
    LOOKUP.set(entry.displayName.toLowerCase(), entry);
  }
  CANONICAL_CRAFTING_CURRENCIES.length = 0;
  CANONICAL_TRADE_CURRENCIES.length = 0;
  for (const entry of entries) {
    if (entry.isCraftingOrb) CANONICAL_CRAFTING_CURRENCIES.push(entry);
    if (entry.isCraftingOrb || entry.canonicalId === "CUR_FLAME_CRYSTAL" || entry.canonicalId === "CUR_SOVEREIGN_CORE") {
      CANONICAL_TRADE_CURRENCIES.push(entry);
    }
  }
}

rebuildLookup(DEFAULT_CURRENCIES);

const DEFAULT_ICON_BY_ID = new Map(DEFAULT_CURRENCIES.map((c) => [c.canonicalId.toLowerCase(), c.iconId]));

export function hydrateCurrencyCatalog(serverCurrencies?: readonly ServerCanonicalCurrencyDto[] | null): void {
  if (!serverCurrencies || serverCurrencies.length === 0) return;
  const mapped: CanonicalCurrencyMeta[] = serverCurrencies.map((c) => {
    const rawIcon = c.iconId?.trim();
    const resolvedIcon =
      rawIcon && !rawIcon.toUpperCase().startsWith("CUR_")
        ? rawIcon
        : (DEFAULT_ICON_BY_ID.get(c.id.toLowerCase()) ?? rawIcon ?? "FlameCrystal");
    return {
      canonicalId: c.id,
      legacyOrb: c.legacyOrb ?? c.id,
      displayName: c.displayName,
      nameKey: c.nameKey ?? `loc.cur.${c.id.toLowerCase()}.name`,
      descriptionKey: c.descriptionKey ?? `loc.cur.${c.id.toLowerCase()}.desc`,
      iconId: resolvedIcon,
      subunitValue: c.subunitValue,
      isCraftingOrb: c.isCraftingOrb,
      burnFeePercent: c.burnFeePercent,
      isPrimaryTradeUnit: c.isPrimaryTradeUnit,
    };
  });
  MARKET_BURN_FEE_PERCENT = serverCurrencies[0].burnFeePercent;
  rebuildLookup(mapped);
}

export function resetCurrencyCatalogToDefaults(): void {
  MARKET_BURN_FEE_PERCENT = 3;
  rebuildLookup(DEFAULT_CURRENCIES);
}

export function resolveCurrencyMeta(rawKey: string | null | undefined): CanonicalCurrencyMeta | null {
  if (!rawKey) return null;
  return LOOKUP.get(rawKey.trim().toLowerCase()) ?? null;
}

export function isCraftingCurrency(rawKey: string | null | undefined): boolean {
  return resolveCurrencyMeta(rawKey)?.isCraftingOrb ?? false;
}

export function getCurrencyDisplayName(rawKey: string | null | undefined, lang: UiLang = "en"): string {
  const meta = resolveCurrencyMeta(rawKey);
  if (!meta) return rawKey ?? "";
  return tServer(lang, meta.nameKey, meta.displayName);
}

export function getCurrencyDescription(rawKey: string | null | undefined, lang: UiLang = "en"): string {
  const meta = resolveCurrencyMeta(rawKey);
  if (!meta) return "";
  return tServer(lang, meta.descriptionKey, "");
}

export function getCurrencyIconId(rawKey: string | null | undefined): string {
  return resolveCurrencyMeta(rawKey)?.iconId ?? rawKey ?? "FlameCrystal";
}

export function getCurrencyBalance(stash: Record<string, number>, rawKey: string): number {
  const meta = resolveCurrencyMeta(rawKey);
  if (!meta) return stash[rawKey] ?? 0;
  if (meta.canonicalId === meta.legacyOrb) return stash[meta.canonicalId] ?? 0;
  return (stash[meta.canonicalId] ?? 0) + (stash[meta.legacyOrb] ?? 0);
}

export function formatFlameCrystals(dustSubunits: number, lang: UiLang = "en"): string {
  const abs = Math.abs(Math.trunc(dustSubunits));
  const sign = dustSubunits < 0 ? "-" : "";
  if (abs >= SOVEREIGN_CORE_SUBUNIT && abs % SOVEREIGN_CORE_SUBUNIT === 0) {
    const unit = lang === "vi" ? tServer("vi", "loc.cur.cur_sovereign_core.name", "Đế Hỏa Tâm") : "Core";
    return `${sign}${abs / SOVEREIGN_CORE_SUBUNIT} ${unit}`;
  }
  const whole = Math.floor(abs / FLAME_CRYSTAL_SUBUNIT);
  const frac = String(abs % FLAME_CRYSTAL_SUBUNIT).padStart(2, "0");
  const unit = lang === "vi" ? tServer("vi", "loc.cur.cur_flame_crystal.name", "Tinh Thể Lửa") : "FC";
  return `${sign}${whole}.${frac} ${unit}`;
}

export function formatCurrencyAsFc(rawKey: string, units: number, lang: UiLang = "en"): string {
  const meta = resolveCurrencyMeta(rawKey);
  if (!meta || units <= 0) return "";
  return formatFlameCrystals(meta.subunitValue * units, lang);
}

export function computeMarketBurnFee(amount: number, feePercent = MARKET_BURN_FEE_PERCENT): number {
  if (amount <= 0 || feePercent <= 0) return 0;
  const burn = Math.floor((amount * feePercent + 99) / 100);
  return burn >= amount ? 0 : burn;
}
