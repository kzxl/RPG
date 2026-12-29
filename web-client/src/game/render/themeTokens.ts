export interface CanvasThemeTokens {
  bgCanvas: string;
  bgSurface: string;
  bgVoid: string;
  borderSubtle: string;
  borderGold: string;
  textPrimary: string;
  textMuted: string;
  textGold: string;
  textHighlight: string;
  resHealth: string;
  resEs: string;
  telegraphDanger: string;
  beneficialTeal: string;
  interactableGold: string;
  dotViolet: string;
  rarityCommon: string;
  rarityMagic: string;
  rarityRare: string;
  rarityUnique: string;
  flameCrystal: string;
  damageLightning: string;
  damageAcid: string;
  allyCyan: string;
  allyLabel: string;
  hostileRing: string;
  hostileNpc: string;
  questTurnIn: string;
  questAvailable: string;
  deadMuted: string;
  heroFallback: string;
  bossMinimap: string;
  shadowInk: string;
  minimapWall: string;
  minimapWater: string;
  minimapBridge: string;
  minimapFloor: string;
  tileWater: string;
  tileBridge: string;
  tileBossLocked: string;
  tileBossOpen: string;
  bossVulnerable: string;
  bossEnraged: string;
  hitFlash: string;
  tileRoad: string; tileSanctum: string; tileShallowWater: string;
  wallFaceLeft: string; wallFaceRight: string; wallAoShadow: string;
  frostGlow: string; acidGlow: string; chasmGlow: string; ambushBeacon: string;
}

export const PASSIVE_TREE_FALLBACK_COLORS = {
  bgVoid: "#0a0908",
  bgCanvas: "#0e0c0b",
  bgSurface: "#171411",
  bgElevated: "#231d18",
  borderSubtle: "#4f4234",
  borderStrong: "#6e5b46",
  borderGold: "#c8a24f",
  borderCrimson: "#9e2e28",
  textPrimary: "#ede7db",
  textSecondary: "#d4cab8",
  textMuted: "#b2a89a",
  textGold: "#e8c36a",
  textDanger: "#f58e80",
  textSuccess: "#5ed0a4",
  interactableGold: "#f3df96",
  beneficialTeal: "#2eb08a",
  dotViolet: "#ad6be1",
  resHealthBright: "#d94648",
  resEs: "#389cbd",
  rarityUnique: "#eb7d29",
  btnPrimaryBg: "#573f1c",
  bgGradientCenter: "#1d1822",
  bgGradientMid: "#100e14",
  nodeExclusiveCore: "#4a2422",
  nodeExclusiveEdge: "#241110",
  nodeLockedCore: "#3a3128",
} as const;

export interface BiomePalette {
  floor: string;
  floorAlt: string;
  wall: string;
  accent: string;
  mote: string;
  bg: string;
}

export const BIOME_PALETTES: Record<string, BiomePalette> = {
  fields: { bg: "#141210", floor: "#252321", floorAlt: "#201e1c", wall: "#3d3630", accent: "#d95c29", mote: "rgba(173,158,143,0.38)" },
  crypt: { bg: "#0c0f16", floor: "#151a25", floorAlt: "#111620", wall: "#263040", accent: "#2e8557", mote: "rgba(71,158,112,0.36)" },
  keep: { bg: "#181a1f", floor: "#2a2c32", floorAlt: "#24262b", wall: "#47454a", accent: "#38a3b8", mote: "rgba(191,61,56,0.40)" },
  hub: { bg: "#1e1912", floor: "#382f23", floorAlt: "#31281e", wall: "#574733", accent: "#f0c252", mote: "rgba(250,209,107,0.38)" },
  caldera: { bg: "#17100e", floor: "#281d1a", floorAlt: "#221815", wall: "#422e26", accent: "#f57a2e", mote: "rgba(250,166,64,0.42)" },
  AR01: { bg: "#15120f", floor: "#27231e", floorAlt: "#211e19", wall: "#413830", accent: "#d96a30", mote: "rgba(196,172,140,0.38)" },
  AR02: { bg: "#0b0f17", floor: "#161d29", floorAlt: "#121722", wall: "#273347", accent: "#348d68", mote: "rgba(86,168,128,0.36)" },
  AR03: { bg: "#17191f", floor: "#282b34", floorAlt: "#22252d", wall: "#44444f", accent: "#3ea6bf", mote: "rgba(191,78,68,0.36)" },
  AR04: { bg: "#1e1811", floor: "#3a3022", floorAlt: "#33291d", wall: "#5c4a34", accent: "#f0c252", mote: "rgba(250,209,107,0.42)" },
  AR05: { bg: "#16120e", floor: "#2a241c", floorAlt: "#231e17", wall: "#473b2c", accent: "#e09a43", mote: "rgba(218,186,120,0.34)" },
  AR06: { bg: "#19100d", floor: "#2d1e19", floorAlt: "#261914", wall: "#4a3025", accent: "#f57a2e", mote: "rgba(252,158,64,0.44)" },
  AR07: { bg: "#0f1116", floor: "#1c202a", floorAlt: "#171a23", wall: "#31394a", accent: "#7ea4c9", mote: "rgba(148,176,204,0.34)" },
  AR08: { bg: "#15161b", floor: "#262832", floorAlt: "#20222b", wall: "#414554", accent: "#c79a4c", mote: "rgba(204,166,102,0.34)" },
  AR09: { bg: "#14100d", floor: "#261f1a", floorAlt: "#201a16", wall: "#3f3229", accent: "#e07036", mote: "rgba(220,136,80,0.38)" },
  AR10: { bg: "#0d1414", floor: "#172423", floorAlt: "#131e1d", wall: "#293f3c", accent: "#4fb596", mote: "rgba(104,194,166,0.35)" },
  AR11: { bg: "#141418", floor: "#25262e", floorAlt: "#1f2027", wall: "#3d404d", accent: "#98a8c7", mote: "rgba(176,188,214,0.32)" },
  AR12: { bg: "#10140f", floor: "#1d261b", floorAlt: "#182016", wall: "#32402d", accent: "#72b85e", mote: "rgba(130,194,106,0.35)" },
  AR13: { bg: "#0c0d14", floor: "#171826", floorAlt: "#131420", wall: "#2b2d47", accent: "#9c70e0", mote: "rgba(156,112,224,0.40)" },
  AR14: { bg: "#171310", floor: "#2b2520", floorAlt: "#241f1b", wall: "#463c33", accent: "#e0b35c", mote: "rgba(232,195,106,0.36)" },
  AR15: { bg: "#191512", floor: "#342c24", floorAlt: "#2d261f", wall: "#52463a", accent: "#e6ad4c", mote: "rgba(242,196,112,0.38)" },
  AR16: { bg: "#12181d", floor: "#222e36", floorAlt: "#1c262d", wall: "#3c505c", accent: "#7ad0e6", mote: "rgba(148,224,242,0.36)" },
};

export interface BiomeAtmosphereTokens {
  keyLight: string;
  keyLightEdge: string;
  coolFill: string;
  voidMist: string;
  voidMistMid: string;
  windWisp: string;
  skirtTint: string;
  roadBlend: string;
  sanctumBlend: string;
  shallowWaterEdge: string;
  runePulse: string;
  /** Opaque multiply-blend ambient RGB for the half-res dynamic lightmap. */
  ambientLight: string;
  /** Lit biome footstep/skid dust RGB triplet ("r,g,b"). */
  dustRgb: string;
}

export const BIOME_ATMOSPHERE_TOKENS: Record<string, BiomeAtmosphereTokens> = {
  fields: {
    keyLight: "rgba(222,128,68,0.12)",
    keyLightEdge: "rgba(222,128,68,0)",
    coolFill: "rgba(22,26,34,0.28)",
    voidMist: "rgba(44,36,30,0.62)",
    voidMistMid: "rgba(28,22,19,0.26)",
    windWisp: "rgba(182,160,136,0.18)",
    skirtTint: "rgba(18,14,12,0.44)",
    roadBlend: "rgba(92,78,64,0.46)",
    sanctumBlend: "rgba(68,54,44,0.42)",
    shallowWaterEdge: "rgba(46,72,78,0.42)",
    runePulse: "rgba(217,106,48,0.26)",
    ambientLight: "rgb(126,138,154)",
    dustRgb: "196,178,152",
  },
  glass_march: {
    keyLight: "rgba(232,148,74,0.17)",
    keyLightEdge: "rgba(232,148,74,0)",
    coolFill: "rgba(38,24,48,0.26)",
    voidMist: "rgba(92,62,40,0.58)",
    voidMistMid: "rgba(56,34,26,0.24)",
    windWisp: "rgba(218,180,128,0.24)",
    skirtTint: "rgba(34,22,14,0.42)",
    roadBlend: "rgba(116,86,58,0.44)",
    sanctumBlend: "rgba(90,62,40,0.44)",
    shallowWaterEdge: "rgba(64,82,76,0.38)",
    runePulse: "rgba(224,154,67,0.28)",
    ambientLight: "rgb(138,140,148)",
    dustRgb: "208,186,154",
  },
  frost: {
    keyLight: "rgba(176,226,245,0.13)",
    keyLightEdge: "rgba(176,226,245,0)",
    coolFill: "rgba(14,28,44,0.34)",
    voidMist: "rgba(118,168,196,0.48)",
    voidMistMid: "rgba(54,88,112,0.24)",
    windWisp: "rgba(204,238,250,0.28)",
    skirtTint: "rgba(18,30,40,0.42)",
    roadBlend: "rgba(74,98,114,0.46)",
    sanctumBlend: "rgba(56,80,98,0.46)",
    shallowWaterEdge: "rgba(86,154,182,0.45)",
    runePulse: "rgba(127,212,255,0.34)",
    ambientLight: "rgb(128,146,166)",
    dustRgb: "212,236,248",
  },
  fen: {
    keyLight: "rgba(148,186,96,0.10)",
    keyLightEdge: "rgba(148,186,96,0)",
    coolFill: "rgba(14,24,18,0.32)",
    voidMist: "rgba(58,86,50,0.56)",
    voidMistMid: "rgba(28,46,26,0.26)",
    windWisp: "rgba(138,176,118,0.20)",
    skirtTint: "rgba(14,20,12,0.48)",
    roadBlend: "rgba(64,68,52,0.48)",
    sanctumBlend: "rgba(48,62,46,0.45)",
    shallowWaterEdge: "rgba(68,108,74,0.50)",
    runePulse: "rgba(143,230,74,0.30)",
    ambientLight: "rgb(116,134,136)",
    dustRgb: "178,196,154",
  },
  chasm: {
    keyLight: "rgba(172,110,236,0.14)",
    keyLightEdge: "rgba(172,110,236,0)",
    coolFill: "rgba(18,10,28,0.36)",
    voidMist: "rgba(116,74,178,0.54)",
    voidMistMid: "rgba(58,34,92,0.26)",
    windWisp: "rgba(186,142,240,0.22)",
    skirtTint: "rgba(14,10,20,0.50)",
    roadBlend: "rgba(58,48,76,0.46)",
    sanctumBlend: "rgba(66,46,96,0.48)",
    shallowWaterEdge: "rgba(92,64,132,0.44)",
    runePulse: "rgba(177,112,245,0.36)",
    ambientLight: "rgb(108,106,144)",
    dustRgb: "194,168,228",
  },
  keep: {
    keyLight: "rgba(156,192,220,0.11)",
    keyLightEdge: "rgba(156,192,220,0)",
    coolFill: "rgba(18,22,30,0.32)",
    voidMist: "rgba(62,72,88,0.52)",
    voidMistMid: "rgba(32,38,48,0.24)",
    windWisp: "rgba(168,184,204,0.18)",
    skirtTint: "rgba(16,18,24,0.46)",
    roadBlend: "rgba(74,78,88,0.46)",
    sanctumBlend: "rgba(62,66,78,0.48)",
    shallowWaterEdge: "rgba(44,72,88,0.44)",
    runePulse: "rgba(62,166,191,0.28)",
    ambientLight: "rgb(122,132,152)",
    dustRgb: "194,200,214",
  },
  caldera: {
    keyLight: "rgba(245,122,46,0.18)",
    keyLightEdge: "rgba(245,122,46,0)",
    coolFill: "rgba(24,14,14,0.30)",
    voidMist: "rgba(116,48,26,0.56)",
    voidMistMid: "rgba(52,24,16,0.26)",
    windWisp: "rgba(242,148,76,0.22)",
    skirtTint: "rgba(22,12,10,0.48)",
    roadBlend: "rgba(86,58,46,0.46)",
    sanctumBlend: "rgba(92,50,34,0.46)",
    shallowWaterEdge: "rgba(148,72,34,0.44)",
    runePulse: "rgba(245,122,46,0.34)",
    ambientLight: "rgb(122,114,124)",
    dustRgb: "232,178,142",
  },
  crypt: {
    keyLight: "rgba(96,178,148,0.10)",
    keyLightEdge: "rgba(96,178,148,0)",
    coolFill: "rgba(10,16,26,0.36)",
    voidMist: "rgba(42,68,80,0.56)",
    voidMistMid: "rgba(20,34,44,0.28)",
    windWisp: "rgba(112,172,152,0.18)",
    skirtTint: "rgba(10,14,22,0.50)",
    roadBlend: "rgba(46,56,74,0.46)",
    sanctumBlend: "rgba(38,54,64,0.48)",
    shallowWaterEdge: "rgba(36,88,82,0.48)",
    runePulse: "rgba(46,176,138,0.30)",
    ambientLight: "rgb(104,114,144)",
    dustRgb: "168,194,190",
  },
  spear_pass: {
    keyLight: "rgba(210,184,132,0.12)",
    keyLightEdge: "rgba(210,184,132,0)",
    coolFill: "rgba(18,22,32,0.30)",
    voidMist: "rgba(74,78,94,0.54)",
    voidMistMid: "rgba(38,40,52,0.24)",
    windWisp: "rgba(184,188,202,0.22)",
    skirtTint: "rgba(18,20,26,0.45)",
    roadBlend: "rgba(86,82,78,0.46)",
    sanctumBlend: "rgba(70,68,66,0.46)",
    shallowWaterEdge: "rgba(58,76,92,0.42)",
    runePulse: "rgba(199,154,76,0.28)",
    ambientLight: "rgb(128,138,154)",
    dustRgb: "212,202,184",
  },
  hub: {
    keyLight: "rgba(150,174,210,0.06)",
    keyLightEdge: "rgba(150,174,210,0)",
    coolFill: "rgba(16,22,34,0.34)",
    voidMist: "rgba(30,38,52,0.52)",
    voidMistMid: "rgba(18,24,36,0.24)",
    windWisp: "rgba(168,184,210,0.14)",
    skirtTint: "rgba(18,18,22,0.42)",
    roadBlend: "rgba(96,84,68,0.42)",
    sanctumBlend: "rgba(104,88,64,0.44)",
    shallowWaterEdge: "rgba(58,92,98,0.42)",
    runePulse: "rgba(240,194,82,0.28)",
    ambientLight: "rgb(200,210,228)",
    dustRgb: "194,180,158",
  },
};

/** Opaque rgb() emitter colors stamped additively into the dynamic lightmap (see lightingLayer.ts). */
export const LIGHT_COLORS = {
  playerLantern: "rgb(255,204,142)",
  brazierFire: "rgb(255,156,68)",
  brazierTeal: "rgb(88,222,202)",
  magmaEmber: "rgb(240,104,44)",
  sanctuaryLantern: "rgb(255,196,124)",
  wardPylon: "rgb(110,214,226)",
  frostLight: "rgb(140,206,255)",
  acidLight: "rgb(150,232,86)",
  chasmLight: "rgb(176,116,248)",
  portal: "rgb(72,214,190)",
  checkpoint: "rgb(240,200,110)",
  shrine: "rgb(244,214,140)",
  corruptedShrine: "rgb(176,104,232)",
  wellspring: "rgb(76,200,160)",
  lootRare: "rgb(245,204,96)",
  lootUnique: "rgb(240,140,60)",
  fire: "rgb(255,140,52)",
  cold: "rgb(120,200,255)",
  lightning: "rgb(150,186,255)",
  chaos: "rgb(170,86,240)",
  acid: "rgb(130,226,70)",
  physical: "rgb(236,222,196)",
  /** Lightmap fill for unexplored fog-of-war cells (multiplied, so near-black reads as deep shadow). */
  fogOfWar: "rgb(10,9,12)",
} as const;

/** Damage type → dynamic skill light color. */
export const DAMAGE_LIGHT_COLORS: Readonly<Record<string, string>> = {
  Fire: LIGHT_COLORS.fire,
  Cold: LIGHT_COLORS.cold,
  Lightning: LIGHT_COLORS.lightning,
  Chaos: LIGHT_COLORS.chaos,
  Acid: LIGHT_COLORS.acid,
  Physical: LIGHT_COLORS.physical,
};

/** Player occlusion x-ray silhouette (aged-brass fill + cyan rim) drawn when tall geometry hides the hero. */
export const OCCLUSION_XRAY_TOKENS = {
  silhouette: "rgb(201,162,82)",
  outline: "rgba(116,214,232,0.85)",
  footRing: "rgba(116,214,232,0.55)",
} as const;

export interface VfxPalette {
  core: string;
  mid: string;
  dark: string;
}

export const VFX_PALETTES: Record<string, VfxPalette> = {
  Fire: { core: "#fff5c7", mid: "#ff851a", dark: "#cc240a" },
  Cold: { core: "#ebfaff", mid: "#73ccff", dark: "#2659d9" },
  Lightning: { core: "#f2f7ff", mid: "#8cbfff", dark: "#594cf2" },
  Chaos: { core: "#f2ccff", mid: "#9e40f2", dark: "#400d66" },
  Acid: { core: "#e6ffb3", mid: "#73e633", dark: "#1a6614" },
  Physical: { core: "#ffffff", mid: "#d9ccb3", dark: "#66594d" },
};

export const VFX_ARCANE_PALETTE: VfxPalette = {
  core: "#f7eaff",
  mid: "#b07cff",
  dark: "#5a3df2",
};

export const VFX_ACCENTS = {
  toxic: "#73d940",
  toxicHighlight: "#c8ff9a",
  toxicPool: "#24401a",
  rot: "#7a2e99",
  smokeAsh: "#3f332d",
  smokeEmber: "#5a3a24",
  smokeChar: "#1e1a19",
  acidMist: "#1a3312",
  acidPuddle: "#2f5a1c",
  voidSmoke: "#120418",
} as const;

const FALLBACK_THEME: CanvasThemeTokens = {
  bgCanvas: "#0e0c0b",
  bgSurface: "#171411",
  bgVoid: "#0a0908",
  borderSubtle: "#4f4234",
  borderGold: "#c8a24f",
  textPrimary: "#ede7db",
  textMuted: "#b2a89a",
  textGold: "#e8c36a",
  textHighlight: "#fff2c2",
  resHealth: "#b0282a",
  resEs: "#389cbd",
  telegraphDanger: "#d94a2a",
  beneficialTeal: "#2eb08a",
  interactableGold: "#f3df96",
  dotViolet: "#ad6be1",
  rarityCommon: "#e0ded6",
  rarityMagic: "#5994ff",
  rarityRare: "#f5cc4c",
  rarityUnique: "#eb7d29",
  flameCrystal: "#e8a838",
  damageLightning: "#6ba4f0",
  damageAcid: "#52cc6b",
  allyCyan: "#5cc4e8",
  allyLabel: "#8cd9f5",
  hostileRing: "#e06d53",
  hostileNpc: "#b5483a",
  questTurnIn: "#ffd166",
  questAvailable: "#f5b841",
  deadMuted: "#8a8177",
  heroFallback: "#4bd4aa",
  bossMinimap: "#ff5c3a",
  shadowInk: "#000000",
  minimapWall: "#5c4d3c",
  minimapWater: "#1f4254",
  minimapBridge: "#9c7b38",
  minimapFloor: "#363029",
  tileWater: "#12212b",
  tileBridge: "#6e5628",
  tileBossLocked: "#6e251c",
  tileBossOpen: "#1f5e4b",
  bossVulnerable: "#2eb08a",
  bossEnraged: "#e03e2f",
  hitFlash: "#ffffff",
  tileRoad: "#383129", tileSanctum: "#2c2420", tileShallowWater: "#193340",
  wallFaceLeft: "#1e1b18", wallFaceRight: "#2c2722", wallAoShadow: "rgba(0,0,0,0.34)",
  frostGlow: "#7fd4ff", acidGlow: "#8fe64a", chasmGlow: "#b170f5", ambushBeacon: "#ff7a36",
};

let cachedTheme: CanvasThemeTokens | null = null;

function readVar(styles: CSSStyleDeclaration, name: string, fallback: string): string {
  const value = styles.getPropertyValue(name).trim();
  return value || fallback;
}

export function getCanvasTheme(): CanvasThemeTokens {
  if (cachedTheme) return cachedTheme;
  if (typeof document === "undefined" || typeof getComputedStyle === "undefined") {
    return FALLBACK_THEME;
  }
  const styles = getComputedStyle(document.documentElement);
  cachedTheme = {
    bgCanvas: readVar(styles, "--bg-canvas", FALLBACK_THEME.bgCanvas),
    bgSurface: readVar(styles, "--bg-surface", FALLBACK_THEME.bgSurface),
    bgVoid: readVar(styles, "--bg-void", FALLBACK_THEME.bgVoid),
    borderSubtle: readVar(styles, "--border-subtle", FALLBACK_THEME.borderSubtle),
    borderGold: readVar(styles, "--border-gold", FALLBACK_THEME.borderGold),
    textPrimary: readVar(styles, "--text-primary", FALLBACK_THEME.textPrimary),
    textMuted: readVar(styles, "--text-muted", FALLBACK_THEME.textMuted),
    textGold: readVar(styles, "--text-gold", FALLBACK_THEME.textGold),
    textHighlight: FALLBACK_THEME.textHighlight,
    resHealth: readVar(styles, "--res-health", FALLBACK_THEME.resHealth),
    resEs: readVar(styles, "--res-es", FALLBACK_THEME.resEs),
    telegraphDanger: readVar(styles, "--telegraph-danger", FALLBACK_THEME.telegraphDanger),
    beneficialTeal: readVar(styles, "--beneficial-teal", FALLBACK_THEME.beneficialTeal),
    interactableGold: readVar(styles, "--interactable-gold", FALLBACK_THEME.interactableGold),
    dotViolet: readVar(styles, "--dot-violet", FALLBACK_THEME.dotViolet),
    rarityCommon: readVar(styles, "--rarity-common", FALLBACK_THEME.rarityCommon),
    rarityMagic: readVar(styles, "--rarity-magic", FALLBACK_THEME.rarityMagic),
    rarityRare: readVar(styles, "--rarity-rare", FALLBACK_THEME.rarityRare),
    rarityUnique: readVar(styles, "--rarity-unique", FALLBACK_THEME.rarityUnique),
    flameCrystal: FALLBACK_THEME.flameCrystal,
    damageLightning: FALLBACK_THEME.damageLightning,
    damageAcid: FALLBACK_THEME.damageAcid,
    allyCyan: FALLBACK_THEME.allyCyan,
    allyLabel: FALLBACK_THEME.allyLabel,
    hostileRing: FALLBACK_THEME.hostileRing,
    hostileNpc: FALLBACK_THEME.hostileNpc,
    questTurnIn: FALLBACK_THEME.questTurnIn,
    questAvailable: FALLBACK_THEME.questAvailable,
    deadMuted: FALLBACK_THEME.deadMuted,
    heroFallback: FALLBACK_THEME.heroFallback,
    bossMinimap: FALLBACK_THEME.bossMinimap,
    shadowInk: FALLBACK_THEME.shadowInk,
    minimapWall: FALLBACK_THEME.minimapWall,
    minimapWater: FALLBACK_THEME.minimapWater,
    minimapBridge: FALLBACK_THEME.minimapBridge,
    minimapFloor: FALLBACK_THEME.minimapFloor,
    tileWater: FALLBACK_THEME.tileWater,
    tileBridge: FALLBACK_THEME.tileBridge,
    tileBossLocked: FALLBACK_THEME.tileBossLocked,
    tileBossOpen: FALLBACK_THEME.tileBossOpen,
    bossVulnerable: readVar(styles, "--beneficial-teal", FALLBACK_THEME.bossVulnerable),
    bossEnraged: FALLBACK_THEME.bossEnraged,
    hitFlash: FALLBACK_THEME.hitFlash,
    tileRoad: FALLBACK_THEME.tileRoad, tileSanctum: FALLBACK_THEME.tileSanctum, tileShallowWater: FALLBACK_THEME.tileShallowWater,
    wallFaceLeft: FALLBACK_THEME.wallFaceLeft, wallFaceRight: FALLBACK_THEME.wallFaceRight, wallAoShadow: FALLBACK_THEME.wallAoShadow,
    frostGlow: FALLBACK_THEME.frostGlow, acidGlow: FALLBACK_THEME.acidGlow, chasmGlow: FALLBACK_THEME.chasmGlow, ambushBeacon: FALLBACK_THEME.ambushBeacon,
  };
  return cachedTheme;
}

export function invalidateCanvasThemeCache(): void {
  cachedTheme = null;
}

export const CANVAS_FONTS = {
  display: (size: number, weight = 600) => `${weight} ${size}px 'Alegreya SC', 'Ashwalker Serif', Georgia, serif`,
  ui: (size: number, weight = 600) => `${weight} ${size}px 'Alegreya Sans', 'Segoe UI', system-ui, sans-serif`,
} as const;
