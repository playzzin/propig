// Classic MV3 worker. IndexedDB is origin-local, available without extra permissions.
globalThis.edgeCatalog = (() => {
  let database;
  async function transaction(scope, value) {
    if ((scope!=='roles' && !/^[a-f0-9]{64}$/.test(scope)) || !globalThis.indexedDB) return;
    database ||= new Promise((resolve, reject) => {
      const open = indexedDB.open('edge-library-v1', 1);
      open.onupgradeneeded = () => open.result.createObjectStore('catalog');
      open.onsuccess = () => resolve(open.result);
      open.onerror = () => reject(open.error);
    });
    const db = await database;
    return new Promise((resolve, reject) => {
      const tx = db.transaction('catalog', value ? 'readwrite' : 'readonly');
      const shelf = tx.objectStore('catalog');
      const op = value ? shelf.put(value, scope) : shelf.get(scope);
      tx.oncomplete = () => resolve(op.result);
      tx.onabort = () => reject(tx.error);
    });
  }
  const art = src => typeof src === 'string' && /^https:\/\/(?:lh3\.googleusercontent\.com|i\.ytimg\.com|yt3\.ggpht\.com|yt3\.googleusercontent\.com)\//.test(src)
    ? src.split(/[?#]/)[0].slice(0, 1500) : '';
  function snapshot(data) {
    if (!data?.rows) return;
    const rows = data.rows.map(({ id, title, artist, art: image, savedSongs, kind, group, video, list }) => ({
      id, title, artist, kind, group, video, list, art: art(image),
      savedSongs: savedSongs?.map(({ video, title, artist, duration, list, art: cover, disabled }) => ({
        video, title, artist, duration, list, art: art(cover), disabled
      }))
    }));
    return { rows, time: data.time, partial: !!data.partial, standalone: !!data.standalone };
  }
  return {
    roles: entries => transaction('roles',entries).catch(()=>undefined),
    load: scope => transaction(scope).catch(() => undefined),
    save(scope, albums, lists, recent, extra = {}) {
      if (!/^[a-f0-9]{64}$/.test(scope)) return;
      return transaction(scope, { albums: snapshot(albums), lists: snapshot(lists), recent: recent.slice(0, 12),
        history: extra.history.slice(0,12), suggestions: snapshot(extra.suggestions),
        mappings: [...extra.mappings].slice(-500), recentRows:snapshot({rows:extra.recentRows}) })
        .catch(() => undefined);
    }
  };
})();
