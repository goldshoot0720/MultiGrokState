import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

// Run the real updater in a detached installation. Git and npm both use local
// sources so the test can start with an empty cache and never touch a global link.
export function testUpdateDependencies(root, sandbox) {
  const source = path.join(sandbox, 'update-source');
  const install = path.join(sandbox, 'update-install');
  const env = {
    ...process.env,
    GROK_HOME: sandbox,
    GROK_STATE_HOME: sandbox,
    GROK_NO_UPDATE_CHECK: '1',
    npm_config_offline: 'true',
    npm_config_install_links: 'true',
    npm_config_cache: path.join(sandbox, 'npm-cache'),
    npm_config_prefix: path.join(sandbox, 'npm-prefix'),
  };
  const git = (cwd, ...args) => execFileSync('git', args, { cwd, env, encoding: 'utf8' }).trim();
  const commit = (message) => {
    git(source, 'add', '.');
    git(source, '-c', 'user.name=Test', '-c', 'user.email=test@example.invalid', 'commit', '-qm', message);
  };
  const npm = (cwd, ...args) => execFileSync('npm', args, { cwd, env, shell: process.platform === 'win32' });

  fs.mkdirSync(source);
  for (const name of ['src', 'bin', '.gitignore']) {
    fs.cpSync(path.join(root, name), path.join(source, name), { recursive: true });
  }
  const manifest = JSON.parse(fs.readFileSync(path.join(root, 'package.json'), 'utf8'));
  const lock = JSON.parse(fs.readFileSync(path.join(root, 'package-lock.json'), 'utf8'));
  const deps = {};
  for (const relative of Object.keys(lock.packages).filter(Boolean)) {
    const name = path.basename(relative);
    fs.cpSync(path.join(root, relative), path.join(source, 'vendor', name), { recursive: true });
    deps[name] = 'file:vendor/' + name;
  }
  function writeManifest(dependencies) {
    fs.writeFileSync(path.join(source, 'package.json'), JSON.stringify({ ...manifest, dependencies }));
    npm(source, 'install', '--package-lock-only', '--ignore-scripts', '--no-audit', '--no-fund');
  }

  git(source, 'init', '-q');
  writeManifest({ chalk: deps.chalk });
  commit('Before ZIP support');
  git(sandbox, 'clone', '-q', source, install);
  git(install, 'checkout', '-q', '--detach');
  npm(install, 'ci', '--ignore-scripts', '--no-audit', '--no-fund');
  writeManifest(deps);
  commit('Add ZIP dependencies');

  // Supply just the GitHub API response. The update still fetches the SHA
  // from origin and installs dependencies in the checkout used by the GUI.
  const sha = git(source, 'rev-parse', 'HEAD');
  const mock = path.join(sandbox, 'mock-update-api.cjs');
  fs.writeFileSync(mock, `globalThis.fetch = async () => ({ ok: true, json: async () => ({ sha: '${sha}' }) });`);
  const cli = (...args) => execFileSync(process.execPath, ['-r', mock, 'bin/multigrokstate.js', ...args],
    { cwd: install, env, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });
  cli('update', '--check');
  assert.notEqual(git(install, 'rev-parse', 'HEAD'), sha);
  cli('update');
  assert.equal(git(install, 'rev-parse', 'HEAD'), sha);
  const backup = path.join(sandbox, 'after-update.zip');
  assert.match(cli('export', backup), /Exported/);

  // A legacy updater can leave HEAD current and the packages incomplete.
  fs.rmSync(path.join(install, 'node_modules', 'yazl'), { recursive: true, force: true });
  cli('update', '--check');
  assert.throws(() => cli('export', backup, '-f'), /Cannot find package 'yazl'/);
  cli('update');
  assert.match(cli('export', backup, '-f'), /Exported/);
}
