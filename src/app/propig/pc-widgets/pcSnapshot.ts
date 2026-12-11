export const miraDecks = {
  xl: { label: 'MiraBox XL', keys: 32, knobs: 0 },
  n4: { label: 'MiraBox N4', keys: 10, knobs: 4 },
} as const;
export type MiraModel = keyof typeof miraDecks;

export const geuttunDecks = [
  { id: 'geuttun-xl', legacyId: 'mirabox', label: '그뚠XL', controls: '키 32·40·50개' },
] as const;
export type GeuttunDeck = typeof geuttunDecks[number];
export const isRetiredDeck = (id: string | null) => id?.toLowerCase() === 'geuttun-n4' || id?.toLowerCase() === 'mirabox-n4';
export const findGeuttunDeck = (id: string | null) => geuttunDecks.find(deck => deck.id === id || deck.legacyId === id);

export const pcPanels = [
  { id: 'system', label: '시스템 정보' }, { id: 'clock', label: '시계·날씨·달력' },
  { id: 'usage', label: 'AI 사용량' },
  ...geuttunDecks,
  { id: 'market', label: '국내 증시' },
] as const;
export type PcPanel = typeof pcPanels[number]['id'];
export const isPcPanel = (value: unknown): value is PcPanel => pcPanels.some(panel => panel.id === value);
/**
 * 그뚠뎃(Windows) 위젯으로만 남은 패널. 그뚠웹 PC 위젯 프로그램(일반 브라우저)은 이 탭을 보여 주지 않고,
 * ?panel=로 열면 시스템 정보로 바꾼다. Windows 위젯 주소(/propig/desktop/pc-widgets)와 그뚠뎃 대시보드는 그대로 쓴다.
 */
export const windowsOnlyPcPanels: readonly PcPanel[] = ['market'];
export const webPcPanels = pcPanels.filter(panel => !windowsOnlyPcPanels.includes(panel.id));
type PcDrive = { letter: string; totalBytes: number; freeBytes: number };
type PcNetwork = { receiveBytesPerSecond: number; sendBytesPerSecond: number };
type PcHardware = {
  boardManufacturer: string | null;
  boardModel: string | null;
  memoryTypes: string[];
  memorySpeeds: number[];
  memoryModules: number | null;
  memoryInstalledBytes: number | null;
  memoryUsableBytes: number | null;
  memoryUsedBytes: number | null;
  cpuCores: number | null;
  cpuThreads: number | null;
  osBuild: number | null;
  osArchitecture: string | null;
};
export type PcSystem = {
  updatedAt: number;
  cpu: number | null;
  ram: number | null;
  swap: number | null;
  disk: number | null;
  cpuName: string | null;
  gpuName: string | null;
  drives?: PcDrive[];
  network?: PcNetwork | null;
  hardware?: PcHardware;
};
export type PcSensors = { updatedAt: number; cpuTemp: number | null; gpuTemp: number | null; gpu: number | null; cpuTempSource?: 'amd-ryzen' | 'firmware' | 'core-temp' };
type ProviderId = 'codex' | 'claude' | 'antigravity';
type ClaudeAuthStatus = 'connected' | 'signed-out' | 'unavailable' | 'checking';
type UsageSource = 'app' | 'log' | 'api' | 'api-expired' | 'statusline' | 'cli' | 'ide';
export type PcDay = { date: string; tokens: number | null };
export type PcLimitWindow = {
  id: string;
  remaining: number;
  resetsAt: number | null;
  minutes: number | null;
  model?: string;
  expired?: true;
};
type PcUsageProvider = {
  id: ProviderId;
  status: string;
  short: number | null;
  weekly: number | null;
  shortReset: number | null;
  weeklyReset: number | null;
  measuredAt: number | null;
  authStatus?: ClaudeAuthStatus;
  plan?: string;
  limits?: PcLimitWindow[];
  source?: UsageSource;
};
export type PcUsage = {
  updatedAt: number;
  providers: PcUsageProvider[];
  daily: PcDay[];
  claudeDaily?: PcDay[];
  resets: { granted: string; expires: string | null }[];
};
export type PcMiraBox = { updatedAt: number; profiles: number; pages: number; keys: number; slots: { index: number; label: string; runnable: boolean }[]; online: boolean | null; layoutId?: number | null };
export type LocalMiraKey = {
  index: number;
  kind: string;
  title: string | null;
  art: string | null;
  mode: 'local' | 'confirm' | 'hardware';
  unavailableReason: 'physical-only' | 'local-target-unavailable' | 'plugin-unavailable' | 'plugin-unsupported' | 'plugin-unresponsive' | null;
  state: 'running' | 'completed' | 'failed' | 'confirmation-needed' | null;
  detail?: string;
  accent?: string;
  group?: string;
  animation?: 'google' | 'youtube' | 'propig';
};
export type LocalMiraPage = { id: string; number: number };
export type LocalMiraProfile = { id: string; title: string | null; preferredPageId: string; pages: LocalMiraPage[] };
type LocalMiraLocation = { profileId: string; pageId: string };
type LocalMiraNavigation = {
  profiles: LocalMiraProfile[];
  deviceActive: LocalMiraLocation | null;
  selected: LocalMiraLocation | null;
  following: boolean;
};
type LocalMiraSettings = {
  syncDevice: boolean;
  monitorId: string | null;
  effectiveMonitorId: string | null;
  monitors: { id: string; label: string }[];
};
export type LocalMiraBox = {
  model: MiraModel;
  updatedAt: number;
  online: boolean | null;
  hasPage: boolean;
  layoutId: number | null;
  profileTitle: string | null;
  slots: LocalMiraKey[];
  navigation: LocalMiraNavigation | null;
  settings: LocalMiraSettings | null;
  syncRevision: string | null;
  status?: { codex: string | null; gitHub: string | null; gitHubFooter: string | null };
  unavailableReason: 'unsupported-device' | null;
};
export type PcShareItems = { system: boolean; usage: boolean; mirabox: boolean };

export function readPcShareItems(value: unknown): PcShareItems | null {
  const {system, usage, mirabox} = fields(value);
  return typeof system === 'boolean' && typeof usage === 'boolean' && (mirabox === undefined || typeof mirabox === 'boolean')
    ? {system, usage, mirabox: mirabox === true} : null;
}

export function readPcAlias(value: unknown): string | null {
  if (typeof value !== 'string') return null;
  const alias = value.trim();
  return alias && alias.length <= 32 && !/[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]/u.test(alias) ? alias : null;
}

export type PcSnapshot = { version: 1; source: 'windows' | 'legacy'; sampledAt: number; system: PcSystem; sensors: PcSensors | null; usage: PcUsage | null; mirabox: PcMiraBox | null; miraboxN4: PcMiraBox | null; alias?: string; sharedItems?: PcShareItems };

type Fields = Record<string, unknown>;
const fields = (value: unknown): Fields => value && typeof value === 'object' && !Array.isArray(value) ? value as Fields : {};
const rows = (value: unknown, max: number): Fields[] => Array.isArray(value) ? value.slice(0, max).map(fields) : [];
const num = (value: unknown, low: number, high: number) => typeof value === 'number' && Number.isFinite(value) && value >= low && value <= high ? value : null;
const pct = (value: unknown) => num(value, 0, 100);
const count = (value: unknown, max: number) => typeof value === 'number' && Number.isInteger(value) ? num(value, 0, max) : null;
const slotLabels = new Set(['Codex', 'Claude', 'Antigravity', 'GitHub', 'Gemini', '앱', '웹', '폴더', '프로필', '페이지', '동작', '단축키', '비활성', 'App', 'Website', 'Unavailable']);
const epoch = (value: unknown) => num(value, 1_000_000_000_000, 4_102_444_800_000);
const model = (value: unknown) => typeof value === 'string' && value.length <= 100 ? value : null;
const day = (value: unknown): value is string => typeof value === 'string' && /^\d{4}-\d{2}-\d{2}$/.test(value);
const dateLabel = (value: unknown) => typeof value === 'string' && /^(?:\d{4}-\d{2}-\d{2}|\d{2}\/\d{2})(?: \d{2}:\d{2})?$/.test(value) ? value : null;
const isProvider = (value: unknown): value is ProviderId => value === 'codex' || value === 'claude' || value === 'antigravity';

function readDrives(value: unknown): PcDrive[] {
  const drives = new Map<string, PcDrive>();
  for (const row of rows(value, 26)) {
    const { letter } = row;
    if (typeof letter !== 'string' || !/^[A-Z]:$/.test(letter) || drives.has(letter)) continue;
    const totalBytes = count(row.totalBytes, Number.MAX_SAFE_INTEGER);
    const freeBytes = count(row.freeBytes, Number.MAX_SAFE_INTEGER);
    if (!totalBytes || freeBytes === null || freeBytes > totalBytes) continue;
    drives.set(letter, { letter, totalBytes, freeBytes });
  }
  return [...drives.values()];
}

function readNetwork(value: unknown): PcNetwork | null {
  const network = fields(value);
  const receiveBytesPerSecond = num(network.receiveBytesPerSecond, 0, Number.MAX_SAFE_INTEGER);
  const sendBytesPerSecond = num(network.sendBytesPerSecond, 0, Number.MAX_SAFE_INTEGER);
  if (receiveBytesPerSecond === null || sendBytesPerSecond === null) return null;
  return { receiveBytesPerSecond, sendBytesPerSecond };
}

function hardwareLabel(value: unknown, max: number) {
  if (typeof value !== 'string') return null;
  const label = value.trim();
  return label && label.length <= max && !/\p{Cc}/u.test(label) ? label : null;
}

function localMiraId(value: unknown) {
  return typeof value === 'string' && /^[a-f0-9]{32}$/.test(value) ? value : null;
}

function readMiraNavigation(deck: Fields): LocalMiraNavigation | null {
  if (typeof deck.following !== 'boolean') return null;
  const profiles = new Map<string, LocalMiraProfile>();
  for (const row of rows(deck.profiles, 128)) {
    const id = localMiraId(row.id);
    if (!id || profiles.has(id)) continue;
    const pages = new Map<string, LocalMiraPage>();
    const numbers = new Set<number>();
    for (const page of rows(row.pages, 256)) {
      const id = localMiraId(page.id);
      const number = count(page.number, 256);
      if (!id || !number || pages.has(id) || numbers.has(number)) continue;
      numbers.add(number);
      pages.set(id, { id, number });
    }
    const ordered = [...pages.values()].sort((a, b) => a.number - b.number);
    if (!ordered.length) continue;
    const preferred = localMiraId(row.preferredPageId);
    profiles.set(id, { id, title: hardwareLabel(row.title, 96),
      preferredPageId: preferred && pages.has(preferred) ? preferred : ordered[0].id, pages: ordered });
  }
  const location = (value: unknown): LocalMiraLocation | null => {
    const row = fields(value);
    const profileId = localMiraId(row.profileId);
    const pageId = localMiraId(row.pageId);
    return profileId && pageId && profiles.get(profileId)?.pages.some(page => page.id === pageId) ? { profileId, pageId } : null;
  };
  const deviceActive = location(deck.deviceActive);
  const selected = location(deck.selected);
  const following = deck.following;
  return { profiles: [...profiles.values()], deviceActive, selected, following };
}

function readMiraSettings(value: unknown): LocalMiraSettings | null {
  const settings = fields(value);
  if (typeof settings.syncDevice !== 'boolean') return null;
  const monitors = new Map<string, string>();
  for (const row of rows(settings.monitors, 32)) {
    const id = localMiraId(row.id);
    const label = hardwareLabel(row.label, 64);
    if (id && label && !monitors.has(id)) monitors.set(id, label);
  }
  const monitorId = localMiraId(settings.monitorId);
  const effective = localMiraId(settings.effectiveMonitorId) ?? monitorId;
  return { syncDevice: settings.syncDevice, monitorId,
    effectiveMonitorId: effective && monitors.has(effective) ? effective : null,
    monitors: [...monitors].map(([id, label]) => ({ id, label })) };
}

// This decoder is only used on the authenticated native message. The shared snapshot
// decoder never passes through presentation data.
export function readLocalMiraBox(input: unknown, expectedModel?: MiraModel): LocalMiraBox | null {
  const deck = fields(input);
  const model = deck.model === undefined ? 'xl' : deck.model;
  if ((model !== 'xl' && model !== 'n4') || (expectedModel && model !== expectedModel)) return null;
  const {keys, knobs} = miraDecks[model];
  const updatedAt = epoch(deck.updatedAt);
  if (!updatedAt || typeof deck.hasPage !== 'boolean') return null;
  const online = typeof deck.online === 'boolean' ? deck.online : null;
  const navigation = readMiraNavigation(deck);
  const settings = readMiraSettings(deck.settings);
  if (!navigation && deck.following !== undefined) return null;
  const hasPage = deck.hasPage && (!navigation || !!navigation.selected);
  const followsActive = !navigation || (navigation.following && !!navigation.selected &&
    navigation.selected.profileId === navigation.deviceActive?.profileId && navigation.selected.pageId === navigation.deviceActive.pageId);
  const canRunPage = followsActive || (navigation?.following === false && settings?.syncDevice === false);
  const layoutId = hasPage && canRunPage && online !== false ? count(deck.layoutId, Number.MAX_SAFE_INTEGER) || null : null;
  const slots = new Map<number, LocalMiraKey>();
  if (hasPage) for (const key of rows(deck.slots, keys + knobs)) {
    const index = count(key.index, keys + knobs - 1);
    if (index === null || slots.has(index)) continue;
    const kind = index >= keys && key.kind === '노브' ? '노브'
      : typeof key.kind === 'string' && slotLabels.has(key.kind) ? key.kind : '동작';
    const art = typeof key.art === 'string' && key.art.length <= 19116 &&
      key.art.startsWith('iVBORw0KGgo') && key.art.length % 4 === 0 && /^[A-Za-z0-9+/]+={0,2}$/.test(key.art)
      ? 'data:image/png;base64,' + key.art : null;
    const knob = index >= keys;
    const plugin = !knob && (kind === 'GitHub' || kind === 'Codex');
    const problem = key.unavailableReason;
    const pluginProblem = plugin && (problem === 'plugin-unavailable' || problem === 'plugin-unsupported' || problem === 'plugin-unresponsive') ? problem : null;
    const mode = !knob && key.mode === 'local' && ['앱', '웹', '폴더'].includes(kind) ? 'local'
      : key.mode === 'confirm' && plugin && (pluginProblem === null || pluginProblem === 'plugin-unresponsive') ? 'confirm' : 'hardware';
    const unavailableReason = pluginProblem ?? (mode !== 'hardware' ? null :
      !knob && problem === 'local-target-unavailable' && (kind === '앱' || kind === '폴더') ? problem : 'physical-only');
    const state = plugin && (key.state === 'running' || key.state === 'completed' || key.state === 'failed' || key.state === 'confirmation-needed') ? key.state : null;
    const detail = plugin && (!pluginProblem || (kind === 'Codex' && pluginProblem === 'plugin-unresponsive')) ?
      hardwareLabel(key.detail, 72) : null;
    const animation = kind === '웹' && (key.animation === 'google' || key.animation === 'youtube' || key.animation === 'propig') ?
      key.animation : null;
    const accent = kind === 'Codex' && typeof key.accent === 'string' && /^#[0-9a-f]{6}$/i.test(key.accent) ? key.accent : null;
    const group = kind === 'Codex' ? hardwareLabel(key.group, 48) : null;
    slots.set(index, { index, kind, title: hardwareLabel(key.title, 96), art, mode, unavailableReason, state,
      ...(detail && { detail }), ...(animation && { animation }), ...(accent && { accent }), ...(group && { group }) });
  }
  const status = fields(deck.status);
  const hasCodex = [...slots.values()].some(key => key.kind === 'Codex' && (!key.unavailableReason || key.unavailableReason === 'plugin-unresponsive'));
  const hasGitHub = [...slots.values()].some(key => key.kind === 'GitHub' && !key.unavailableReason);
  const codex = hasCodex ? hardwareLabel(status.codex, 64) : null;
  const gitHub = hasGitHub ? hardwareLabel(status.gitHub, 180) : null;
  const gitHubFooter = hasGitHub ? hardwareLabel(status.gitHubFooter, 128) : null;
  return { model, updatedAt, online, hasPage, layoutId, profileTitle: hasPage ? hardwareLabel(deck.profileTitle, 96) : null,
    slots: [...slots.values()], navigation, settings,
    ...((codex || gitHub || gitHubFooter) && { status: { codex, gitHub, gitHubFooter } }),
    syncRevision: online === true && navigation?.deviceActive && settings ? localMiraId(deck.syncRevision) : null,
    unavailableReason: !hasPage && deck.unavailableReason === 'unsupported-device' ? deck.unavailableReason : null };
}

function readHardware(value: unknown): PcHardware | null {
  if (!value || typeof value !== 'object' || Array.isArray(value)) return null;
  const row = fields(value);
  const memoryTypes = Array.isArray(row.memoryTypes) ? row.memoryTypes.slice(0, 64).flatMap(value => {
    const type = hardwareLabel(value, 32);
    return type ? [type] : [];
  }) : [];
  const memorySpeeds = Array.isArray(row.memorySpeeds) ? row.memorySpeeds.slice(0, 64).flatMap(value => {
    const speed = count(value, 100_000);
    return speed ? [speed] : [];
  }) : [];
  const memoryUsableBytes = count(row.memoryUsableBytes, Number.MAX_SAFE_INTEGER) || null;
  return {
    boardManufacturer: hardwareLabel(row.boardManufacturer, 100),
    boardModel: hardwareLabel(row.boardModel, 100),
    memoryTypes: [...new Set(memoryTypes)],
    memorySpeeds: [...new Set(memorySpeeds)].sort((a, b) => a - b),
    memoryModules: count(row.memoryModules, 4096) || null,
    memoryInstalledBytes: count(row.memoryInstalledBytes, Number.MAX_SAFE_INTEGER) || null,
    memoryUsableBytes,
    memoryUsedBytes: memoryUsableBytes === null ? null : count(row.memoryUsedBytes, memoryUsableBytes),
    cpuCores: count(row.cpuCores, 65_536) || null,
    cpuThreads: count(row.cpuThreads, 65_536) || null,
    osBuild: count(row.osBuild, 1_000_000) || null,
    osArchitecture: hardwareLabel(row.osArchitecture, 16),
  };
}

function readClaudeDays(value: unknown): PcDay[] | undefined {
  if (!Array.isArray(value)) return undefined;
  const byDate = new Map<string, PcDay>();
  for (const row of rows(value, 31)) {
    if (!day(row.date)) continue;
    const time = Date.parse(row.date + 'T00:00:00Z');
    if (!Number.isFinite(time) || new Date(time).toISOString().slice(0, 10) !== row.date) continue;
    const tokens = count(row.tokens, Number.MAX_SAFE_INTEGER);
    if (byDate.get(row.date)?.tokens != null) continue;
    byDate.set(row.date, { date: row.date, tokens });
  }
  if (value.length && !byDate.size) return undefined;
  return [...byDate.values()].sort((first, second) => first.date.localeCompare(second.date)).slice(-7);
}

function isClaudeAuthStatus(value: unknown): value is ClaudeAuthStatus {
  return value === 'connected' || value === 'signed-out' || value === 'unavailable' || value === 'checking';
}

const usagePlans: Record<ProviderId, ReadonlySet<string>> = {
  codex: new Set(['ChatGPT Free', 'ChatGPT Go', 'ChatGPT Plus', 'ChatGPT Pro', 'ChatGPT Pro Lite', 'ChatGPT Pro Max', 'ChatGPT Team',
    'ChatGPT Business', 'ChatGPT Enterprise', 'ChatGPT Edu', 'ChatGPT Edu Plus', 'ChatGPT Edu Pro', 'API 키', '외부 공급자']),
  claude: new Set(['Claude Free', 'Claude Pro', 'Claude Max', 'Claude Max 5×', 'Claude Max 20×', 'Claude Team',
    'Claude Enterprise', 'API 키', '외부 공급자']),
  antigravity: new Set(['Google AI Free', 'Google AI Plus', 'Google AI Pro', 'Google AI Ultra', 'Antigravity Trial', 'Antigravity Enterprise']),
};
const usageSources: Record<ProviderId, readonly UsageSource[]> = {
  codex: ['app', 'log'],
  claude: ['api', 'api-expired', 'statusline'],
  antigravity: ['statusline', 'cli', 'ide'],
};

function readUsageLimits(value: unknown): PcLimitWindow[] | undefined {
  if (!Array.isArray(value)) return undefined;
  const limits = new Map<string, PcLimitWindow>();
  for (const row of rows(value, 24)) {
    const id = row.id;
    const remaining = pct(row.remaining);
    if (typeof id !== 'string' || !/^[A-Za-z0-9][A-Za-z0-9_.:-]{0,95}$/.test(id) || limits.has(id) || remaining === null) continue;
    const name = hardwareLabel(row.model, 64);
    const model = name && /^[\p{L}\p{N}][\p{L}\p{N} ._()+×-]*$/u.test(name) ? name : null;
    limits.set(id, {
      id, remaining, resetsAt: epoch(row.resetsAt), minutes: count(row.minutes, 366 * 24 * 60) || null,
      ...(model && { model }), ...(row.expired === true && { expired: true }),
    });
  }
  return [...limits.values()];
}

function readUsage(value: unknown, local: boolean): PcUsage | null {
  const u = fields(value), updatedAt = epoch(u.updatedAt);
  if (!updatedAt) return null;
  const claudeDaily = readClaudeDays(u.claudeDaily);
  const providers = rows(u.providers, 3).flatMap((p): PcUsageProvider[] => {
    if (!isProvider(p.id)) return [];
    const plan = local && typeof p.plan === 'string' && usagePlans[p.id].has(p.plan) ? p.plan : null;
    const source = local ? usageSources[p.id].find(source => source === p.source) : undefined;
    const limits = local ? readUsageLimits(p.limits) : undefined;
    return [{
      id: p.id, status: typeof p.status === 'string' && /^(OK|WAIT|LOGIN|INSTALL|IDE|NONE|BUSY|ERROR|MANUAL|STALE|SETUP)$/.test(p.status) ? p.status : 'ERROR',
      short: pct(p.short), weekly: pct(p.weekly), shortReset: epoch(p.shortReset), weeklyReset: epoch(p.weeklyReset), measuredAt: epoch(p.measuredAt),
      ...(p.id === 'claude' && isClaudeAuthStatus(p.authStatus) ? { authStatus: p.authStatus } : {}),
      ...(plan && { plan }), ...(source && { source }), ...(limits && { limits }),
    }];
  });
  return { updatedAt, providers, daily: rows(u.daily, 7).flatMap(d => day(d.date) ? [{date: d.date, tokens: num(d.tokens, 0, Number.MAX_SAFE_INTEGER)}] : []),
  resets: rows(u.resets, 16).flatMap(r => { const granted = dateLabel(r.granted); return granted ? [{ granted, expires: dateLabel(r.expires) }] : []; }),
  ...(claudeDaily === undefined ? {} : { claudeDaily }) };
}

function readSharedMiraBox(value: unknown, model: MiraModel): PcMiraBox | null {
  const m = fields(value);
  const updatedAt = epoch(m.updatedAt);
  const profiles = count(m.profiles, 4096), pages = count(m.pages, 4096), keys = count(m.keys, 65536);
  if (!updatedAt || profiles === null || pages === null || keys === null) return null;
  const spec = miraDecks[model];
  const capacity = spec.keys + spec.knobs;
  const slots = new Map<number, PcMiraBox['slots'][number]>();
  for (const slot of rows(m.slots, capacity)) {
    const index = count(slot.index, capacity - 1);
    if (index === null || slots.has(index)) continue;
    const kind = index >= spec.keys && slot.label === '노브' ? '노브'
      : typeof slot.label === 'string' && slotLabels.has(slot.label) ? slot.label : null;
    slots.set(index, { index, label: kind ?? '키 ' + (index + 1),
      runnable: index < spec.keys && slot.runnable === true && kind !== null && kind !== 'Codex' && kind !== 'GitHub' });
  }
  return { updatedAt, online: typeof m.online === 'boolean' ? m.online : null, profiles, pages, keys,
    layoutId: count(m.layoutId, Number.MAX_SAFE_INTEGER) || null, slots: [...slots.values()] };
}

export function readPcSnapshot(input: unknown, { localUsage = false }: { localUsage?: boolean } = {}): PcSnapshot | null {
  if (typeof input === 'string') {
    if (input.length > 32768) return null;
    try { input = JSON.parse(input); } catch { return null; }
  }
  const s = fields(input), sys = fields(s.system), sensors = fields(s.sensors);
  const sampledAt = epoch(s.sampledAt), systemAt = epoch(sys.updatedAt), sensorAt = epoch(sensors.updatedAt);
  if (s.version !== 1 || !sampledAt || !systemAt) return null;
  const standalone = s.source === 'windows';
  const hardware = standalone ? readHardware(sys.hardware) : null;
  const alias = standalone ? readPcAlias(s.alias) : null;
  const sharedItems = standalone ? readPcShareItems(s.sharedItems) : null;
  const readMira = standalone && sharedItems?.mirabox !== false;
  const cpuTemp = num(sensors.cpuTemp, -50, 180);
  const source = sensors.cpuTempSource;
  return { version: 1, source: standalone ? 'windows' : 'legacy', sampledAt, system: { updatedAt: systemAt, cpu: pct(sys.cpu), ram: pct(sys.ram),
    disk: pct(sys.disk), swap: pct(sys.swap), cpuName: model(sys.cpuName), gpuName: model(sys.gpuName),
    drives: standalone ? readDrives(sys.drives) : [], network: standalone ? readNetwork(sys.network) : null,
    ...(hardware && { hardware }) },
    sensors: standalone && sensorAt ? { updatedAt: sensorAt, cpuTemp, gpuTemp: num(sensors.gpuTemp, -50, 180), gpu: pct(sensors.gpu),
      ...(cpuTemp !== null && (source === 'amd-ryzen' || source === 'firmware' || source === 'core-temp')
        ? { cpuTempSource: source } : {}) } : null,
    mirabox: readMira ? readSharedMiraBox(s.mirabox, 'xl') : null,
    miraboxN4: readMira ? readSharedMiraBox(s.miraboxN4, 'n4') : null,
    usage: standalone ? readUsage(s.usage, localUsage) : null, ...(alias && {alias}), ...(sharedItems && {sharedItems}) };
}
