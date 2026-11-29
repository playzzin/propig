import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { mkdir, readFile } from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright-core';

const root = path.resolve(import.meta.dirname, '..');
const output = path.resolve(process.env.RESELLER_RENDER_DIR ?? path.join(root, 'public/videos/corp'));
const ffmpeg = process.env.FFMPEG_PATH ?? 'ffmpeg';
const browser = await chromium.launch({
  ...(process.env.CHROME_PATH ? { executablePath: process.env.CHROME_PATH } : {}),
  headless: true,
  args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader'],
});

try {
  await mkdir(output, { recursive: true });
  const page = await browser.newPage({ viewport: { width: 768, height: 512 } });
  await page.setContent('<canvas width="768" height="512"></canvas>');
  const composition = await readFile(path.join(import.meta.dirname, 'product-reseller-composition.js'), 'utf8');
  await page.addScriptTag({ content: composition });
  for (const item of ['chair', 'shirt', 'television', 'vacuum']) {
    const image = await readFile(path.join(root, 'public/images/corp/products/commerce', `reel-${item}.webp`));
    await page.evaluate(({ item, url }) => window.prepareCommercial(item, url), {
      item, url: 'data:image/webp;base64,' + image.toString('base64'),
    });
    const file = path.join(output, `reseller-${item}-motion.mp4`);
    const encoder = spawn(ffmpeg, [
      '-hide_banner', '-loglevel', 'error', '-f', 'image2pipe', '-framerate', '24',
      '-vcodec', 'mjpeg', '-i', '-', '-an', '-c:v', 'libx264', '-crf', '17',
      '-preset', 'fast', '-pix_fmt', 'yuv420p', '-movflags', '+faststart', '-y', file,
    ], { stdio: ['pipe', 'inherit', 'inherit'] });
    const finished = once(encoder, 'close');
    try {
      for (let frame = 0; frame < 288; frame++) {
        const jpeg = await page.evaluate(second => window.commercialFrame(second), frame / 24);
        if (!encoder.stdin.write(Buffer.from(jpeg, 'base64'))) await once(encoder.stdin, 'drain');
      }
    } finally {
      encoder.stdin.end();
    }
    const [code] = await finished;
    if (code !== 0) throw new Error(`Unable to render ${item}. FFmpeg exited with ${code}.`);
    console.log(file);
  }
} finally {
  await browser.close();
}
