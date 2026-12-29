import type {
  ActionBuildResponse,
  ActionWorldResponse,
  AuthResponse,
  CatalogResponse,
  CharacterSummaryDto,
  ChannelSummaryDto,
  ChannelChatMessageDto,
  EconomyActionResult,
  EnterWorldResponse,
  LeaderboardEntryDto,
  LocaleResponse,
  MarketListingDto,
  NpcDto,
  PartyDto,
  PartyInviteDto,
  PartyStateDto,
  PendingPayoutDto,
  StashItemDto,
  StatusToastArgDto,
  SwitchChannelResponse,
  UserProfileDto,
  LiveEventDto,
  CreateLiveEventRequest,
  DeepHealthDto,
  EconomyAuditLogDto,
  DevPromoteSelfResult,
  AdminInstanceDetailDto,
  AdminUserSummaryDto,
  AdminCatalogOverviewDto,
  AdminMarketListingDto,
  AdminActionResultDto,
} from "./types";

const ACCESS_KEY = "ashwalker_access_token";
const REFRESH_KEY = "ashwalker_refresh_token";

export interface ProblemDetailsError {
  title?: string;
  detail?: string;
  status?: number;
  errorKey?: string;
  errorArgs?: StatusToastArgDto[] | null;
}

export class ApiError extends Error {
  status: number;
  errorKey?: string;
  errorArgs?: StatusToastArgDto[] | null;
  constructor(
    message: string,
    status: number,
    errorKey?: string,
    errorArgs?: StatusToastArgDto[] | null
  ) {
    super(message);
    this.status = status;
    this.errorKey = errorKey;
    this.errorArgs = errorArgs;
  }
}

export function getAccessToken(): string | null {
  return localStorage.getItem(ACCESS_KEY);
}

export function setTokens(accessToken: string, refreshToken: string): void {
  localStorage.setItem(ACCESS_KEY, accessToken);
  localStorage.setItem(REFRESH_KEY, refreshToken);
}

export function clearTokens(): void {
  localStorage.removeItem(ACCESS_KEY);
  localStorage.removeItem(REFRESH_KEY);
}

let refreshInFlight: Promise<boolean> | null = null;

function isTokenExpiringSoon(token: string | null, skewSeconds = 60): boolean {
  if (!token) return true;
  const parts = token.split(".");
  if (parts.length !== 3) return false;
  try {
    const b64 = parts[1].replace(/-/g, "+").replace(/_/g, "/");
    const padded = b64 + "=".repeat((4 - (b64.length % 4)) % 4);
    const payload = JSON.parse(atob(padded)) as { exp?: number };
    if (typeof payload.exp !== "number") return false;
    return payload.exp * 1000 <= Date.now() + skewSeconds * 1000;
  } catch {
    return false;
  }
}

export async function getValidAccessToken(): Promise<string | null> {
  const token = getAccessToken();
  if (token && !isTokenExpiringSoon(token)) return token;
  const ok = await tryRefreshTokens();
  return ok ? getAccessToken() : null;
}

let authExpiredHandler: (() => void) | null = null;
export function setAuthExpiredHandler(handler: (() => void) | null): void {
  authExpiredHandler = handler;
}

async function tryRefreshTokens(): Promise<boolean> {
  const refreshToken = localStorage.getItem(REFRESH_KEY);
  if (!refreshToken) return false;
  if (refreshInFlight) return refreshInFlight;

  refreshInFlight = (async () => {
    try {
      const res = await fetch("/api/v1/auth/refresh", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ refreshToken }),
      });
      if (!res.ok) {
        clearTokens();
        authExpiredHandler?.();
        return false;
      }
      const data = (await res.json()) as AuthResponse;
      setTokens(data.accessToken, data.refreshToken);
      return true;
    } catch {
      return false;
    } finally {
      refreshInFlight = null;
    }
  })();

  return refreshInFlight;
}

async function request<T>(
  path: string,
  options: RequestInit = {},
  allowRetry = true
): Promise<T> {
  const headers = new Headers(options.headers);
  if (options.body && !headers.has("Content-Type")) {
    headers.set("Content-Type", "application/json");
  }
  const token = getAccessToken();
  if (token) {
    headers.set("Authorization", `Bearer ${token}`);
  }

  const res = await fetch(path, { ...options, headers });

  if (res.status === 401 && allowRetry && !path.startsWith("/api/v1/auth/")) {
    const refreshed = await tryRefreshTokens();
    if (refreshed) {
      return request<T>(path, options, false);
    }
  }

  if (!res.ok) {
    let message = `Request failed (${res.status})`;
    let errorKey: string | undefined;
    let errorArgs: StatusToastArgDto[] | null | undefined;
    try {
      const problem = (await res.json()) as ProblemDetailsError;
      message = problem.detail || problem.title || message;
      if (typeof problem.errorKey === "string" && problem.errorKey.length > 0) {
        errorKey = problem.errorKey;
      }
      if (Array.isArray(problem.errorArgs)) {
        errorArgs = problem.errorArgs;
      }
    } catch {
      // ignore non-JSON error bodies
    }
    if (!errorKey) {
      if (res.status === 429) errorKey = "err.rate_limited";
      else if (res.status === 503) errorKey = "err.maintenance";
    }
    throw new ApiError(message, res.status, errorKey, errorArgs);
  }

  if (res.status === 204 || res.status === 205 || res.headers.get("content-length") === "0") {
    return undefined as T;
  }
  const text = await res.text();
  if (!text) {
    return undefined as T;
  }
  return JSON.parse(text) as T;
}

export const api = {
  register: (username: string, email: string, password: string) =>
    request<AuthResponse>("/api/v1/auth/register", {
      method: "POST",
      body: JSON.stringify({ username, email, password }),
    }),

  login: (usernameOrEmail: string, password: string) =>
    request<AuthResponse>("/api/v1/auth/login", {
      method: "POST",
      body: JSON.stringify({ usernameOrEmail, password }),
    }),

  logout: async () => {
    const refreshToken = localStorage.getItem(REFRESH_KEY);
    if (refreshToken) {
      try {
        await request<void>("/api/v1/auth/logout", {
          method: "POST",
          body: JSON.stringify({ refreshToken }),
        });
      } catch {
        // best-effort revoke
      }
    }
    clearTokens();
  },

  me: () => request<UserProfileDto>("/api/v1/auth/me"),

  getCatalog: () => request<CatalogResponse>("/api/v1/catalog"),

  listCharacters: () => request<CharacterSummaryDto[]>("/api/v1/characters"),
  listChannels: () => request<ChannelSummaryDto[]>("/api/v1/channels"),
  getChat: (instanceId: string) => request<ChannelChatMessageDto[]>(`/api/v1/instances/${instanceId}/chat`),
  switchChannel: (instanceId: string, channelId: string) => request<SwitchChannelResponse>(`/api/v1/instances/${instanceId}/channel/switch`, { method: "POST", body: JSON.stringify({ channelId }) }),

  createCharacter: (name: string, archetype: string, sandboxLevel24: boolean) =>
    request<CharacterSummaryDto>("/api/v1/characters", {
      method: "POST",
      body: JSON.stringify({ name, archetype, sandboxLevel24 }),
    }),

  deleteCharacter: (characterId: string) =>
    request<void>(`/api/v1/characters/${characterId}`, { method: "DELETE" }),

  enterWorld: (characterId: string, channelId?: string) =>
    request<EnterWorldResponse>("/api/v1/instances/enter", {
      method: "POST",
      body: JSON.stringify({ characterId, channelId: channelId ?? null }),
    }),

  getInstanceState: (instanceId: string) =>
    request<EnterWorldResponse>(`/api/v1/instances/${instanceId}/state`),

  saveInstance: (instanceId: string) =>
    request<{ saved: boolean }>(`/api/v1/instances/${instanceId}/save`, {
      method: "POST",
    }),

  equipItem: (instanceId: string, itemInstanceId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/inventory/equip`, {
      method: "POST",
      body: JSON.stringify({ itemInstanceId }),
    }),

  autoEquip: (instanceId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/inventory/auto-equip`, {
      method: "POST",
    }),

  unequipSlot: (instanceId: string, slot: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/inventory/unequip`, {
      method: "POST",
      body: JSON.stringify({ slot }),
    }),

  craftOrb: (instanceId: string, itemInstanceId: string, orbType: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/inventory/craft-orb`, {
      method: "POST",
      body: JSON.stringify({ itemInstanceId, orbType }),
    }),

  attachComponent: (instanceId: string, itemInstanceId: string, componentId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/inventory/attach-component`, {
      method: "POST",
      body: JSON.stringify({ itemInstanceId, componentId }),
    }),

  salvageItem: (instanceId: string, itemInstanceId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/inventory/salvage`, {
      method: "POST",
      body: JSON.stringify({ itemInstanceId }),
    }),

  experimentCrucible: (instanceId: string, inputMaterials: string[]) =>
    request<import("./types").CrucibleActionResponse>(`/api/v1/instances/${instanceId}/crafting/crucible/experiment`, {
      method: "POST",
      body: JSON.stringify({ inputMaterials }),
    }),

  craftCrucibleBlueprint: (instanceId: string, blueprintId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/crafting/crucible/craft`, {
      method: "POST",
      body: JSON.stringify({ blueprintId }),
    }),

  enterSpireFloor: (instanceId: string, advanceNext = false, runSeed?: number) =>
    request<ActionWorldResponse>(`/api/v1/instances/${instanceId}/spire/enter`, {
      method: "POST",
      body: JSON.stringify({ advanceNext, runSeed: runSeed ?? null }),
    }),

  abandonSpire: (instanceId: string) =>
    request<ActionWorldResponse>(`/api/v1/instances/${instanceId}/spire/abandon`, {
      method: "POST",
    }),

  allocateAttribute: (instanceId: string, attribute: string, points = 1) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/progression/allocate-attribute`, {
      method: "POST",
      body: JSON.stringify({ attribute, points }),
    }),

  allocatePassive: (instanceId: string, nodeId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/progression/allocate-passive`, {
      method: "POST",
      body: JSON.stringify({ nodeId }),
    }),

  refundPassive: (instanceId: string, nodeId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/progression/refund-passive`, {
      method: "POST",
      body: JSON.stringify({ nodeId }),
    }),

  undoPassive: (instanceId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/progression/undo-passive`, {
      method: "POST",
    }),

  allocateFishbone: (instanceId: string, nodeId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/progression/allocate-fishbone`, {
      method: "POST",
      body: JSON.stringify({ nodeId }),
    }),

  refundFishbone: (instanceId: string, nodeId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/progression/refund-fishbone`, {
      method: "POST",
      body: JSON.stringify({ nodeId }),
    }),

  travelWaypoint: (instanceId: string, areaId: string, tier = 1) =>
    request<ActionWorldResponse>(`/api/v1/instances/${instanceId}/world/waypoint`, {
      method: "POST",
      body: JSON.stringify({ areaId, tier }),
    }),

  openNewInstance: (instanceId: string, areaId?: string, tier?: number) =>
    request<ActionWorldResponse>(`/api/v1/instances/${instanceId}/world/new-instance`, {
      method: "POST",
      body: JSON.stringify({ areaId, tier }),
    }),

  respawn: (instanceId: string) =>
    request<ActionWorldResponse>(`/api/v1/instances/${instanceId}/world/respawn`, {
      method: "POST",
    }),

  respawnInTown: (instanceId: string) =>
    request<ActionWorldResponse>(`/api/v1/instances/${instanceId}/world/respawn-town`, {
      method: "POST",
    }),

  townPortal: (instanceId: string, returnToPrevious = false) =>
    request<ActionWorldResponse>(`/api/v1/instances/${instanceId}/world/town-portal`, {
      method: "POST",
      body: JSON.stringify({ returnToPrevious }),
    }),

  assignSkillSlot: (instanceId: string, slotIndex: number, skillId: string, supportIds: string[]) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/skills/slot`, {
      method: "POST",
      body: JSON.stringify({ slotIndex, skillId, supportIds }),
    }),

  getLocale: (lang: "en" | "vi") => request<LocaleResponse>(`/api/v1/locale/${lang}`),
  listNpcs: (areaId?: string) =>
    request<NpcDto[]>(`/api/v1/npcs${areaId ? `?areaId=${encodeURIComponent(areaId)}` : ""}`),
  talkToNpc: (instanceId: string, npcId: string) =>
    request<import("./types").TalkNpcResponse>(`/api/v1/instances/${instanceId}/npcs/${encodeURIComponent(npcId)}/talk`, { method: "POST" }),
  acceptQuest: (instanceId: string, questId: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/quests/${encodeURIComponent(questId)}/accept`, { method: "POST" }),
  turnInQuest: (instanceId: string, questId: string, npcId?: string) =>
    request<ActionBuildResponse>(`/api/v1/instances/${instanceId}/quests/${encodeURIComponent(questId)}/turn-in`, {
      method: "POST",
      ...(npcId ? { body: JSON.stringify({ npcId }) } : {}),
    }),

  getMyParty: (instanceId?: string) =>
    request<PartyStateDto>(`/api/v1/party/me${instanceId ? `?instanceId=${encodeURIComponent(instanceId)}` : ""}`),
  createParty: (instanceId: string) =>
    request<PartyDto>("/api/v1/party/create", { method: "POST", body: JSON.stringify({ instanceId }) }),
  inviteParty: (instanceId: string, targetCharacterId: string) =>
    request<PartyInviteDto>("/api/v1/party/invite", { method: "POST", body: JSON.stringify({ instanceId, targetCharacterId }) }),
  respondPartyInvite: (instanceId: string, inviteId: string, accept: boolean) =>
    request<PartyDto | { accepted: boolean }>("/api/v1/party/respond", { method: "POST", body: JSON.stringify({ instanceId, inviteId, accept }) }),
  leaveParty: (instanceId: string) =>
    request<{ left: boolean; party: PartyDto | null }>("/api/v1/party/leave", { method: "POST", body: JSON.stringify({ instanceId }) }),
  kickPartyMember: (instanceId: string, targetCharacterId: string) =>
    request<PartyDto>("/api/v1/party/kick", { method: "POST", body: JSON.stringify({ instanceId, targetCharacterId }) }),
  warpToLeader: (instanceId: string) =>
    request<SwitchChannelResponse>("/api/v1/party/warp-to-leader", { method: "POST", body: JSON.stringify({ instanceId }) }),

  getLeaderboard: (sort = "level", limit = 25) =>
    request<LeaderboardEntryDto[]>(`/api/v1/leaderboard?sort=${encodeURIComponent(sort)}&limit=${limit}`),
  listStash: () => request<StashItemDto[]>("/api/v1/stash"),
  depositStash: (instanceId: string, itemInstanceId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/stash/deposit`, { method: "POST", body: JSON.stringify({ itemInstanceId }) }),
  withdrawStash: (instanceId: string, stashItemId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/stash/withdraw`, { method: "POST", body: JSON.stringify({ stashItemId }) }),
  browseMarket: (params: { rarity?: string; slot?: string; q?: string; status?: string; signal?: AbortSignal } = {}) => {
    const qs = new URLSearchParams();
    if (params.rarity) qs.set("rarity", params.rarity);
    if (params.slot) qs.set("slot", params.slot);
    if (params.q) qs.set("q", params.q);
    if (params.status) qs.set("status", params.status);
    const suffix = qs.toString() ? `?${qs.toString()}` : "";
    return request<MarketListingDto[]>(`/api/v1/market${suffix}`, { signal: params.signal });
  },
  listPendingPayouts: (signal?: AbortSignal) => request<PendingPayoutDto[]>("/api/v1/market/payouts", { signal }),
  createMarketListing: (instanceId: string, itemInstanceId: string, orbType: string, priceAmount: number) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/market/list`, {
      method: "POST",
      body: JSON.stringify({ itemInstanceId, orbType, priceAmount }),
    }),
  buyMarketListing: (instanceId: string, listingId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/market/buy`, {
      method: "POST",
      body: JSON.stringify({ listingId }),
    }),
  cancelMarketListing: (instanceId: string, listingId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/market/cancel`, {
      method: "POST",
      body: JSON.stringify({ listingId }),
    }),
  claimMarketPayouts: (instanceId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/market/claim-payouts`, { method: "POST" }),
  createStackableMarketListing: (instanceId: string, materialId: string, quantity: number, currencyId: string, priceAmount: number) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/market/list-stackable`, {
      method: "POST",
      body: JSON.stringify({ materialId, quantity, currencyId, priceAmount }),
    }),
  getTownTradeBoard: (townAreaId: string) =>
    request<import("./types").TownTradeBoardDto>(`/api/v1/world-economy/town-trade/${encodeURIComponent(townAreaId)}`),
  executeTownTrade: (instanceId: string, townAreaId: string, materialId: string, quantity: number, isBuy: boolean) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/world-economy/town-trade`, {
      method: "POST",
      body: JSON.stringify({ townAreaId, materialId, quantity, isBuy }),
    }),
  craftWorldRecipe: (instanceId: string, recipeId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/world-economy/craft-recipe`, {
      method: "POST",
      body: JSON.stringify({ recipeId }),
    }),
  useElixir: (instanceId: string, elixirId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/world-economy/use-elixir`, {
      method: "POST",
      body: JSON.stringify({ elixirId }),
    }),
  listCommissions: (townAreaId?: string, status = "Open") => {
    const qs = new URLSearchParams({ status });
    if (townAreaId && townAreaId !== "All") qs.set("townAreaId", townAreaId);
    return request<import("./types").CommissionOrderDto[]>(`/api/v1/commissions?${qs.toString()}`);
  },
  postCommission: (instanceId: string, townAreaId: string, materialId: string, quantity: number, rewardDust: number) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/commissions/post`, {
      method: "POST",
      body: JSON.stringify({ townAreaId, materialId, quantity, rewardDust }),
    }),
  fulfillCommission: (instanceId: string, commissionId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/commissions/${encodeURIComponent(commissionId)}/fulfill`, {
      method: "POST",
    }),
  cancelCommission: (instanceId: string, commissionId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/commissions/${encodeURIComponent(commissionId)}/cancel`, {
      method: "POST",
    }),
  claimCommissionDeliveries: (instanceId: string) =>
    request<EconomyActionResult>(`/api/v1/instances/${instanceId}/commissions/claim-deliveries`, { method: "POST" }),

  getActiveEvents: () => request<LiveEventDto[]>("/api/v1/events/active"),
  listAdminEvents: (activeOnly = false) => request<LiveEventDto[]>(`/api/v1/admin/events?activeOnly=${activeOnly}`),
  createLiveEvent: (body: CreateLiveEventRequest) => request<LiveEventDto>("/api/v1/admin/events", { method: "POST", body: JSON.stringify(body) }),
  toggleLiveEvent: (id: string, isActive: boolean) => request<void>(`/api/v1/admin/events/${encodeURIComponent(id)}/toggle`, { method: "PATCH", body: JSON.stringify({ isActive }) }),
  announceSystem: (title: string, message: string) => request<void>("/api/v1/admin/events/announce", { method: "POST", body: JSON.stringify({ title, message }) }),
  getDeepHealth: () => request<DeepHealthDto>("/api/v1/admin/health/deep"),
  getServerStatus: () => request<import("./types").ServerStatusDto>("/api/v1/server/status"),
  getAdminServerStatus: () => request<import("./types").ServerStatusDto>("/api/v1/admin/server/status"),
  startServer: () =>
    request<import("./types").ServerControlActionResponseDto>("/api/v1/admin/server/start", { method: "POST" }),
  stopServer: (reason?: string, drainInstances = true) =>
    request<import("./types").ServerControlActionResponseDto>("/api/v1/admin/server/stop", {
      method: "POST",
      body: JSON.stringify({ reason: reason?.trim() || null, drainInstances }),
    }),
  checkpointDb: () => request<void>("/api/v1/admin/db/checkpoint", { method: "POST" }),
  auditSaves: () => request<import("./types").AuditSavesResult>("/api/v1/admin/db/audit-saves"),
  getEconomySummary: () => request<import("./types").EconomySummaryDto>("/api/v1/admin/economy/summary"),
  getEconomyAudit: (limit = 100, actionType?: string, search?: string) => {
    const qs = new URLSearchParams({ limit: String(limit) });
    if (actionType && actionType !== "All") qs.set("actionType", actionType);
    if (search && search.trim()) qs.set("search", search.trim());
    return request<EconomyAuditLogDto[]>(`/api/v1/admin/economy/audit?${qs.toString()}`);
  },
  getAdminInstances: () => request<AdminInstanceDetailDto[]>("/api/v1/admin/instances"),
  saveAdminInstance: (instanceId: string) =>
    request<AdminActionResultDto>(`/api/v1/admin/instances/${encodeURIComponent(instanceId)}/save`, {
      method: "POST",
    }),
  drainAdminInstance: (instanceId: string, reason?: string) =>
    request<AdminActionResultDto>(`/api/v1/admin/instances/${encodeURIComponent(instanceId)}/drain`, {
      method: "POST",
      body: JSON.stringify({ reason: reason?.trim() || null }),
    }),
  getAdminUsers: (params?: { search?: string; role?: string; limit?: number }) => {
    const qs = new URLSearchParams();
    if (params?.search?.trim()) qs.set("search", params.search.trim());
    if (params?.role && params.role !== "All") qs.set("role", params.role);
    if (params?.limit) qs.set("limit", String(params.limit));
    const q = qs.toString();
    return request<AdminUserSummaryDto[]>(`/api/v1/admin/users${q ? `?${q}` : ""}`);
  },
  updateAdminUserRole: (userId: string, role: "Player" | "Admin") =>
    request<AdminActionResultDto>(`/api/v1/admin/users/${encodeURIComponent(userId)}/role`, {
      method: "PATCH",
      body: JSON.stringify({ role }),
    }),
  kickAdminUser: (userId: string, reason?: string) =>
    request<AdminActionResultDto>(`/api/v1/admin/users/${encodeURIComponent(userId)}/kick`, {
      method: "POST",
      body: JSON.stringify({ reason: reason?.trim() || null }),
    }),
  getAdminCatalogOverview: () => request<AdminCatalogOverviewDto>("/api/v1/admin/catalog/overview"),
  getAdminMarketListings: (status = "Active", limit = 100) => {
    const qs = new URLSearchParams({ status, limit: String(limit) });
    return request<AdminMarketListingDto[]>(`/api/v1/admin/economy/listings?${qs.toString()}`);
  },
  cancelAdminMarketListing: (listingId: string) =>
    request<AdminActionResultDto>(`/api/v1/admin/economy/listings/${encodeURIComponent(listingId)}/cancel`, {
      method: "POST",
    }),
  devPromoteSelf: () => request<DevPromoteSelfResult>("/api/v1/admin/dev/promote-self", { method: "POST" }),
};
