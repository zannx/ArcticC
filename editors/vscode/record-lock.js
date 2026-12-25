'use strict';

const fs = require('node:fs/promises');
const path = require('node:path');
const { randomUUID } = require('node:crypto');
const { setTimeout: delay } = require('node:timers/promises');

// Each extension host has its own process. Publish a nonempty directory by
// rename so there is never a live lock without an identifiable owner.
async function clearAbandonedLock(lock) {
    try {
        const entries = await fs.readdir(lock);
        if (entries.length) {
            const owner = entries[0];
            const match = /^(\d+)-[a-f0-9-]{36}$/.exec(owner);
            if (entries.length !== 1 || !match || Number(match[1]) < 1) return;
            try {
                process.kill(Number(match[1]), 0); // Existence probe only.
                return;
            } catch (error) {
                if (error.code !== 'ESRCH') return;
            }
            // Only remove the exact dead owner's marker. Another waiter may
            // already have replaced this directory with a new, live lock.
            await fs.unlink(path.join(lock, owner));
        }
        await fs.rmdir(lock);
    } catch (error) {
        if (!['ENOENT', 'ENOTEMPTY', 'EEXIST'].includes(error.code)) throw error;
    }
}

async function withRecordLock(root, action) {
    const lock = path.join(root, 'current.lock');
    const owner = process.pid + '-' + randomUUID();
    const pending = path.join(root, owner + '.pending');
    await fs.mkdir(pending, { mode: 0o700 });
    let held = false;
    try {
        await fs.writeFile(path.join(pending, owner), '', { flag: 'wx', mode: 0o600 });
        const deadline = Date.now() + 10000;
        for (;;) {
            try {
                await fs.rename(pending, lock);
                held = true;
                break;
            } catch (error) {
                if (!['EEXIST', 'ENOTEMPTY', 'EPERM', 'EACCES'].includes(error.code)) throw error;
                if (Date.now() >= deadline) throw new Error('Another ArcticC window is still updating the CLI.');
                await clearAbandonedLock(lock);
                await delay(25 + Math.random() * 50);
            }
        }
        return await action();
    } finally {
        // Move our directory out of the way before removing its marker.
        if (held) await fs.rename(lock, pending);
        await fs.rm(path.join(pending, owner), { force: true });
        await fs.rmdir(pending);
    }
}

module.exports = { withRecordLock };
