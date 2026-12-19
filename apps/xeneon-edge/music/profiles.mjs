import { existsSync, mkdirSync, readFileSync, renameSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { randomUUID } from 'node:crypto';

const idPattern = /^(?:MPRE|OLAK5uy|PL)[\w-]{4,130}$/;
// Accept only small, re-encoded JPEGs. No filenames, remote URLs or SVG markup.
function isPhoto(value) {
  if (typeof value !== 'string' || value.length > 146000 ||
      !/^data:image\/jpeg;base64,\/9j\/[A-Za-z0-9+/]+={0,2}$/.test(value)) return false;
  const bytes = Buffer.from(value.split(',')[1], 'base64');
  return bytes.length >= 80 && bytes.at(-2) === 255 && bytes.at(-1) === 217;
}

export function createProfiles(directory) {
  const file = directory && join(directory, 'profiles.json');
  const prefFile = directory && join(directory, 'preferences.json');
  let prefs;
  const listId = value => typeof value === 'string' && /^PL[\w-]{8,120}$/.test(value);
  function preferences({ allowLyrics, recent }) {
    if (!prefs) {
      const data = prefFile && existsSync(prefFile) ? JSON.parse(readFileSync(prefFile, 'utf8')) : {};
      prefs = { allowLyrics: data.allowLyrics === true, recent: listId(data.recent) ? data.recent : '' };
    }
    if (allowLyrics === undefined && recent === undefined) return prefs;
    if ((allowLyrics !== undefined && typeof allowLyrics !== 'boolean') ||
        (recent !== undefined && recent !== '' && !listId(recent))) return { error: 'invalid' };
    const next = { allowLyrics: allowLyrics ?? prefs.allowLyrics, recent: recent ?? prefs.recent };
    if (prefFile) {
      mkdirSync(directory, { recursive: true });
      writeFileSync(prefFile + '.tmp', JSON.stringify(next), { mode: 0o600 });
      renameSync(prefFile + '.tmp', prefFile);
    }
    prefs = next;
    return prefs;
  }
  let entries;
  function load() {
    if (entries) return;
    const data = file && existsSync(file) ? JSON.parse(readFileSync(file, 'utf8')) : [];
    if (!Array.isArray(data) || data.length > 100 || data.some(row => !idPattern.test(row.id) ||
        typeof row.pinned !== 'boolean' || typeof row.version !== 'string' || (row.photo && !isPhoto(row.photo)))) {
      throw new Error('Profile data is invalid');
    }
    entries = new Map(data.map(row => [row.id, row]));
  }
  const list = () => ({ items: [...entries.values()].map(({ id, version, pinned, photo }) =>
    ({ id, version, pinned, hasPhoto: !!photo })) });
  const handle = ({ action, id, version, pinned, photo, allowLyrics, recent }) => {
    if (action === 'preferences') return preferences({ allowLyrics, recent });
    load();
    if (action === 'list') return list();
    if (typeof id !== 'string' || !idPattern.test(id)) return { error: 'invalid' };
    const prior = entries.get(id);
    if (action === 'get') return { version: prior?.version || '', photo: prior?.photo || '', pinned: !!prior?.pinned };
    if (action !== 'save' || typeof pinned !== 'boolean' || (photo !== '' && !isPhoto(photo))) return { error: 'invalid' };
    if ((prior?.version || '') !== version) return { error: 'conflict' };
    const next = new Map(entries);
    next.delete(id);
    if (pinned || photo) next.set(id, { id, version: randomUUID(), pinned, photo });
    if (next.size > 100) return { error: 'limit' };
    if (file) {
      mkdirSync(directory, { recursive: true });
      const tmp = file + '.tmp';
      writeFileSync(tmp, JSON.stringify([...next.values()]), { mode: 0o600 });
      renameSync(tmp, file);
    }
    entries = next;
    return list();
  };
  handle.forAccount = fingerprint => createProfiles(directory && /^[a-f0-9]{64}$/.test(fingerprint) ?
    join(directory, 'accounts', fingerprint) : undefined);
  return handle;
}
