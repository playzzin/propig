import { execFileSync } from 'node:child_process';
import { randomBytes } from 'node:crypto';
import { copyFileSync, mkdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const src = fileURLToPath(new URL('.', import.meta.url));
const cli = resolve(process.argv[2] || 'output/edge-tool/node_modules/icuewidget-cli/node-bin/icuewidget.js');
const out = resolve(process.argv[3] || 'output/EdgeMusic');
const get = name => readFileSync(join(src, name), 'utf8');
const put = (name, data) => writeFileSync(join(out, name), data, 'utf8');
if (!existsSync(cli)) throw new Error('Install icuewidget-cli as described in README.md.');
if (existsSync(out) && !existsSync(join(out, 'pair.json'))) throw new Error('Choose a new output folder.');
mkdirSync(join(out, 'extension'), { recursive: true });
mkdirSync(join(out, 'widget'), { recursive: true });

// An existing install retains its keys when rebuilding. Never publish a paired bundle.
const keys = existsSync(join(out, 'pair.json')) ? JSON.parse(readFileSync(join(out, 'pair.json'), 'utf8')) :
  { widgetKey: randomBytes(32).toString('hex'), playerKey: randomBytes(32).toString('hex') };
if (![keys.playerKey, keys.widgetKey].every(k => /^[a-f0-9]{64}$/.test(k)) || keys.playerKey === keys.widgetKey) {
  throw new Error('Invalid pairing in the output directory.');
}
put('pair.json', JSON.stringify(keys));
for (const path of [
  'extension/manifest.json', 'extension/lifecycle.js', 'extension/recovery.js', 'recovery.mjs', 'extension/discover.js', 'extension/browse.js', 'extension/youtube.js', 'extension/albums.js', 'bridge.mjs', 'bridge-service.mjs', 'lyrics.mjs', 'startup.ps1', 'startup.js',
  'profiles.mjs', 'launcher.mjs', 'edge-window.mjs', 'extension/edge.js', 'extension/identify.html', 'extension/identify.js', 'extension/surface.js', 'extension/catalog.js', 'widget/collections.css', 'widget/collections.js',
  'covers.mjs', 'sleep.mjs', 'widget/home.css', 'widget/home.js', 'widget/keyboard.js', 'widget/explore.js', 'widget/explore.css',
  'widget/albums.js', 'widget/albums.css', 'widget/jobs.css',
  'widget/index.html', 'widget/icon.svg', 'widget/translation.json', 'widget/widget.css', 'widget/manifest.json'
]) copyFileSync(join(src, path), join(out, path));
copyFileSync(join(src,'widget','keyboard.js'),join(out,'extension','keyboard.js'));
if(process.platform==='win32'){
  const compiler=join(process.env.SystemRoot,'Microsoft.NET','Framework64','v4.0.30319','csc.exe');
  execFileSync(compiler,['/nologo','/codepage:65001','/target:exe','/platform:x64','/optimize',...['WindowsBase','UIAutomationClient','UIAutomationTypes'].map(d=>'/reference:'+join(process.env.SystemRoot,'Microsoft.NET','Framework64','v4.0.30319','WPF',d+'.dll')),'/out:'+join(out,'DisplayHost.exe'),join(src,'DisplayHost.cs')],{windowsHide:true,stdio:'inherit'});
}else throw Error('Build the Windows display host on Windows.');
put('extension/worker.js', get('extension/worker.js').replace('__PLAYER_KEY__', keys.playerKey));
put('widget/player.js', get('widget/player.js').replace('__WIDGET_KEY__', keys.widgetKey));
const command = line => '@echo off\r\ncd /d "%~dp0"\r\n' + line + '\r\nif errorlevel 1 pause\r\n';
put('Start.cmd', command('node.exe "%~dp0bridge.mjs"'));
for (const mode of ['Enable', 'Disable']) {
  put(mode + '-AutoStart.cmd', command('for %%N in (node.exe) do "%SystemRoot%\\System32\\cscript.exe" //nologo "%~dp0startup.js" ' +
    mode + ' "%%~$PATH:N"'));
}
if (existsSync(join(src, 'README.md'))) put('Readme.txt', '\ufeff' + get('README.md'));
execFileSync(process.execPath, [cli, 'validate', join(out, 'widget')], { stdio: 'inherit' });
execFileSync(process.execPath, [cli, 'package', join(out, 'widget'), '-o', join(out, 'YouTubeMusic.icuewidget')], { stdio: 'inherit' });

// A self-contained preview. Demo data cannot get into the installable player.
const icon = 'data:image/svg+xml;base64,' + Buffer.from(get('widget/icon.svg')).toString('base64');
const preview = get('widget/index.html')
  .replace('<link rel="stylesheet" href="widget.css" />', () => '<style>' + get('widget/widget.css') + '</style>')
  .replace('<link rel="stylesheet" href="albums.css" />', () => '<style>' + get('widget/albums.css') + '</style>')
  .replace('<link rel="stylesheet" href="collections.css" />', () => '<style>' + get('widget/collections.css') + '</style>')
  .replace('<link rel="stylesheet" href="home.css" />', () => '<style>' + get('widget/home.css') + '</style>')
  .replace('<link rel="stylesheet" href="explore.css" />', () => '<style>' + get('widget/explore.css') + '</style>')
  .replace('<link rel="stylesheet" href="jobs.css" />', () => '<style>' + get('widget/jobs.css') + '</style>')
  .replace('<script src="keyboard.js"></script>', () => '<script>' + get('widget/keyboard.js') + '</script>')
  .replace('<script src="explore.js"></script>', () => '<script>' + get('widget/explore.js') + '</script>')
  .replace('<script src="home.js"></script>', () => '<script>' + get('widget/home.js') + '</script>')
  .replace('<script src="collections.js"></script>', () => '<script>' + get('widget/collections.js') + '</script>')
  .replace('<script src="albums.js"></script>', () => '<script>' + get('widget/albums.js') + '</script>')
  .replace('<script src="player.js"></script>', () => '<script>' + get('preview.js') + '\n' + get('widget/player.js') + '</script>')
  .replaceAll('icon.svg', icon);
const escaped = preview.replaceAll('&', '&amp;').replaceAll('"', '&quot;').replaceAll('<', '&lt;');
function framePage(live) {
  const title = live ? '내 음악 관리' : '미리보기';
  return '<!DOCTYPE html><html lang="ko"><meta charset="utf-8"><title>Edge Music · ' + title + '</title>' +
  '<style>body{margin:0;background:#0a0d12;color:#e8f4f4;font:16px system-ui}nav{display:flex;align-items:center;gap:8px;padding:24px 4vw}' +
  'b{margin-right:auto}button{color:inherit;font:inherit;background:#202733;border:0;padding:9px 16px;border-radius:16px;cursor:pointer}' +
  'button[aria-pressed=true]{background:#8cf1d5;color:#071516}iframe{border:0;position:absolute;transform-origin:top left;border-radius:24px}</style>' +
  '<nav><b>Edge Music　·　' + title + '</b><button>S</button><button>M</button><button>L</button><button>XL</button></nav>' +
  (live ? '<iframe title="실제 음악 관리" src="widget/index.html"></iframe>' :
    '<iframe title="예시 곡으로 조작하는 플레이어" srcdoc="' + escaped + '"></iframe>') +
  '<script>const frame=document.querySelector("iframe");let index=' + (live ? 2 : 3) + ';function fit(){const [w,h]=[[840,344],[840,696],[1688,696],[2536,696]][index];' +
  'const scale=Math.min(innerWidth*.92/w,(innerHeight-110)/h);Object.assign(frame.style,{width:w+"px",height:h+"px",transform:"scale("+scale+")",' +
  'left:(innerWidth-w*scale)/2+"px",top:90+(innerHeight-90-h*scale)/2+"px"});' +
  'document.querySelectorAll("button").forEach((b,i)=>{b.setAttribute("aria-pressed",i===index);b.onclick=()=>{index=i;fit()}})}onresize=fit;fit()</script></html>';
}
put('Preview.html', framePage(false));
put('Manage.html', framePage(true));
console.log('Ready:', out);
