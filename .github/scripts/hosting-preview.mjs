import { spawnSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { appendFileSync, readFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';

const repository = 'playzzin/propig';
const previewSite = 'propig-63524';
const previewLimit = 50;
const day = 24 * 60 * 60 * 1000;

export function previewChannelId(branch) {
  const hash = createHash('sha256').update(branch, 'utf8').digest('hex');
  return `branch-${hash.slice(0, 16)}`;
}

function remoteBranchHead(branch) {
  const ref = `refs/heads/${branch}`;
  const result = spawnSync(
    'git',
    ['ls-remote', '--exit-code', '--refs', `https://github.com/${repository}.git`, ref],
    { encoding: 'utf8', timeout: 30_000 },
  );

  if (result.status === 2) return null;
  if (result.status !== 0) throw new Error('Unable to verify the branch on GitHub.');

  const [head, matchedRef] = result.stdout.trim().split('\t');
  if (matchedRef !== ref || !/^[a-f0-9]{40}$/.test(head)) {
    throw new Error('GitHub returned an unexpected branch ref.');
  }
  return head;
}

function remoteBranches() {
  const result = spawnSync(
    'git',
    ['ls-remote', '--refs', '--heads', `https://github.com/${repository}.git`],
    { encoding: 'utf8', timeout: 30_000 },
  );
  if (result.status !== 0 || !result.stdout.trim()) throw new Error('Unable to list GitHub branches.');
  return result.stdout.trim().split(/\r?\n/).map(line => {
    const match = /^([a-f0-9]{40})\trefs\/heads\/(.+)$/.exec(line);
    if (!match) throw new Error('GitHub returned an unexpected branch ref.');
    return { branch: match[2], head: match[1] };
  });
}

export function previewForPush(branch, revision, readHead = remoteBranchHead) {
  return readHead(branch) === revision ? previewChannelId(branch) : null;
}

function accessToken() {
  if (!process.env.CLOUDSDK_AUTH_CREDENTIAL_FILE_OVERRIDE) {
    throw new Error('Firebase Hosting credentials were not configured.');
  }

  const result = spawnSync(
    'gcloud',
    ['auth', 'print-access-token', '--quiet'],
    { encoding: 'utf8', timeout: 30_000, stdio: ['ignore', 'pipe', 'ignore'] },
  );
  const token = result.stdout?.trim();
  if (result.status !== 0 || !token) {
    throw new Error('Unable to obtain a Firebase Hosting access token.');
  }
  return token;
}

function firebaseChannels(site) {
  return `https://firebasehosting.googleapis.com/v1beta1/sites/${site}/channels`;
}

async function removePreview(site, channel, token, request) {
  const response = await request(`${firebaseChannels(site)}/${channel}`, {
    method: 'DELETE',
    headers: { Authorization: `Bearer ${token}` },
    redirect: 'error',
    signal: AbortSignal.timeout(20_000),
  });
  if (response.status === 404) return `Preview channel ${channel} was already absent.`;
  if (!response.ok) throw new Error(`Firebase Hosting returned HTTP ${response.status} for ${channel}.`);
  return `Deleted preview channel ${channel}.`;
}

function channelId(channel) {
  return typeof channel.name === 'string' ? channel.name.split('/').at(-1) : '';
}

function publishedRevisionUrl(site, channel) {
  if (typeof channel.url !== 'string') return null;
  const id = channelId(channel);
  let url;
  try { url = new URL(channel.url); } catch { return null; }
  if (url.protocol !== 'https:' || url.username || url.password ||
      !new RegExp(`^${site}--${id}-[a-z0-9]+\\.web\\.app$`).test(url.host)) return null;
  return new URL('/propig-preview-commit.txt', url).href;
}

function ageIsAtLeast(value, cutoff) {
  const timestamp = Date.parse(value);
  return Number.isFinite(timestamp) && timestamp <= cutoff;
}

async function mergedBranchHead(branch, head, cutoff, token, request) {
  const url = new URL(`https://api.github.com/repos/${repository}/pulls`);
  url.search = new URLSearchParams({ state: 'all', head: `playzzin:${branch}`, per_page: '100' });
  const response = await request(url, {
    headers: { Authorization: `Bearer ${token}`, Accept: 'application/vnd.github+json' },
    redirect: 'error',
    signal: AbortSignal.timeout(20_000),
  });
  if (!response.ok) throw new Error(`Could not verify merged PRs. GitHub returned HTTP ${response.status}.`);
  const pulls = await response.json();
  if (!Array.isArray(pulls) || response.headers.get('link')?.includes('rel="next"')) return false;
  if (pulls.some(pr => pr.state === 'open')) return false;
  return pulls.some(pr =>
    pr.state === 'closed' && ageIsAtLeast(pr.merged_at, cutoff) &&
    pr.head?.ref === branch && pr.head.sha === head && pr.head.repo?.full_name === repository &&
    ['develop', 'main'].includes(pr.base?.ref) && pr.base.repo?.full_name === repository,
  );
}

async function listPreviews(site, token, request) {
  const channels = [];
  const seen = new Set();
  let page;
  do {
    if (seen.has(page)) throw new Error('Firebase Hosting returned a repeated page token.');
    seen.add(page);
    const url = new URL(firebaseChannels(site));
    url.searchParams.set('pageSize', '100');
    if (page) url.searchParams.set('pageToken', page);
    const response = await request(url, {
      headers: { Authorization: `Bearer ${token}` },
      redirect: 'error',
      signal: AbortSignal.timeout(20_000),
    });
    if (!response.ok) throw new Error(`Could not list preview channels. Firebase Hosting returned HTTP ${response.status}.`);
    const data = await response.json();
    if (!Array.isArray(data.channels)) throw new Error('Unexpected Firebase Hosting channel list.');
    channels.push(...data.channels);
    page = data.nextPageToken;
  } while (page);
  return channels.filter(channel => channelId(channel) !== 'live');
}

export async function ensurePreviewCapacity(
  { site, target, githubToken, isTargetCurrent = () => true },
  { readBranches = remoteBranches, readHead = remoteBranchHead, getToken = accessToken, request = fetch, now = Date.now() } = {},
) {
  if (site !== previewSite || !/^branch-[a-f0-9]{16}$/.test(target)) {
    throw new Error('Expected a ProPig Hosting preview channel.');
  }
  const token = getToken();
  const hasCapacity = previews => previews.length < previewLimit || previews.some(channel => channelId(channel) === target);
  const previews = await listPreviews(site, token, request);
  if (hasCapacity(previews)) return;
  if (!githubToken) throw new Error('GitHub credentials are required to verify merged preview branches.');

  const cutoff = now - day;
  const refs = new Map(readBranches()
    .filter(({ branch }) => branch.startsWith('codex/') && branch !== 'codex/')
    .map(ref => [previewChannelId(ref.branch), ref]));
  previews.sort((left, right) => Date.parse(left.expireTime) - Date.parse(right.expireTime));
  for (const channel of previews) {
    const id = channelId(channel);
    const ref = refs.get(id);
    if (!ref || !ageIsAtLeast(channel.updateTime, cutoff)) continue;
    const marker = publishedRevisionUrl(site, channel);
    if (!marker || !await mergedBranchHead(ref.branch, ref.head, cutoff, githubToken, request)) continue;
    const response = await request(marker, { redirect: 'error', signal: AbortSignal.timeout(15_000) });
    if (!response.ok || (await response.text()).trim() !== ref.head) continue;

    const latest = await listPreviews(site, token, request);
    if (hasCapacity(latest)) return;
    const current = latest.find(channel => channelId(channel) === id);
    if (!current || current.updateTime !== channel.updateTime || current.url !== channel.url ||
        !await mergedBranchHead(ref.branch, ref.head, cutoff, githubToken, request) || readHead(ref.branch) !== ref.head) continue;
    if (!isTargetCurrent()) throw new Error('The selected preview no longer matches the pushed branch head.');
    console.log(await removePreview(site, id, token, request));
    return;
  }
  throw new Error('All 50 Firebase Hosting preview slots are in use. No old, merged preview was safe to retire.');
}

export function deployFailureSummary(output) {
  let error;
  try { error = JSON.parse(output).error; } catch { /* The CLI may exit before writing JSON. */ }
  const message = typeof error === 'string' ? error : typeof error?.message === 'string' ? error.message : '';
  const http = /\bHTTP(?: Error:)? ([45]\d\d)\b/i.exec(message)?.[1];
  const prefix = http ? `Firebase Hosting preview failed (HTTP ${http}).` : 'Firebase Hosting preview failed.';
  return /quota|rate limit/i.test(message) ? `${prefix} Firebase reported a quota limit.` : prefix;
}

export async function cleanupDeletedBranch(
  event,
  { site, readHead = remoteBranchHead, getToken = accessToken, request = fetch },
) {
  const branch = event.ref;
  if (
    event.repository?.full_name !== repository ||
    event.ref_type !== 'branch' ||
    typeof branch !== 'string' ||
    !branch.startsWith('codex/') ||
    branch === 'codex/'
  ) {
    return 'Skipped: the event does not identify a ProPig Codex branch.';
  }
  if (site !== previewSite) throw new Error('The configured site does not match ProPig Hosting.');

  if (readHead(branch) !== null) return 'Skipped: the GitHub branch still exists.';
  const token = getToken();
  // Authentication may take time. Recheck the ref just before touching Hosting.
  if (readHead(branch) !== null) return 'Skipped: the GitHub branch was recreated.';

  return removePreview(site, previewChannelId(branch), token, request);
}

async function run(command, env) {
  if (command === 'prepare-deploy') {
    const channel = previewForPush(env.GITHUB_REF_NAME, env.GITHUB_SHA);
    if (channel === null) {
      console.log('Skipped: the pushed commit is no longer the GitHub branch head.');
      return;
    }
    appendFileSync(env.GITHUB_OUTPUT, `channel=${channel}\n`);
    return;
  }
  if (command === 'cleanup' && env.GITHUB_EVENT_NAME === 'delete') {
    const event = JSON.parse(readFileSync(env.GITHUB_EVENT_PATH, 'utf8'));
    console.log(await cleanupDeletedBranch(event, { site: env.FIREBASE_PROJECT_ID }));
    return;
  }
  if (command === 'ensure-capacity' && env.GITHUB_EVENT_NAME === 'push' && env.GITHUB_REPOSITORY === repository) {
    const isTargetCurrent = () => previewForPush(env.GITHUB_REF_NAME, env.GITHUB_SHA) === env.PREVIEW_CHANNEL;
    if (!isTargetCurrent()) {
      throw new Error('The selected preview no longer matches the pushed branch head.');
    }
    await ensurePreviewCapacity({ site: env.FIREBASE_PROJECT_ID, target: env.PREVIEW_CHANNEL, githubToken: env.GH_TOKEN, isTargetCurrent });
    return;
  }
  if (command === 'report-deploy-error') {
    const file = `${env.RUNNER_TEMP}/preview-result.json`;
    let output = '';
    try { output = readFileSync(file, 'utf8'); } catch { /* The CLI produced no result file. */ }
    console.error(`::error::${deployFailureSummary(output)}`);
    return;
  }
  throw new Error('Unexpected Firebase Hosting preview command or GitHub event.');
}

if (import.meta.url === pathToFileURL(process.argv[1] ?? '').href) {
  try {
    await run(process.argv[2], process.env);
  } catch (error) {
    console.error(error.message);
    process.exitCode = 1;
  }
}
