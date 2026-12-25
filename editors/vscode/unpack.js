'use strict';

const fs = require('node:fs');
const path = require('node:path');
const { pipeline } = require('node:stream/promises');
const yauzl = require('yauzl');

const files = [
    'ArcticC.dll', 'ArcticC.deps.json', 'ArcticC.runtimeconfig.json',
    'LICENSE', 'LICENSING.md', 'LICENSES/MIT.txt', 'LICENSES/FreestandingFont.OFL.txt'
];
const targets = new Map(files.map(file => ['tools/net10.0/any/' + file, file]));
const MiB = 1024 * 1024;

// The caller verifies the package digest and owns the temporary directory.
// Only our fixed output paths are used, never a path supplied by the archive.
async function unpackCli(buffer, directory) {
    const zip = await yauzl.fromBufferPromise(buffer, { strictFileNames: true, validateEntrySizes: true });
    try {
        if (zip.entryCount > 512) throw new Error('Too many files in ArcticC package.');
        const selected = new Map();
        let total = 0;
        for await (const entry of zip.eachEntry()) {
            const file = targets.get(entry.fileName);
            if (!file) continue;
            if (selected.has(file)) throw new Error('Duplicate ArcticC file: ' + file);
            const kind = (entry.externalFileAttributes >>> 16) & 0o170000;
            if ((kind && kind !== 0o100000) || entry.isEncrypted())
                throw new Error('Invalid ArcticC file: ' + file);
            const size = entry.uncompressedSize;
            total += size;
            if (!Number.isSafeInteger(size) || size < 1 || size > 32 * MiB || total > 48 * MiB)
                throw new Error('Invalid ArcticC package size.');
            selected.set(file, entry);
        }
        for (const file of files) {
            if (!selected.has(file)) throw new Error('Missing ArcticC file: ' + file);
        }

        if (!(await fs.promises.lstat(directory)).isDirectory() || (await fs.promises.readdir(directory)).length)
            throw new Error('ArcticC staging directory must be empty.');
        await fs.promises.mkdir(path.join(directory, 'LICENSES'), { mode: 0o700 });
        for (const [file, entry] of selected) {
            const source = await zip.openReadStreamPromise(entry);
            await pipeline(source, fs.createWriteStream(path.join(directory, file), { flags: 'wx', mode: 0o600 }));
        }
    } finally {
        zip.close();
    }
}

module.exports = { unpackCli };
