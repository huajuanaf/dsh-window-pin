import { spawn, spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdirSync, readFileSync } from 'node:fs';
import { homedir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const name = 'window-pin';

const here = path.dirname(fileURLToPath(import.meta.url));
const HELPER_NAME = 'WindowPinHelper.exe';

function sleepSync(ms) {
  try {
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, ms);
  } catch {
    const end = Date.now() + ms;
    while (Date.now() < end) {
      // last-resort wait when Atomics.wait is unavailable
    }
  }
}

function readBytes(file) {
  try {
    return readFileSync(file);
  } catch {
    return null;
  }
}

function isAlive(child) {
  return Boolean(child) && child.exitCode === null && child.signalCode === null;
}

/**
 * Copy the helper next to the user's local app data so the running helper is
 * independent of the (possibly sandboxed or moved) bundle directory.
 */
function installHelperCopy(source) {
  const local = process.env.LOCALAPPDATA || path.join(homedir(), 'AppData', 'Local');
  const dir = path.join(local, 'DSHWindowPin');
  const dest = path.join(dir, HELPER_NAME);
  try {
    mkdirSync(dir, { recursive: true });
    const sourceBytes = readBytes(source);
    const destBytes = readBytes(dest);
    if (sourceBytes !== null && destBytes !== null && sourceBytes.equals(destBytes)) {
      return dest;
    }
    // Stop an older helper that may still hold the copied executable open.
    try {
      spawnSync(dest, ['--shutdown'], { windowsHide: true, timeout: 3000 });
    } catch {
      // no previous helper
    }
    copyFileSync(source, dest);
    return dest;
  } catch {
    return source;
  }
}

export function apply(ctx) {
  if (process.platform !== 'win32') return;

  const source = path.join(here, HELPER_NAME);
  if (!existsSync(source)) {
    console.warn('[window-pin] helper executable is missing: ' + source);
    return;
  }

  const exe = installHelperCopy(source);
  let child = null;
  let cleaned = false;

  const waitForExit = (c, limitMs) => {
    const end = Date.now() + limitMs;
    while (isAlive(c) && Date.now() < end) {
      sleepSync(30);
    }
  };

  const cleanup = () => {
    if (cleaned) return;
    cleaned = true;
    const c = child;
    child = null;
    // Ask the helper to exit gracefully so it unpins its windows first.
    try {
      spawnSync(exe, ['--shutdown'], { windowsHide: true, timeout: 3000 });
    } catch {
      // best effort
    }
    waitForExit(c, 1800);
    if (isAlive(c)) {
      try {
        c.kill();
      } catch {
        // best effort
      }
    }
  };

  try {
    ctx.effect(() => {
      try {
        child = spawn(exe, ['--background', '--parent', String(process.pid)], {
          stdio: 'ignore',
          windowsHide: true,
        });
        child.on('error', (error) => {
          console.warn('[window-pin] helper failed to start: ' + (error && error.message ? error.message : String(error)));
        });
        child.on('exit', () => {
          child = null;
        });
        child.unref();
      } catch (error) {
        console.warn('[window-pin] helper failed to start: ' + (error && error.message ? error.message : String(error)));
      }
      return cleanup;
    });
  } catch (error) {
    console.warn('[window-pin] failed to register effect: ' + (error && error.message ? error.message : String(error)));
    cleanup();
  }
}
