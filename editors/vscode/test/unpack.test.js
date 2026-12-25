'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const { test } = require('node:test');
const { crc32, deflateRawSync } = require('node:zlib');
const { unpackCli } = require('../unpack');

const prefix = 'tools/net10.0/any/';
const files = [
    'ArcticC.dll', 'ArcticC.deps.json', 'ArcticC.runtimeconfig.json',
    'LICENSE', 'LICENSING.md', 'LICENSES/MIT.txt', 'LICENSES/FreestandingFont.OFL.txt'
];
const entries = files.map(file => ({ name: prefix + file }));

// Small in-memory ZIPs let the tests also exercise the real decompressor and
// simulate incorrect declared sizes without allocating huge files.
function archive(items) {
    const data = [], index = [];
    let offset = 0;
    for (const { name, size, mode = 0 } of items) {
        const bytes = Buffer.from(name);
        const compressed = deflateRawSync(bytes);
        const header = Buffer.alloc(30);
        header.writeUInt32LE(0x04034b50);
        header.writeUInt16LE(20, 4);
        header.writeUInt16LE(8, 8);
        header.writeUInt32LE(crc32(bytes), 14);
        header.writeUInt32LE(compressed.length, 18);
        header.writeUInt32LE(size ?? bytes.length, 22);
        header.writeUInt16LE(bytes.length, 26);
        const central = Buffer.alloc(46);
        central.writeUInt32LE(0x02014b50);
        central.writeUInt16LE(0x0314, 4);
        header.copy(central, 6, 4);
        central.writeUInt16LE(mode, 40);
        central.writeUInt32LE(offset, 42);
        index.push(central, bytes);
        data.push(header, bytes, compressed);
        offset += header.length + bytes.length + compressed.length;
    }
    const end = Buffer.alloc(22);
    end.writeUInt32LE(0x06054b50);
    end.writeUInt16LE(items.length, 8);
    end.writeUInt16LE(items.length, 10);
    const directory = Buffer.concat(index);
    end.writeUInt32LE(directory.length, 12);
    end.writeUInt32LE(offset, 16);
    return Buffer.concat([...data, directory, end]);
}

async function staging(t) {
    const root = await fs.mkdtemp(path.join(os.tmpdir(), 'arcticc-unpack-'));
    t.after(() => fs.rm(root, { recursive: true, force: true }));
    const directory = path.join(root, 'staging');
    await fs.mkdir(directory);
    return directory;
}

test('extracts exactly the CLI and its licenses from a NuGet package', async t => {
    const dir = await staging(t);
    await unpackCli(archive([...entries, { name: 'README.md' }, { name: prefix + 'unused.dll' }]), dir);
    for (const name of files)
        assert.equal(await fs.readFile(path.join(dir, name), 'utf8'), prefix + name);
    assert.deepEqual((await fs.readdir(dir)).sort(), [...files.slice(0, 5), 'LICENSES'].sort());
    assert.deepEqual((await fs.readdir(path.join(dir, 'LICENSES'))).sort(), ['FreestandingFont.OFL.txt', 'MIT.txt']);
    await assert.rejects(unpackCli(archive(entries), dir), /must be empty/);
});

test('rejects invalid metadata before writing any file', async t => {
    const dir = await staging(t);
    for (const [items, reason] of [
        [entries.slice(1), /Missing/],
        [[...entries, entries[0]], /Duplicate/],
        [[...entries, { name: '../outside' }], /relative path/],
        [[...entries, { name: 'C:\\outside' }], /invalid characters/],
        [[{ ...entries[0], mode: 0o120777 }, ...entries.slice(1)], /Invalid ArcticC file/],
        [[{ ...entries[0], size: 33 * 1024 * 1024 }, ...entries.slice(1)], /package size/],
        [entries.map(entry => ({ ...entry, size: 8 * 1024 * 1024 })), /package size/]
    ]) {
        await assert.rejects(unpackCli(archive(items), dir), reason);
        assert.deepEqual(await fs.readdir(dir), []);
    }
    assert.deepEqual(await fs.readdir(path.dirname(dir)), ['staging']);
});

test('stops decompression when the entry exceeds its declared size', async t => {
    const dir = await staging(t);
    const fake = [{ ...entries[0], size: 1 }, ...entries.slice(1)];
    await assert.rejects(unpackCli(archive(fake), dir), /expected|byte/i);
});
