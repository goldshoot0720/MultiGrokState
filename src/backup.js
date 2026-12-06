import fs from 'node:fs';
import path from 'node:path';
import { randomUUID } from 'node:crypto';
import { pipeline } from 'node:stream/promises';
import { buffer } from 'node:stream/consumers';
import yazl from 'yazl';
import yauzl from 'yauzl';
import crc32 from 'buffer-crc32';
import { accountsDir } from './paths.js';
import { parseGrokAuth } from './accounts.js';

const accountFile = /^[a-z0-9._-]+_auth\.json$/i;
const maxTotal = 64 * 1024 * 1024;

export async function exportZip(file, replace) {
  const dir = accountsDir();
  const files = fs.existsSync(dir)
    ? fs.readdirSync(dir, { withFileTypes: true }).filter(e => e.isFile() && accountFile.test(e.name))
    : [];
  if (!files.length) throw new Error('No archived accounts to export.');
  const zip = new yazl.ZipFile();
  let total = 0;
  const names = new Set();
  for (const entry of files) {
    const source = path.join(dir, entry.name);
    total += fs.statSync(source).size;
    if (total > maxTotal) throw new Error('Account backup exceeds 64 MiB.');
    if (names.has(entry.name.toLowerCase())) throw new Error('Account filenames differ only by case.');
    names.add(entry.name.toLowerCase());
    const data = fs.readFileSync(source);
    parseGrokAuth(data, entry.name);
    zip.addBuffer(data, 'accounts/' + entry.name, { mode: 0o100600 });
  }
  const temp = path.join(path.dirname(file), '.grok-' + randomUUID() + '.tmp');
  try {
    const done = pipeline(zip.outputStream, fs.createWriteStream(temp, { flags: 'wx', mode: 0o600 }));
    zip.end();
    await done;
    if (replace) fs.renameSync(temp, file);
    else fs.copyFileSync(temp, file, fs.constants.COPYFILE_EXCL);
  } finally {
    fs.rmSync(temp, { force: true });
  }
  return 'Exported ' + files.length + ' account(s). This ZIP contains unencrypted sign-in credentials.';
}

export async function importZip(file) {
  const zip = await yauzl.openPromise(file, { strictFileNames: true });
  const pending = new Map();
  const names = new Set();
  let total = 0;
  try {
    for await (const entry of zip.eachEntry()) {
      // Accept both Finder's compressed accounts folder and a ZIP of its contents.
      const name = entry.fileName.replace(/^accounts\//, '');
      if (name.startsWith('._') || !accountFile.test(name)) continue;
      if (names.has(name.toLowerCase())) throw new Error('Duplicate account in ZIP.');
      names.add(name.toLowerCase());
      total += entry.uncompressedSize;
      if (total > maxTotal) throw new Error('Account backup exceeds 64 MiB.');
      const data = await buffer(await zip.openReadStreamPromise(entry));
      if (crc32.unsigned(data) !== entry.crc32) throw new Error('Damaged account entry in ZIP.');
      parseGrokAuth(data, name);
      pending.set(name, data);
    }
  } finally {
    zip.close();
  }
  if (!pending.size) throw new Error('No archived accounts found in ZIP.');
  return storeAccounts(pending);
}

export async function importAccounts(file) {
  if (/\.zip$/i.test(file)) return importZip(file);
  const name = path.basename(file);
  if (name.startsWith('._') || !accountFile.test(name)) {
    throw new Error('Select a Grok *_auth.json file or an account backup ZIP.');
  }
  const info = fs.statSync(file);
  if (!info.isFile()) throw new Error('Select an account file.');
  if (info.size > maxTotal) throw new Error('Account backup exceeds 64 MiB.');
  const data = fs.readFileSync(file);
  parseGrokAuth(data, name);
  return storeAccounts(new Map([[name, data]]));
}

function storeAccounts(pending) {
  const dir = accountsDir();
  fs.mkdirSync(dir, { recursive: true, mode: 0o700 });
  const existing = new Set(fs.readdirSync(dir).map(name => name.toLowerCase()));
  let added = 0;
  for (const [name, data] of pending) {
    if (existing.has(name.toLowerCase())) continue;
    const temp = path.join(dir, '.grok-' + randomUUID() + '.tmp');
    try {
      fs.writeFileSync(temp, data, { flag: 'wx', mode: 0o600 });
      // Atomically publish the complete file without replacing a concurrent import.
      fs.linkSync(temp, path.join(dir, name));
      added++;
    } catch (err) {
      if (err.code !== 'EEXIST') throw err;
    } finally {
      fs.rmSync(temp, { force: true });
    }
  }
  return 'Imported ' + added + ' account(s); skipped ' + (pending.size - added) + ' existing.';
}
