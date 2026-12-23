import { isEgg, stops, type EggId } from './tourData';

export const storageKey = 'propig.corp.tour.v1';
type Progress = {
  found: readonly EggId[];
  clues: readonly EggId[];
  coffee: 'idle' | 'pending' | 'spent';
};
type Surface = 'book' | 'roof' | 'short' | null;
type Tour = Progress & {
  surface: Surface;
  active: EggId | null;
  detail: string;
  mark: 'stamp' | 'star' | null;
  paused: boolean;
  resetVersion: number;
};

const empty: Progress = { found: [], clues: [], coffee: 'idle' };
const closed = { surface: null, active: null, detail: '', mark: null, paused: false } as const;
const initial: Tour = { ...empty, ...closed, resetVersion: 0 };

function ids(input: unknown): EggId[] {
  return Array.isArray(input) ? Array.from(new Set(input.filter(isEgg))) : [];
}

export function parseProgress(raw: string | null): Progress {
  if (!raw || raw.length > 4096) return empty;
  try {
    const record = JSON.parse(raw);
    return {
      found: ids(record.found),
      clues: ids(record.clues).filter(id => id.endsWith('B')),
      coffee: record.coffee === 'pending' || record.coffee === 'spent' ? record.coffee : 'idle',
    };
  } catch {
    return empty;
  }
}

let snapshot = initial;
let hydrated = false;
const listeners = new Set<() => void>();

export function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

export const serverSnapshot = () => initial;
export function readTour() {
  if (!hydrated && typeof window !== 'undefined') {
    hydrated = true;
    try {
      snapshot = { ...initial, ...parseProgress(window.sessionStorage.getItem(storageKey)) };
    } catch { /* The in-memory visit still works if storage is denied. */ }
  }
  return snapshot;
}

function update(change: Partial<Tour>, persist = false) {
  snapshot = { ...readTour(), ...change };
  if (persist) {
    // Never serialize the active page, job, product, form contents or a replay request.
    const { found, clues, coffee } = snapshot;
    try { window.sessionStorage.setItem(storageKey, JSON.stringify({ found, clues, coffee })); }
    catch { /* Quota and privacy settings do not interrupt the visit. */ }
  }
  listeners.forEach(listener => listener());
}

export function rememberClue(id: EggId) {
  const { clues } = readTour();
  if (id.endsWith('B') && !clues.includes(id)) update({ clues: [...clues, id] }, true);
}

export function startShort(id: EggId, detail = '') {
  if (!isEgg(id) || readTour().active) return;
  update({ surface: 'short', paused: true, active: id, mark: null, detail });
}

// Invoked by the painted frame, never by a cue, its automatic reveal or a prefetch.
export function stampFrame(id: EggId) {
  const { active, found } = readTour();
  if (active !== id || found.includes(id)) return;
  const mark = found.some(value => value.slice(0, 2) === id.slice(0, 2)) ? 'star' : 'stamp';
  update({ found: [...found, id], mark }, true);
}

export function showTour(surface: 'book' | 'roof') {
  update({ ...closed, surface, paused: true });
}

export function closeTour() {
  if (readTour().surface) update(closed);
}

export function coffeeAtDesk(cups: number) {
  const { coffee } = readTour();
  if (cups === 6 && coffee === 'idle') update({ coffee: 'pending' }, true);
  if (cups === 0 && coffee === 'pending') update({ coffee: 'idle' }, true);
}

export function takeCoffeeStamp() {
  const { coffee, paused } = readTour();
  if (coffee !== 'pending' || paused || document.hidden) return false;
  update({ coffee: 'spent' }, true);
  return true;
}

type Destination = 'erp' | 'staff' | 'jobs';
let transfer: { to: Destination; until: number; color: string } | null = null;
let replay: EggId | null = null;

export function markTransfer(to: Destination, color = '#ffda76') {
  // Only carry the trim of the paper ticket. No job inference or URL changes.
  transfer = { to, until: Date.now() + 15000, color };
}

export function acceptTransfer(to: Destination) {
  if (transfer?.to !== to || transfer.until < Date.now()) return null;
  const color = transfer.color;
  transfer = null;
  return color;
}

export function requestReplay(id: EggId) {
  if (readTour().found.includes(id)) replay = id;
}

export function enterRoute(path: string) {
  const requested = replay;
  replay = null;
  closeTour();
  if (requested && stops.some(s => s.path === path && requested.startsWith(s.key))) startShort(requested);
}

export function resetTour() {
  transfer = null;
  replay = null;
  try { window.sessionStorage.removeItem(storageKey); } catch { /* memory-only */ }
  update({ ...initial, resetVersion: readTour().resetVersion + 1 });
}
