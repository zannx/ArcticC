'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const { findRuntime, installCli } = require('../cli');

const windows = process.platform === 'win32';
const host = windows ? 'dotnet.exe' : 'dotnet';
const launcher = windows ? 'arcticc.cmd' : 'arcticc';

async function fixture(t) {
    const parent = await fs.realpath(os.tmpdir());
    const root = await fs.mkdtemp(path.join(parent, 'arcticc-test-'));
    t.after(async () => {
        assert.equal(path.dirname(await fs.realpath(root)), parent);
        assert.match(path.basename(root), /^arcticc-test-[a-zA-Z0-9]{6}$/);
        assert.ok((await fs.lstat(root)).isDirectory());
        await fs.rm(root, { recursive: true });
    });

    const state = path.join(root, 'current.json');
    const dotnet = path.join(root, 'Mock .NET', host);
    const calls = [];
    const install = (version = '1.0.1', options = {}) => installCli({
        root, dotnet,
        source: {
            async latestRelease() { calls.push('latest'); return { version }; },
            async downloadPackage(release) { calls.push('download'); return Buffer.from(release.version); }
        },
        async unpack(bytes, directory) {
            assert.equal(path.dirname(directory), root);
            for (const name of ['ArcticC.dll', 'ArcticC.deps.json', 'ArcticC.runtimeconfig.json'])
                await fs.writeFile(path.join(directory, name), bytes);
        },
        async execute(command, args) {
            assert.equal(command, dotnet);
            assert.equal(args.length, 2);
            assert.equal(path.basename(args[0]), 'ArcticC.dll');
            assert.equal(args[1], '--version');
            return 'ArcticC ' + await fs.readFile(args[0], 'utf8');
        },
        ...options
    });
    return { root, dotnet, state, calls, install };
}

test('installs a verified private CLI and reuses it without a same-day network request', async t => {
    const { dotnet, state, calls, install } = await fixture(t);
    const cli = await install();
    assert.equal(cli.version, '1.0.1');
    assert.equal(cli.command, dotnet);
    assert.deepEqual(cli.args, [path.join(cli.directory, 'ArcticC.dll')]);
    assert.equal(JSON.parse(await fs.readFile(state, 'utf8')).folder, path.basename(cli.directory));
    const script = path.join(cli.directory, launcher);
    assert.match(await fs.readFile(script, 'utf8'), /ArcticC\.dll/);
    if (!windows) assert.ok((await fs.stat(script)).mode & 0o100);
    assert.deepEqual(await install('1.0.2'), cli);
    assert.deepEqual(calls, ['latest', 'download']);
});

test('a fresh extension host reuses the on-disk CLI and handles a broken record safely', async t => {
    const { install, state, root, dotnet } = await fixture(t);
    const cli = await install();
    const resumed = await installCli({ root, dotnet, source: {
        latestRelease: () => assert.fail('Unexpected network request after restart')
    } });
    assert.deepEqual(resumed, cli);
    await fs.writeFile(state, '{');
    const repaired = await install();
    assert.notEqual(repaired.directory, cli.directory);
    assert.equal(JSON.parse(await fs.readFile(state, 'utf8')).folder, path.basename(repaired.directory));
});

test('a new .NET patch can use the verified CLI offline with its new runtime path', async t => {
    const { install, root, calls } = await fixture(t);
    const initial = await install();
    const dotnet = path.join(root, 'new-runtime', host);
    const execute = async command => {
        assert.equal(command, dotnet);
        return 'ArcticC 1.0.1';
    };
    const updated = await install('1.0.1', { dotnet, execute });
    assert.equal(updated.directory, initial.directory);
    assert.equal(updated.command, dotnet);
    assert.match(await fs.readFile(path.join(updated.directory, launcher), 'utf8'), /new-runtime/);
    assert.deepEqual(await install('1.0.1', { dotnet, execute }), updated);
    assert.deepEqual(calls, ['latest', 'download']);
});

test('rejects a mismatched CLI version and cleans up interrupted installs', async t => {
    const { root, state, install } = await fixture(t);
    await fs.writeFile(path.join(root, 'unrelated.txt'), 'untouched');
    await assert.rejects(install('1.0.1', { execute: async () => 'ArcticC 1.0.0' }), /version/);
    await assert.rejects(install('1.0.1', { unpack: async (_, dir) => {
        await fs.writeFile(path.join(dir, 'partial'), 'bad');
        throw new Error('incomplete package');
    } }), /incomplete package/);
    await assert.rejects(fs.access(state), { code: 'ENOENT' });
    assert.deepEqual(await fs.readdir(root), ['unrelated.txt']);
});

test('on an offline update or failed verification, keeps the previous working CLI', async t => {
    const { root, state, install } = await fixture(t);
    const current = await install();
    const record = JSON.parse(await fs.readFile(state, 'utf8'));
    record.checkedAt = 0;
    await fs.writeFile(state, JSON.stringify(record));
    const source = { latestRelease: async () => { throw new Error('offline'); } };
    assert.deepEqual(await install('1.0.2', { source }), { ...current, updateError: 'offline' });
    const failed = await install('1.0.2', { force: true, execute: async () => 'ArcticC 1.0.0' });
    assert.match(failed.updateError, /version/);
    assert.equal(failed.directory, current.directory);
    assert.deepEqual((await fs.readdir(root)).sort(), [path.basename(current.directory), 'current.json']);
    assert.deepEqual(JSON.parse(await fs.readFile(state, 'utf8')), record);
});

test('forced checks can upgrade immediately but never downgrade or redownload the same release', async t => {
    const { install, calls } = await fixture(t);
    const old = await install('1.0.9');
    const next = await install('1.0.10', { force: true });
    assert.equal(next.version, '1.0.10');
    assert.notEqual(next.directory, old.directory);
    assert.equal(await fs.readFile(old.args[0], 'utf8'), '1.0.9');
    assert.deepEqual(await install('1.0.9', { force: true }), next);
    assert.deepEqual(await install('1.0.10', { force: true }), next);
    assert.deepEqual(calls, ['latest', 'download', 'latest', 'download', 'latest', 'latest']);
});

test('damaged cache is never used offline and is replaced on the next successful check', async t => {
    const { install } = await fixture(t);
    const cli = await install();
    await fs.writeFile(cli.args[0], 'modified');
    const source = { latestRelease: async () => { throw new Error('offline'); } };
    await assert.rejects(install('1.0.1', { source }), /offline/);
    const repaired = await install();
    assert.notEqual(repaired.directory, cli.directory);
    assert.equal(await fs.readFile(repaired.args[0], 'utf8'), '1.0.1');
    await fs.unlink(path.join(repaired.directory, launcher));
    assert.notEqual((await install()).directory, repaired.directory);
});

test('prefers a system .NET 10 runtime and skips empty, relative and incompatible PATH entries', async () => {
    const old = path.resolve('old');
    const supported = path.resolve('supported');
    const search = ['', '.', 'relative', old, supported].join(path.delimiter);
    const calls = [];
    const result = await findRuntime(() => assert.fail('Unexpected runtime installation'), search,
        async (command, args) => {
            calls.push(command);
            assert.deepEqual(args, ['--list-runtimes']);
            return command === path.join(old, host) ? 'Microsoft.NETCore.App 9.0.1 [old]'
                : 'Microsoft.AspNetCore.App 10.0.2 [web]\r\nMicrosoft.NETCore.App 10.0.2 [core]';
        });
    assert.equal(result, path.join(supported, host));
    assert.deepEqual(calls, [path.join(old, host), result]);
});

test('falls back to runtime acquisition and requires an absolute host path', async () => {
    const dotnetPath = path.resolve('managed', host);
    const missing = async () => { throw new Error('missing host'); };
    assert.equal(await findRuntime(async () => ({ dotnetPath }), path.resolve('missing'), missing), dotnetPath);
    for (const result of [undefined, { dotnetPath: host }])
        await assert.rejects(findRuntime(async () => result, '', missing), /runtime/);
});
