'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const https = require('node:https');
const { Readable } = require('node:stream');
const { EventEmitter } = require('node:events');
const { createHash } = require('node:crypto');
const { latestRelease, downloadPackage, compareVersions } = require('../releases');

const bytes = Buffer.from('fake CLI');
const version = '1.0.1';
const url = 'https://github.com/zannx/ArcticC/releases/download/v1.0.1/ArcticC.1.0.1.nupkg';
const pkg = { version, url, size: bytes.length, sha256: createHash('sha256').update(bytes).digest('hex') };
const asset = { name: 'ArcticC.1.0.1.nupkg', state: 'uploaded', size: pkg.size,
    browser_download_url: url, digest: 'sha256:' + pkg.sha256 };
const stable = { tag_name: 'v1.0.1', draft: false, prerelease: false, assets: [{ name: 'SHA256SUMS' }, asset] };

function mockGitHub(t, ...replies) {
    const requests = [];
    t.mock.method(https, 'get', (target, options, onResponse) => {
        requests.push(String(target));
        const source = replies.shift();
        assert.ok(source, 'Unexpected HTTP request');
        if (source instanceof Error) throw source;
        const { statusCode = 200, location, data = '' } = source;
        const response = Readable.from([Buffer.from(data)]);
        onResponse(Object.assign(response, { statusCode, headers: { location } }));
        return new EventEmitter();
    });
    return requests;
}

test('stable versions compare numerically', () => {
    assert.equal(compareVersions('1.10.0', '1.9.9'), 1);
    assert.equal(compareVersions('1.0.10', '1.0.10'), 0);
    assert.equal(compareVersions('1.99.99', '2.0.0'), -1);
    for (const bad of [null, '1.2', '1.0.0-rc', '1.0.0+build', '01.2.3', '1.2.3/..', '1.2.9007199254740993'])
        assert.throws(() => compareVersions(version, bad), /stable/);
});

test('selects the exact CLI, follows one GitHub asset redirect and verifies the bytes', async t => {
    const location = 'https://release-assets.githubusercontent.com/download?sig=private';
    const requests = mockGitHub(t, { data: JSON.stringify(stable) }, { statusCode: 302, location }, { data: bytes });
    const release = await latestRelease();
    assert.deepEqual(release, pkg);
    assert.deepEqual(await downloadPackage(release), bytes);
    assert.deepEqual(requests, ['https://api.github.com/repos/zannx/ArcticC/releases/latest', url, location]);
});

test('rejects malformed, unstable, unavailable or mismatched GitHub metadata', async t => {
    const bad = [
        null, { draft: true }, { prerelease: true }, { tag_name: 'v1.0.1-beta.1' },
        { tag_name: '1.0.1' }, { tag_name: 'v2.0.0' }, { assets: [] }, { assets: [asset, asset] },
        ...[{ state: 'open' }, { browser_download_url: url.replace('zannx', 'other') },
            { size: 0 }, { size: 1000000000 }, { digest: undefined }, { digest: 'sha256:abc' },
            { digest: 'md5:' + pkg.sha256 }].map(fields => ({ assets: [{ ...asset, ...fields }] }))
    ];
    mockGitHub(t, { data: '{' }, { statusCode: 403 }, { statusCode: 302, location: url },
        ...bad.map(changes => ({ data: JSON.stringify(changes && { ...stable, ...changes }) })));
    await assert.rejects(latestRelease(), /metadata/);
    await assert.rejects(latestRelease(), /HTTP 403/);
    await assert.rejects(latestRelease(), /HTTP 302/);
    for (const _ of bad) await assert.rejects(latestRelease(), /stable|package/);
});

test('rejects an oversized response, truncation and same-size corruption', async t => {
    mockGitHub(t, { data: Buffer.alloc(1024 * 1024 + 1) }, { data: Buffer.alloc(pkg.size + 1) },
        { data: bytes.subarray(1) }, { data: Buffer.alloc(pkg.size) });
    await assert.rejects(latestRelease(), /size limit/);
    await assert.rejects(downloadPackage(pkg), /size limit/);
    await assert.rejects(downloadPackage(pkg), /SHA-256/);
    await assert.rejects(downloadPackage(pkg), /SHA-256/);
});

test('rejects an arbitrary package URL and redirects outside the signed asset host', async t => {
    const targets = ['http://release-assets.githubusercontent.com/file', 'https://evil.example/',
        'https://release-assets.githubusercontent.com.evil.example/', 'https://a@release-assets.githubusercontent.com/',
        'https://release-assets.githubusercontent.com:3000/'];
    const requests = mockGitHub(t, ...targets.map(location => ({ statusCode: 302, location })));
    await assert.rejects(downloadPackage({ ...pkg, url: targets[0] }), /Invalid/);
    for (const _ of targets) await assert.rejects(downloadPackage(pkg), /redirect/);
    assert.deepEqual(requests, targets.map(() => url));
});

test('never exposes a signed download URL in transport errors', async t => {
    const location = 'https://release-assets.githubusercontent.com/file?token=private';
    mockGitHub(t, { statusCode: 302, location }, new Error(location));
    await assert.rejects(downloadPackage(pkg), error => /network/.test(error.message) && !error.message.includes('private'));
});
