// Isolated Chrome for Testing only. The origin is intercepted before any page is loaded.
// No user Chrome profiles, real Music requests, speakers or installed apps are involved.
import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { mkdtempSync, mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { join, dirname, resolve } from 'node:path';
import { tmpdir } from 'node:os';
const { chromium } = createRequire(import.meta.url)('playwright-core');
const origin = 'https://music.youtube.com';
const wave = Buffer.alloc(44 + 16000, 128);
wave.write('RIFF'); wave.writeUInt32LE(wave.length - 8, 4); wave.write('WAVEfmt ', 8);
wave.writeUInt32LE(16, 16); wave.writeUInt16LE(1, 20); wave.writeUInt16LE(1, 22);
wave.writeUInt32LE(8000, 24); wave.writeUInt32LE(8000, 28); wave.writeUInt16LE(1, 32);
wave.writeUInt16LE(8, 34); wave.write('data', 36); wave.writeUInt32LE(wave.length - 44, 40);
const document = '<body><audio src="data:audio/wav;base64,' + wave.toString('base64') + '"></audio>' +
  '<button>Play</button><output></output><script>' +
  'let a=document.querySelector("audio"),o=document.querySelector("output");' +
  'function play(){a.play().then(()=>{a.ontimeupdate=()=>{if(a.currentTime>0.1){a.pause();o.textContent="advanced"}}},e=>o.textContent=e.name)}' +
  'document.querySelector("button").onclick=play;play()</script></body>';
for (const setting of process.argv.includes('--default-only') ? ['default'] : ['default','allow']) {
  const dir = mkdtempSync(join(tmpdir(), 'edge-sound-'));
  let session;
  try {
    if (setting === 'allow') {
      mkdirSync(join(dir, 'Default'));
      writeFileSync(join(dir, 'Default', 'Preferences'), JSON.stringify({ profile: { content_settings: {
        exceptions: { sound: { [origin + ':443,*']: { setting: 1 } } }
      } } }));
    }
    session = await chromium.launchPersistentContext(dir, {
      headless: true, ...(process.env.EDGE_TEST_CHROMIUM ? { executablePath: process.env.EDGE_TEST_CHROMIUM } : {channel: 'chromium'}),
      serviceWorkers: 'block', args: ['--mute-audio', '--disable-background-networking']
    });
    await session.route('**/*', route => route.request().url() === origin + '/' ?
      route.fulfill({ contentType: 'text/html', body: document }) : route.abort());
    const p = session.pages()[0];
    await p.goto(origin + '/');
    const output = p.locator('output');
    await output.waitFor({ state: 'visible', timeout: 6000 });
    const first = await output.textContent();
    assert.equal(first, setting === 'default' ? 'NotAllowedError' : 'advanced');
    console.log(session.browser()?.version(), setting, first);
    if (first === 'NotAllowedError') {
      await p.getByText('Play', { exact: true }).click();
      await p.getByText('advanced', { exact: true }).waitFor({ timeout: 4500 });
      console.log('one click advanced');
    }
  } finally {
    await session?.close();
    if (dirname(dir) === resolve(tmpdir()) && /^edge-sound-[\w-]+$/.test(dir.slice(dirname(dir).length + 1))) {
      rmSync(dir, { recursive: true, force: true });
    }
  }
}
