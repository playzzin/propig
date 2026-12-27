// 이미지·GIF 변환 API 검사: 운영 함수의 변환 코드를 함수 빌드와 같은 CommonJS 로 바꿔 실제 그림으로 돌린다.
// 타입 검사와 빌드는 통과하면서 실행할 때만 sharp 를 못 찾는 오류를 여기서 잡는다.
import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import ts from 'typescript';

const require = createRequire(import.meta.url);
const sharp = require('sharp');
const source = await readFile(new URL('../functions/src/api/hostingImageConversion.ts', import.meta.url), 'utf8');
const { outputText } = ts.transpileModule(source, {
  compilerOptions: { target: ts.ScriptTarget.ES2017, module: ts.ModuleKind.CommonJS, esModuleInterop: false },
});

class ApiError extends Error {
  constructor(status, message) { super(message); this.status = status; }
}
let permission = null;
const stubs = {
  './hostingCommon': {
    ApiError,
    requireMethod: (req, method) => { if (req.method !== method) throw new ApiError(405, 'method'); },
    requireAccess: async (_req, key) => { permission = key; return { uid: 'verify-user' }; },
  },
  './security': { enforceUserRateLimit: async () => ({ allowed: true }) },
};
const converter = {};
new Function('exports', 'require', outputText)(converter, (id) => stubs[id] ?? require(id));

async function convert(file, fields) {
  const form = new FormData();
  form.set('file', file);
  for (const [key, value] of Object.entries(fields)) form.set(key, String(value));
  const packed = new Request('http://verify.local/', { method: 'POST', body: form });
  const headers = { 'content-type': packed.headers.get('content-type') };
  const req = { method: 'POST', rawBody: Buffer.from(await packed.arrayBuffer()), header: (name) => headers[name.toLowerCase()] };
  const out = { headers: {} };
  const res = {
    set: (values) => { Object.assign(out.headers, values); return res; },
    status: (code) => { out.status = code; return res; },
    send: (data) => { out.data = data; return res; },
  };
  await converter.handleConvertImage(req, res);
  return out;
}

const file = (data, name, type) => new File([data], name, { type });
const still = file(await sharp({ create: { width: 320, height: 200, channels: 4, background: '#cc442280' } }).png().toBuffer(), 'still.png', 'image/png');

/* 사진 변환기의 모든 출력 형식 */
for (const format of ['avif', 'gif', 'jpeg', 'png', 'webp']) {
  const { status, headers, data } = await convert(still, { format, quality: 82, maxWidth: 160, maxHeight: 0, flatten: format === 'jpeg' });
  assert.equal(status, 200, `${format} must convert`);
  assert.equal(headers['Content-Type'], `image/${format}`);
  const meta = await sharp(data).metadata();
  assert.equal(meta.format === 'heif' ? 'avif' : meta.format, format);
  assert.deepEqual([meta.width, meta.height], [160, 100], `${format} must keep the picture's shape`);
}
assert.equal(permission, 'photoManagement', 'conversion stays behind the photo permission');

const square = await convert(still, { format: 'webp', squareCrop: true, maxWidth: 120, maxHeight: 120, focalX: 0, focalY: 100 });
assert.deepEqual([square.headers['X-Image-Width'], square.headers['X-Image-Height']], ['120', '120']);

/* 이모티콘 스튜디오의 GIF → 움직이는 WebP */
async function motion(...colors) {
  const frames = await Promise.all(colors.map((background) => sharp({ create: { width: 64, height: 48, channels: 4, background } }).png().toBuffer()));
  const data = await sharp(frames, { join: { animated: true } }).gif({ delay: [100, 200, 300, 400], loop: 4, keepDuplicateFrames: true }).toBuffer();
  assert.equal((await sharp(data, { animated: true }).metadata()).pages, colors.length);
  return file(data, 'motion.gif', 'image/gif');
}
const gif = await motion('#ff0000', '#00aa00', '#ffff00', '#0000ff');
const held = await motion('#ff0000', '#00aa00', '#00aa00', '#0000ff');
for (const format of ['webp', 'gif']) {
  const { status, headers } = await convert(gif, { format, quality: 90, preserveAnimation: true, stripMeta: true });
  assert.equal(status, 200, `animated ${format} must convert`);
  assert.deepEqual(
    [headers['X-Image-Pages'], headers['X-Image-Animated'], headers['X-Image-Width'], headers['X-Image-Height'], headers['X-Image-Loop'], headers['X-Image-Delays']],
    ['4', 'true', '64', '48', '4', '100,200,300,400'],
    `animated ${format} must keep every frame and its timing`,
  );
  // 같은 그림이 이어지면 프레임은 합쳐지지만 재생 시간은 그대로다.
  const paused = await convert(held, { format, quality: 90, preserveAnimation: true, stripMeta: true });
  assert.equal(paused.status, 200, `a pose held over two frames must convert to ${format}`);
  assert.deepEqual([paused.headers['X-Image-Pages'], paused.headers['X-Image-Delays']], ['3', '100,500,400']);
}
const first = await convert(gif, { format: 'png', preserveAnimation: false });
assert.equal(first.headers['X-Image-Pages'], '1');

/* 잘못된 요청 */
await assert.rejects(convert(still, { format: 'bmp' }), (error) => error.status === 400);
await assert.rejects(convert(file(new Uint8Array(), 'empty.png', 'image/png'), { format: 'webp' }), (error) => error.status === 400);

console.log('image conversion verified');
