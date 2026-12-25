import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {mkdtemp, readFile, rm} from 'node:fs/promises';
import {createServer} from 'node:http';
import {tmpdir} from 'node:os';
import {join, extname, relative, resolve} from 'node:path';

export async function testExport(browser, url) {
    const page = await browser.newPage({viewport:{width:375,height:790}});
    const errors = [];
    page.on('pageerror', e => errors.push(e.message));
    const temp = await mkdtemp(join(tmpdir(), 'arcticc-app-'));
    const server = createServer(async (req, res) => {
        try {
            const file = resolve(temp, decodeURIComponent(new URL(req.url, 'http://localhost').pathname.slice(1)));
            assert.ok(!relative(temp, file).startsWith('..'));
            const body = await readFile(file);
            const types = {'.js':'text/javascript', '.css':'text/css', '.wasm':'application/wasm', '.html':'text/html'};
            res.writeHead(200, {'Content-Type':types[extname(file)] || 'application/octet-stream'}).end(body);
        } catch { res.writeHead(404).end(); }
    });
    try {
        await page.goto(url + '?lang=sl');
        await page.waitForSelector('#run:enabled');
        await page.click('#show-input');
        await page.fill('#input', 'DO-NOT-EXPORT-THIS');
        const dialog = page.locator('#export-dialog');
        const status = page.locator('#export-status');
        async function open(code) {
            if (await dialog.isVisible()) await page.keyboard.press('Escape');
            await page.fill('#source', code);
            await page.click('#export');
            await dialog.waitFor();
        }
        async function download(kind) {
            const file = page.waitForEvent('download', {timeout:60000});
            await page.click('#export-' + kind);
            const result = await Promise.race([file, status.filter({hasText:/^(?!Pripravljam).+/}).waitFor({timeout:60000})
                .then(async () => {
                    const text = await status.textContent();
                    assert.match(text, /^Pripravljeno/);
                    return file;
                })]);
            return result.path();
        }
        await open('print("needs a browser");');
        // A click immediately after opening the dialog must already have a destination.
        const tab = page.context().waitForEvent('page', {timeout:10000});
        await page.click('#try-site');
        const example = await tab;
        await example.waitForLoadState('domcontentloaded');
        assert.match(await example.inputValue('#source'), /std:page/);
        await example.close();
        await page.click('#export-wasm');
        await status.filter({hasText:/function/i}).waitFor();
        assert.equal(await dialog.evaluate(el => el.scrollWidth <= el.clientWidth + 1), true);
        for (const kind of ['wasm','site']) {
            const link = page.locator('#try-' + kind + '[href]');
            await link.waitFor();
            const code = decodeURIComponent((await link.getAttribute('href')).split('#code=')[1]);
            const file = kind === 'wasm' ? 'wasm/measure' : 'site/main';
            const original = await readFile(new URL('../../Examples/sdk/' + file + '.arcticc', import.meta.url), 'utf8');
            assert.equal(code, original.replace(/\r\n/g, '\n'));
            await open(code);
            if (kind === 'wasm') {
                const {instance, module} = await WebAssembly.instantiate(await readFile(await download(kind)));
                assert.deepEqual(WebAssembly.Module.imports(module), []);
                assert.equal(instance.exports.energy(3,10), 150);
                assert.equal(instance.exports.energy(-3,10), 0);
                assert.equal(instance.exports.sumSquares(5), 55);
            } else {
                await page.keyboard.press('Escape');
                await page.click('#run');
                await page.click('#preview-page');
                assert.equal(await page.frameLocator('#site-preview').locator('h1').textContent(), 'Gorske postaje');
                assert.equal(await page.getAttribute('#site-preview', 'sandbox'), '');
                await page.keyboard.press('Escape');
                await page.click('#export');
                const path = await download('zip');
                // Only unpack this build's trusted test artifact, into a fresh temp directory.
                execFileSync(process.env.PYTHON || (process.platform === 'win32' ? 'python' : 'python3'),
                             ['-m', 'zipfile', '-e', path, temp]);
                assert.equal(await readFile(join(temp,'main.arcticc'), 'utf8'), code.replace(/\r\n/g, '\n'));
            }
        }
        await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
        const host = 'http://127.0.0.1:' + server.address().port;
        const external = [];
        page.on('request', req => { if (!req.url().startsWith(host + '/')) external.push(req.url()); });
        await page.goto(host + '/index.html');
        await page.waitForSelector('#run:enabled');
        assert.equal(await page.inputValue('#input'), '');
        assert.equal(await page.textContent('#output'), '');
        await page.click('#run');
        await page.waitForSelector('#preview:visible');
        const frame = page.frameLocator('#preview');
        assert.equal(await frame.locator('h1').textContent(), 'Gorske postaje');
        assert.equal(await frame.locator('tbody tr').count(), 3);
        assert.equal(await page.getAttribute('#preview', 'sandbox'), '');
        assert.equal(await frame.locator('a[href],script').count(), 0);
        await page.click('#toggle');
        assert.match(await page.textContent('#output'), /6\.3 °C/);
        assert.deepEqual(external, []);
        assert.deepEqual(errors, []);
        console.log('Passed numeric WASM compilation and independent browser app ZIP launched on a separate origin.');
    } finally {
        await page.close();
        if (server.listening) server.close();
        await rm(temp, {recursive:true,force:true});
    }
}
