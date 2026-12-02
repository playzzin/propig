// Traces the Firestore paths the 그뚠뎃 Windows app (apps/habit-windows, C#) reads and writes.
// The app builds REST names from a full URL (`.../databases/pppp/documents/users/{account}/pcWidgetDevices/{id}`),
// from a user-root property (`private string UserName => $"{database}/documents/users/{uid}";` then
// `$"{UserName}/{Receipts}/{client}"`), from Listen targets (`CollectionId = "stickyNotes"` or a constant),
// and from collection constants handed to helpers (`GetAsync(Receipts, client, ...)`).
// Every result carries file:line evidence. All of these use the `pppp` database.
import { readFileSync, readdirSync, statSync } from 'node:fs';
import path from 'node:path';

function csFiles(dir) {
  const out = [];
  for (const name of readdirSync(dir)) {
    const full = path.join(dir, name);
    if (/^(bin|obj|checks|node_modules)$/.test(name)) continue;
    if (statSync(full).isDirectory()) out.push(...csFiles(full));
    else if (name.endsWith('.cs')) out.push(full);
  }
  return out;
}

/** Turns "/a/{b}/c/{d}" into segments, resolving `{Constant}` and dropping anything after a query or verb. */
function segments(rest, consts) {
  const out = [];
  for (const raw of rest.split('/')) {
    if (!raw) continue;
    const expression = /^\{([^{}]+)\}$/.exec(raw);
    if (expression) {
      const name = expression[1].trim();
      out.push(consts.has(name) ? consts.get(name) : '{id}');
    } else if (/^[A-Za-z_][\w-]*$/.test(raw)) {
      out.push(raw);
    } else {
      break;
    }
  }
  return out;
}

/**
 * users/{uid}/a/{id}/b/{id}: every document position after the user becomes {id}, and a collection
 * reference gets a trailing {id}. Returns null when a collection name could not be resolved.
 */
function userTemplate(rest) {
  const parts = rest.map((segment, index) => (index % 2 === 1 ? '{id}' : segment));
  if (parts.some((segment, index) => index % 2 === 0 && segment.startsWith('{'))) return null;
  if (parts.length % 2 === 1) parts.push('{id}');
  return ['users', '{uid}', ...parts].join('/');
}

/** The path text right after an interpolation: "/a/{b:N}/c" up to a quote, query, verb (":commit") or space. */
function restAfter(text) {
  return /^((?:\/(?:\{[^{}]*\}|[^"?:\s/{}])+)*)/.exec(text)?.[1] ?? '';
}

export function traceWindowsPaths(root) {
  const found = new Map();
  const add = (template, evidence) => {
    if (!template) return;
    const entry = found.get(template) ?? { template, database: 'pppp', evidence: new Set() };
    entry.evidence.add(evidence);
    found.set(template, entry);
  };

  for (const file of csFiles(path.join(root, 'apps/habit-windows'))) {
    const rel = path.relative(root, file).split(path.sep).join('/');
    const text = readFileSync(file, 'utf8');
    const lines = text.split(/\r?\n/);
    const consts = new Map();
    for (const match of text.matchAll(/const string (\w+) = "([A-Za-z][\w-]*)"/g)) consts.set(match[1], match[2]);
    const roots = new Set();
    for (const match of text.matchAll(/(\w+)\s*=>\s*\$"[^"]*documents\/users\/\{[^"]*\}"/g)) roots.add(match[1]);

    // Local variables holding a path under the user: var devicePath = $".../documents/users/{a}/devices/{b}";
    const prefixes = new Map();
    for (const rootName of roots) prefixes.set(rootName, []);

    lines.forEach((line, index) => {
      const at = `${rel}:${index + 1}`;
      // Full names: .../documents/users/{account expression}/rest
      const full = line.indexOf('documents/users/{');
      if (full >= 0) {
        let depth = 0;
        let end = full + 'documents/users/'.length;
        for (; end < line.length; end += 1) {
          if (line[end] === '{') depth += 1;
          if (line[end] === '}') { depth -= 1; if (depth === 0) { end += 1; break; } }
        }
        const parts = segments(restAfter(line.slice(end)), consts);
        if (parts.length) add(userTemplate(parts), at);
        const local = /\b(?:var|string)\s+(\w+)\s*=\s*\$"/.exec(line);
        if (local && parts.length) prefixes.set(local[1], parts);
      }
      for (const [name, base] of prefixes) {
        // $"{UserName}/{Receipts}/{client}" or $"{devicePath}/widgets/{widget.Id}"
        for (const match of line.matchAll(new RegExp(`\\{${name}\\}((?:/(?:\\{[^{}]*\\}|[^"?:\\s/{}])+)+)`, 'g'))) {
          const parts = segments(match[1], consts);
          if (parts.length) add(userTemplate([...base, ...parts]), at);
        }
        // UserUrl + "/stickyNotes/" + id, device + "/widgets?pageSize=100"
        for (const match of line.matchAll(new RegExp(`\\b${name}\\s*\\+\\s*"/([A-Za-z][\\w-]*)`, 'g'))) {
          add(userTemplate([...base, match[1]]), at);
        }
      }
      // Listen targets under the user document.
      for (const match of line.matchAll(/CollectionId\s*=\s*(?:"([A-Za-z][\w-]*)"|(\w+))/g)) {
        const name = match[1] ?? consts.get(match[2]);
        if (name) add(userTemplate([name, '{id}']), at);
      }
      // Collection constants passed to user-root helpers or chosen by a condition.
      if (roots.size) {
        for (const [name, value] of consts) {
          if (new RegExp(`\\(\\s*${name}\\s*,`).test(line) || new RegExp(`\\?\\s*${name}\\s*:|:\\s*${name}\\s*;`).test(line)) {
            add(userTemplate([value, '{id}']), at);
          }
        }
      }
    });
  }
  return [...found.values()]
    .map(entry => ({ template: entry.template, database: entry.database, evidence: [...entry.evidence].sort() }))
    .sort((a, b) => a.template.localeCompare(b.template));
}
