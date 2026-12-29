import { useEffect, useReducer, type CSSProperties, type ImgHTMLAttributes } from "react";
import { getHeroPortraitUrl, getImageUrlForAsset } from "../game/assetLoader";
import { resolveBiomeProfile } from "../game/render/biomeVisuals";

const SPLASH_HERO_ID_BY_ARCHETYPE: Readonly<Record<string, string>> = {
  ASHWALKER_MALE: "ASHWALKER_MALE",
  ASHWALKER_FEMALE: "ASHWALKER_FEMALE",
  ASHWALKER: "ASHWALKER_MALE",
  ASSASSIN: "ASSASSIN",
  VANGUARD: "VANGUARD",
  ARCANIST: "ARCANIST",
};

export const LOBBY_BG_SOURCES: readonly string[] = [
  "/assets/ui/LOBBY_BG.webp",
  "/assets/ui/UI_WORLD_ATLAS_MAP.webp",
  "/assets/ui/UI_WORLD_ATLAS_MAP.png",
];

export const WORLD_MAP_SOURCES: readonly string[] = [
  "/assets/ui/WORLD_MAP.webp",
  "/assets/ui/UI_WORLD_ATLAS_MAP.webp",
  "/assets/ui/UI_WORLD_ATLAS_MAP.png",
];

export function normalizeHeroSplashId(archetype: string): string {
  return SPLASH_HERO_ID_BY_ARCHETYPE[(archetype ?? "").toUpperCase()] ?? "ASHWALKER_MALE";
}

export function getHeroSplashSources(archetype: string): string[] {
  const splashId = normalizeHeroSplashId(archetype);
  const portrait = getHeroPortraitUrl(archetype);
  const splash = `/assets/ui/SPLASH_HERO_${splashId}.webp`;
  return splash === portrait ? [splash] : [splash, portrait];
}

export function getAreaVistaSources(areaId: string, tileset?: string): string[] {
  const id = (areaId || "AR01").toUpperCase();
  const biome = resolveBiomeProfile(id, tileset ?? "fields");
  const urls = [
    `/assets/ui/vistas/${id}.webp`,
    `/assets/biomes/ground_${biome}.webp`,
    getImageUrlForAsset("biomeGround", biome),
    getImageUrlForAsset("tileset", id),
  ];
  return Array.from(new Set(urls));
}

export interface FallbackState {
  sourcesKey: string;
  index: number;
}

export type FallbackAction =
  | { type: "error" }
  | { type: "reset"; sourcesKey: string };

export function fallbackImageReducer(state: FallbackState, action: FallbackAction): FallbackState {
  if (action.type === "reset") {
    return state.sourcesKey === action.sourcesKey
      ? state
      : { sourcesKey: action.sourcesKey, index: 0 };
  }
  return { ...state, index: state.index + 1 };
}

export interface FallbackImageProps
  extends Omit<ImgHTMLAttributes<HTMLImageElement>, "src" | "onError" | "onLoad"> {
  sources: readonly string[];
  fallbackClassName?: string;
  onLoaded?: (src: string, index: number) => void;
  onAllFailed?: () => void;
  style?: CSSProperties;
}

export function FallbackImage({
  sources,
  className = "",
  fallbackClassName = "",
  alt = "",
  decoding = "async",
  onLoaded,
  onAllFailed,
  ...rest
}: FallbackImageProps) {
  const sourcesKey = sources.join("|");
  const [state, dispatch] = useReducer(fallbackImageReducer, { sourcesKey, index: 0 });

  useEffect(() => {
    dispatch({ type: "reset", sourcesKey });
  }, [sourcesKey]);

  const activeIndex = state.sourcesKey === sourcesKey ? state.index : 0;
  const src = sources[activeIndex];
  if (!src) return null;

  const isFallback = activeIndex > 0;
  const mergedClass = [className, isFallback ? fallbackClassName : ""].filter(Boolean).join(" ");

  return (
    <img
      {...rest}
      src={src}
      alt={alt}
      decoding={decoding}
      className={mergedClass || undefined}
      data-fallback-index={activeIndex}
      onLoad={() => onLoaded?.(src, activeIndex)}
      onError={() => {
        if (activeIndex + 1 >= sources.length) {
          onAllFailed?.();
        }
        dispatch({ type: "error" });
      }}
    />
  );
}
