import { spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import { join } from 'node:path';

// Wake the default browser without a URL. Only the extension can check whether a Music tab already exists.
export function launchMusic() {
  if (process.platform !== 'win32') throw new Error('chrome');
  const file = [process.env.ProgramFiles, process.env['ProgramFiles(x86)'], process.env.LOCALAPPDATA]
    .filter(Boolean).map(root => join(root, 'Google', 'Chrome', 'Application', 'chrome.exe')).find(f => existsSync(f));
  if (!file) throw new Error('chrome');
  return new Promise((resolve, reject) => {
    const child = spawn(file, ['--no-startup-window'], { shell: false, detached: true, stdio: 'ignore', windowsHide: true });
    child.once('error', reject);
    child.once('spawn', () => { child.unref(); resolve(); });
  });
}
