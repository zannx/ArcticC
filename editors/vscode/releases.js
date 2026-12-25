'use strict';

const https = require('node:https');
const { createHash } = require('node:crypto');

const latest = 'https://api.github.com/repos/zannx/ArcticC/releases/latest';
const maxPackageBytes = 32 * 1024 * 1024;

function versionParts(version) {
    const parts = typeof version === 'string' ? version.split('.', 4) : [];
    if (parts.length !== 3 || !parts.every(part => /^(0|[1-9]\d*)$/.test(part) && Number.isSafeInteger(Number(part))))
        throw new Error('Expected a stable ArcticC version in the form X.Y.Z.');
    return parts.map(Number);
}

function compareVersions(a, b) {
    const left = versionParts(a);
    const right = versionParts(b);
    return Math.sign(left[0] - right[0] || left[1] - right[1] || left[2] - right[2]);
}

function validatePackage({ version, url, size, sha256 }) {
    versionParts(version);
    if (url !== `https://github.com/zannx/ArcticC/releases/download/v${version}/ArcticC.${version}.nupkg` ||
        !Number.isSafeInteger(size) || size <= 0 || size > maxPackageBytes ||
        typeof sha256 !== 'string' || !/^[a-f0-9]{64}$/.test(sha256))
        throw new Error('Invalid ArcticC package URL, size or SHA-256 digest on GitHub.');
}

class DownloadError extends Error {}

function get(url, signal) {
    return new Promise((resolve, reject) => {
        https.get(url, { signal, headers: { 'User-Agent': 'ArcticC-VSCode' } }, resolve).once('error', reject);
    });
}

async function download(url, limit, timeout) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeout);
    let response;
    try {
        response = await get(url, controller.signal);
        // Only a package can redirect, once, to GitHub's signed asset endpoint.
        if (url !== latest && [301, 302, 303, 307, 308].includes(response.statusCode)) {
            response.destroy();
            const location = new URL(response.headers.location);
            if (location.protocol !== 'https:' || location.host !== 'release-assets.githubusercontent.com' ||
                location.username || location.password)
                throw new DownloadError('Unexpected GitHub release download redirect.');
            response = await get(location, controller.signal);
        }
        if (response.statusCode !== 200)
            throw new DownloadError(`GitHub returned HTTP ${response.statusCode} while fetching ArcticC.`);
        const chunks = [];
        let received = 0;
        for await (const chunk of response) {
            received += chunk.length;
            if (received > limit)
                throw new DownloadError('The ArcticC download exceeded its size limit.');
            chunks.push(chunk);
        }
        return Buffer.concat(chunks, received);
    } catch (error) {
        if (error instanceof DownloadError) throw error;
        // Transport errors can include the signed redirect URL.
        throw new Error(controller.signal.aborted
            ? 'The ArcticC download from GitHub timed out.'
            : 'Could not download ArcticC from GitHub. Check your network connection.');
    } finally {
        clearTimeout(timer);
        response?.destroy();
    }
}

async function latestRelease() {
    const body = await download(latest, 1024 * 1024, 15000);
    let release;
    try {
        release = JSON.parse(body.toString('utf8'));
    } catch {
        throw new Error('GitHub returned invalid ArcticC release metadata.');
    }
    if (release?.draft !== false || release.prerelease !== false ||
        typeof release.tag_name !== 'string' || !release.tag_name.startsWith('v') || !Array.isArray(release.assets))
        throw new Error('Expected a published stable ArcticC release on GitHub.');
    const version = release.tag_name.slice(1);
    versionParts(version);
    const matches = release.assets.filter(asset => asset?.name === `ArcticC.${version}.nupkg`);
    if (matches.length !== 1 || matches[0].state !== 'uploaded')
        throw new Error('The latest ArcticC release does not have a unique uploaded CLI package.');
    const asset = matches[0];
    const sha256 = typeof asset.digest === 'string' && asset.digest.startsWith('sha256:')
        ? asset.digest.slice(7).toLowerCase() : undefined;
    const result = { version, url: asset.browser_download_url, size: asset.size, sha256 };
    validatePackage(result);
    return result;
}

async function downloadPackage(release) {
    validatePackage(release);
    const { url, size, sha256 } = release;
    const bytes = await download(url, size, 90000);
    if (bytes.length !== size || createHash('sha256').update(bytes).digest('hex') !== sha256)
        throw new Error('The downloaded ArcticC CLI does not match the GitHub release size or SHA-256 digest.');
    return bytes;
}

module.exports = { latestRelease, downloadPackage, compareVersions };
