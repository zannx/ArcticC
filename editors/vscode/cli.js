'use strict';

const fs = require('node:fs/promises');
const path = require('node:path');
const { createHash, randomUUID } = require('node:crypto');
const { promisify } = require('node:util');
const execFile = promisify(require('node:child_process').execFile);
const releases = require('./releases');
const { unpackCli } = require('./unpack');

const day = 24 * 60 * 60 * 1000;
const windows = process.platform === 'win32';
const launcher = windows ? 'arcticc.cmd' : 'arcticc';

// Keep the active version beside its files across restarts and extension hosts.
// Replace the pointer atomically only after the new installation has passed its checks.
async function readRecord(root) {
    try {
        return JSON.parse(await fs.readFile(path.join(root, 'current.json'), 'utf8'));
    } catch (error) {
        if (error.code !== 'ENOENT' && !(error instanceof SyntaxError)) throw error;
    }
}

async function saveRecord(root, record) {
    const temp = path.join(root, randomUUID() + '.tmp');
    await fs.writeFile(temp, JSON.stringify(record), { mode: 0o600, flag: 'wx' });
    try {
        await fs.rename(temp, path.join(root, 'current.json'));
    } finally {
        await fs.rm(temp, { force: true });
    }
}

async function run(command, args) {
    await fs.access(command);
    const { stdout } = await execFile(command, args, {
        cwd: path.dirname(command), windowsHide: true, timeout: 10000, maxBuffer: 128 * 1024
    });
    return stdout.trim();
}

// Avoid searching the current workspace for an executable on Windows.
async function findRuntime(acquire, searchPath = process.env.PATH || '', execute = run) {
    for (const dir of searchPath.split(path.delimiter)) {
        if (!path.isAbsolute(dir)) continue;
        const host = path.join(dir, windows ? 'dotnet.exe' : 'dotnet');
        try {
            const runtimes = await execute(host, ['--list-runtimes']);
            if (/^Microsoft\.NETCore\.App 10\.0\.\d+ \[/m.test(runtimes)) return host;
        } catch { /* No usable dotnet host in this PATH entry. */ }
    }
    const result = await acquire();
    if (!result?.dotnetPath || !path.isAbsolute(result.dotnetPath))
        throw new Error('The .NET Install Tool could not provide the .NET 10 runtime.');
    return result.dotnetPath;
}

function terminalScript(dotnet) {
    if (windows) {
        return '@echo off\r\nsetlocal DisableDelayedExpansion\r\n"' +
            dotnet.replaceAll('%', '%%') + '" "%~dp0ArcticC.dll" %*\r\n';
    }
    return "#!/bin/sh\nexec '" + dotnet.replaceAll("'", "'\\''") +
        "' \"$(dirname \"$0\")/ArcticC.dll\" \"$@\"\n";
}

async function fingerprint(dir) {
    const hash = createHash('sha256');
    for (const file of ['ArcticC.dll', 'ArcticC.deps.json', 'ArcticC.runtimeconfig.json', launcher]) {
        const bytes = await fs.readFile(path.join(dir, file));
        hash.update(String(bytes.length) + ':').update(bytes);
    }
    return hash.digest('hex');
}

function installation(root, record) {
    const directory = path.join(root, record.folder);
    return { version: record.version, directory, command: record.dotnet, args: [path.join(directory, 'ArcticC.dll')] };
}

async function cached(root, record) {
    if (!record || !/^cli-[A-Za-z0-9]{6}$/.test(record.folder)) return;
    try {
        releases.compareVersions(record.version, '0.0.0');
        const cli = installation(root, record);
        if (await fingerprint(cli.directory) === record.fingerprint) return cli;
    } catch { /* A missing or damaged private copy needs a fresh install. */ }
}

async function installCli({ root, dotnet, force = false, report = () => {},
    source = releases, unpack = unpackCli, execute = run }) {
    const previous = await readRecord(root);
    const current = await cached(root, previous);
    // The .NET Install Tool may move dotnet to a new path after a runtime patch.
    // Keep using the verified CLI even when GitHub is unreachable.
    if (current && current.command !== dotnet) {
        const version = await execute(dotnet, [...current.args, '--version']);
        if (version !== 'ArcticC ' + current.version) throw new Error('Cannot run the cached ArcticC CLI.');
        const temp = path.join(current.directory, randomUUID() + '.tmp');
        await fs.writeFile(temp, terminalScript(dotnet), { mode: 0o700, flag: 'wx' });
        await fs.rename(temp, path.join(current.directory, launcher));
        current.command = dotnet;
        previous.dotnet = dotnet;
        previous.fingerprint = await fingerprint(current.directory);
        await saveRecord(root, previous);
    }
    const age = Date.now() - previous?.checkedAt;
    if (current && !force && age >= 0 && age < day) return current;

    try {
        const release = await source.latestRelease();
        if (current && releases.compareVersions(current.version, release.version) >= 0) {
            await saveRecord(root, { ...previous, checkedAt: Date.now() });
            return current;
        }
        report('Downloading ArcticC ' + release.version);
        const bytes = await source.downloadPackage(release);
        await fs.mkdir(root, { recursive: true, mode: 0o700 });
        // Each window stages its own copy. Only a verified CLI is made active.
        // Leave prior copies intact for servers and terminals that still use them.
        const directory = await fs.mkdtemp(path.join(root, 'cli-'));
        try {
            await unpack(bytes, directory);
            const record = { version: release.version, folder: path.basename(directory), dotnet };
            const cli = installation(root, record);
            const version = await execute(dotnet, [...cli.args, '--version']);
            if (version !== 'ArcticC ' + release.version)
                throw new Error('The ArcticC CLI reported an unexpected version.');
            await fs.writeFile(path.join(directory, launcher), terminalScript(dotnet), { mode: 0o700, flag: 'wx' });
            record.fingerprint = await fingerprint(directory);
            record.checkedAt = Date.now();
            await saveRecord(root, record);
            return cli;
        } catch (error) {
            if ((await fs.lstat(directory)).isDirectory() &&
                path.dirname(await fs.realpath(directory)) === await fs.realpath(root))
                await fs.rm(directory, { recursive: true, force: true });
            throw error;
        }
    } catch (error) {
        if (!current) throw error;
        return { ...current, updateError: error.message };
    }
}

module.exports = { findRuntime, installCli };
