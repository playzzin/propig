import assert from 'node:assert/strict';
import test from 'node:test';
import { cleanupDeletedBranch, deployFailureSummary, ensurePreviewCapacity, previewChannelId, previewForPush } from './hosting-preview.mjs';

const branch = 'codex/cloud-ci-92d59c2';
const revision = '92d59c2f775df12bce6f066b5652ce838099c9fb';
const channel = 'branch-37bba18047288d01';
const site = 'propig-63524';
const endpoint = `https://firebasehosting.googleapis.com/v1beta1/sites/${site}/channels/${channel}`;
const event = { ref: branch, ref_type: 'branch', repository: { full_name: 'playzzin/propig' } };

test('channel IDs match existing preview deployments and preserve branch case', () => {
  assert.equal(previewChannelId(branch), channel);
  assert.notEqual(previewChannelId(branch.toUpperCase()), channel);
});

test('preview deploy uses only the current branch head', () => {
  assert.equal(previewForPush(branch, revision, (name) => {
    assert.equal(name, branch);
    return revision;
  }), channel);
  assert.equal(previewForPush(branch, revision, () => null), null);
  assert.equal(previewForPush(branch, revision, () => 'superseding-commit'), null);
});

test('cleanup ignores protected branches, other repos, ordinary branches, and tags', async () => {
  for (const payload of [
    { ...event, ref: 'main' },
    { ...event, ref: 'develop' },
    { ...event, ref: 'feature/example' },
    { ...event, ref: 'codex/' },
    { ...event, ref_type: 'tag' },
    { ...event, repository: { full_name: 'other/propig' } },
  ]) {
    const result = await cleanupDeletedBranch(payload, {
      site,
      readHead: () => assert.fail('An out-of-scope event must not read the branch'),
    });
    assert.match(result, /^Skipped:/);
  }
});

test('cleanup fails closed for a different Firebase site', async () => {
  await assert.rejects(cleanupDeletedBranch(event, {
    site: 'another-site',
    readHead: () => assert.fail('No remote or Hosting access with an unexpected site'),
  }), /does not match ProPig Hosting/);
});

test('cleanup leaves previews alone when a branch still exists or reappears during auth', async () => {
  const result = await cleanupDeletedBranch(event, {
    site,
    readHead: () => revision,
    getToken: () => assert.fail('Do not authenticate for an existing branch'),
  });
  assert.match(result, /still exists/);

  const states = [null, revision];
  const reappeared = await cleanupDeletedBranch(event, {
    site,
    readHead: () => states.shift(),
    getToken: () => 'mock-token',
    request: () => assert.fail('Do not delete the preview for a recreated branch'),
  });
  assert.match(reappeared, /recreated/);
  assert.equal(states.length, 0);
});

test('cleanup sends one exact Hosting DELETE and treats an absent channel as success', async () => {
  for (const status of [200, 404]) {
    const calls = [];
    const result = await cleanupDeletedBranch(event, {
      site,
      readHead: () => null,
      getToken: () => 'mock-token',
      request: async (url, options) => {
        calls.push([url, options.method, options.headers.Authorization, options.redirect]);
        return { status, ok: status === 200 };
      },
    });
    assert.deepEqual(calls, [[endpoint, 'DELETE', 'Bearer mock-token', 'error']]);
    assert.equal(result, status === 200
      ? `Deleted preview channel ${channel}.`
      : `Preview channel ${channel} was already absent.`);
  }
});

test('GitHub read failures cause no Hosting request and Firebase permission failures surface', async () => {
  await assert.rejects(cleanupDeletedBranch(event, {
    site,
    readHead: () => { throw new Error('GitHub unavailable'); },
    getToken: () => assert.fail('Do not authenticate without an authoritative branch read'),
  }), /GitHub unavailable/);
  await assert.rejects(cleanupDeletedBranch(event, {
    site,
    readHead: () => null,
    getToken: () => 'mock-token',
    request: async () => ({ status: 403, ok: false }),
  }), /HTTP 403/);
});

const target = previewChannelId('codex/current-preview');
const old = '2026-11-24T00:00:00Z';
const now = Date.parse('2026-11-29T00:00:00Z');
const candidate = {
  name: `sites/${site}/channels/${channel}`,
  updateTime: old,
  expireTime: '2026-11-30T00:00:00Z',
  url: `https://${site}--${channel}-abc.web.app`,
};
const merged = {
  state: 'closed',
  merged_at: old,
  head: { ref: branch, sha: revision, repo: { full_name: 'playzzin/propig' } },
  base: { ref: 'develop', repo: { full_name: 'playzzin/propig' } },
};
const full = [
  { name: `sites/${site}/channels/live` },
  candidate,
  ...Array.from({ length: 49 }, (_, index) => ({ name: `sites/${site}/channels/other-${index}` })),
];

function capacityFixture({
  channels = full,
  latest = channels,
  pulls = [merged],
  latestPulls = pulls,
  refs = [{ branch, head: revision }],
  readHead = () => revision,
  published = revision,
  isTargetCurrent = () => true,
  paginatedPulls = false,
} = {}) {
  const calls = [];
  let lists = 0;
  let prReads = 0;
  const run = () => ensurePreviewCapacity({ site, target, githubToken: 'test-github', isTargetCurrent }, {
    now,
    readBranches: () => refs,
    readHead,
    getToken: () => 'test-firebase',
    request: async (url, options) => {
      url = new URL(url);
      if (options.method === 'DELETE') {
        calls.push(['delete', url.href]);
        assert.equal(options.headers.Authorization, 'Bearer test-firebase');
        return Response.json({});
      }
      if (url.host === 'firebasehosting.googleapis.com') {
        assert.equal(options.headers.Authorization, 'Bearer test-firebase');
        calls.push(['list']);
        return Response.json({ channels: lists++ === 0 ? channels : latest });
      }
      if (url.host === 'api.github.com') {
        assert.equal(options.headers.Authorization, 'Bearer test-github');
        assert.equal(url.searchParams.get('head'), `playzzin:${branch}`);
        calls.push(['pulls']);
        return Response.json(prReads++ === 0 ? pulls : latestPulls, paginatedPulls ? { headers: { link: '<next>; rel="next"' } } : undefined);
      }
      assert.equal(url.href, `${candidate.url}/propig-preview-commit.txt`);
      assert.equal(options.headers, undefined);
      calls.push(['marker']);
      return new Response(published);
    },
  });
  return { calls, run };
}

test('an existing preview or a free slot requires no retirement', async () => {
  for (const channels of [full.slice(0, -1), [...full.slice(0, -1), { name: `sites/${site}/channels/${target}` }]]) {
    const fixture = capacityFixture({ channels });
    await fixture.run();
    assert.deepEqual(fixture.calls, [['list']]);
  }
});

test('a full site retires one verified old preview after rechecking the live inputs', async () => {
  const fixture = capacityFixture();
  await fixture.run();
  assert.deepEqual(fixture.calls, [['list'], ['pulls'], ['marker'], ['list'], ['pulls'], ['delete', endpoint]]);
});

test('a free slot appearing during verification avoids retiring a preview', async () => {
  const fixture = capacityFixture({ latest: full.slice(0, -1) });
  await fixture.run();
  assert.ok(!fixture.calls.some(([action]) => action === 'delete'));
});

test('a full site protects active, re-deployed, unverified, and recently merged previews', async () => {
  for (const data of [
    { pulls: [merged, { state: 'open' }] },
    { latestPulls: [merged, { state: 'open' }] },
    { paginatedPulls: true },
    { pulls: [{ ...merged, merged_at: new Date(now).toISOString() }] },
    { pulls: [{ ...merged, head: { ...merged.head, sha: 'moved' } }] },
    { readHead: () => 'moved' },
    { published: 'different-commit' },
    { refs: [] },
    { latest: [full[0], { ...candidate, updateTime: new Date(now).toISOString() }, ...full.slice(2)] },
  ]) {
    const fixture = capacityFixture(data);
    await assert.rejects(fixture.run(), /No old, merged preview was safe to retire/);
    assert.ok(!fixture.calls.some(([action]) => action === 'delete'));
  }
});

test('a superseded push cannot retire a preview', async () => {
  const fixture = capacityFixture({ isTargetCurrent: () => false });
  await assert.rejects(fixture.run(), /no longer matches the pushed branch head/);
  assert.ok(!fixture.calls.some(([action]) => action === 'delete'));
});

test('deploy errors surface the status and quota without echoing raw output', () => {
  assert.equal(deployFailureSummary('{"error":"HTTP Error: 429, Site X quota reached; sensitive detail"}'),
    'Firebase Hosting preview failed (HTTP 429). Firebase reported a quota limit.');
  assert.equal(deployFailureSummary('{"error":"HTTP Error: 403, raw details"}'), 'Firebase Hosting preview failed (HTTP 403).');
  assert.equal(deployFailureSummary('non-JSON'), 'Firebase Hosting preview failed.');
});
