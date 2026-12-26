import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createServer } from 'node:http';
import { extname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';
import { testExport } from './export.mjs';
import { testCup } from './cup.mjs';
import { testPeople } from './people.mjs';
import { testCatalog } from './catalog.mjs';
import { testHandbook } from './handbook.mjs';
import { testFrostRelay } from './frost-relay.mjs';
import { testPublish } from './publish.mjs';
import { testEcosystem, testResume } from './ecosystem.mjs';
import { testCourse } from './learn.mjs';
import { testWorkspace } from './workspace.mjs';

const root = process.env.PLAYGROUND_SITE ? resolve(process.env.PLAYGROUND_SITE)
    : fileURLToPath(new URL('../dist/', import.meta.url));
const mime = { '.js':'text/javascript', '.css':'text/css', '.svg':'image/svg+xml',
    '.wasm':'application/wasm', '.html':'text/html', '.json':'application/json' };
const requests = [];
// Serve at a subpath, as on a GitHub project page.
const server = createServer(async (req, res) => {
    try {
        requests.push(req.url);
        const url = new URL(req.url, 'http://localhost');
        assert.ok(url.pathname.startsWith('/ArcticC/'));
        const file = decodeURIComponent(url.pathname.slice(9)) || 'index.html';
        const path = resolve(root, file === 'docs' ? 'docs.html' : file);
        assert.ok(!relative(root, path).startsWith('..'));
        const body = await readFile(path);
        res.writeHead(200, {'Content-Type': mime[extname(path)] || 'application/octet-stream'});
        res.end(body);
    } catch { res.writeHead(404).end(); }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const url = 'http://127.0.0.1:' + server.address().port + '/ArcticC/';
let browser;
try {
    browser = await chromium.launch();
    const page = await browser.newPage({viewport:{width:1440, height:900},
        permissions:['clipboard-read', 'clipboard-write']});
    page.setDefaultTimeout(15000);
    const errors = [];
    page.on('pageerror', error => {
        const detail = page.url() + '\n' + (error.stack || error.message);
        console.error(detail);
        errors.push(detail);
    });
    page.on('console', message => { if (message.type() === 'error') console.error(message.text()); });
    const text = id => page.locator('#' + id).textContent();
    const status = word => page.waitForFunction(
        value => document.getElementById('status').textContent.includes(value), word);
    async function run(code) {
        if (code !== undefined) await page.fill('#source', code);
        await page.click('#run');
        await page.waitForFunction(() => !document.getElementById('run').classList.contains('running'));
        return text('output');
    }
    await page.goto(url);
    await page.waitForFunction(() => document.getElementById('status').dataset.state);
    assert.equal(await text('error'), '');
    assert.match(await text('output'), /-28 °C  →  -18.4 °F/);
    await page.waitForSelector('#paint .kw');
    for (const [width, height] of [[1440,900], [390,844], [320,680], [800,800]]) {
        await page.setViewportSize({width,height});
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
        assert.equal(await page.locator('.first-lesson a:visible').count(), 2);
        if (process.env.PLAYGROUND_SCREENSHOTS)
            await page.screenshot({path:join(process.env.PLAYGROUND_SCREENSHOTS,'playground-' + width + '.png'), fullPage:true});
    }
    await page.setViewportSize({width:1280, height:840});
    await page.fill('#source', 'print("draft");');
    page.once('dialog', dialog => dialog.dismiss());
    await page.locator('.first-lesson a[lang="sl"]').click();
    assert.equal(page.url(), url);
    assert.equal(await page.inputValue('#source'), 'print("draft");');
    page.on('dialog', dialog => dialog.accept());
    const outputs = ['Hello, ArcticC!', 'Welcome to Tromsø!', 'Najnižja temperatura je -17 °C.', 'Total: 13', '22 °C'];
    for (const [i, expected] of outputs.entries()) {
        await page.selectOption('#example', String(i + 1));
        if (expected.startsWith('Najnižja')) assert.match(await page.inputValue('#source'), /izpiši\(/);
        const result = await run();
        assert.equal(await text('error'), '');
        assert.equal(result.trim(), expected);
    }
    assert.equal(await run('#jezik sl\nizpiši("Živjo"); izpisi("!"); print(1);'), 'Živjo!1');
    await page.click('#show-input');
    await page.fill('#input', 'independent-input');
    assert.equal(await run('print(readLine());'), 'independent-input');
    await page.click('#share');
    const link = await page.evaluate(() => navigator.clipboard.readText());
    assert.match(link, /#code=/);
    assert.ok(!link.includes('independent-input'));
    await page.goto('about:blank');
    await page.goto(link);
    await status('Ready');
    assert.equal(await text('output'), '');
    assert.equal(await page.inputValue('#source'), 'print(readLine());');
    assert.ok(requests.every(path => !path.includes('readLine')));
    await run('local a = 1;\nprint(;\n');
    assert.match(await text('error'), /Line 2/);
    await page.click('#error');
    assert.ok(await page.evaluate(() => document.activeElement.id === 'source'));
    assert.equal(await run('import "std:game" as game; import "std:ui" as ui; import "std:board" as board; ' +
        'print(len(game.route(game.grid([[".","*"]]), [0,0], [1,0]))); print(ui.sparkline([0,7],0,7)); ' +
        'print(board.elapsed(3,4294967290));'), '1▁█9');
    for (const source of ['import "std:http" as http;', 'import "std:web" as web;', 'import "./hidden.arcticc" as localFile;',
        '__stdlib("http." + "get", []);', '__fs_readText("private");', 'sleep(1);']) {
        await run(source);
        assert.match(await text('error'), /unavailable in the browser/, source);
    }
    const literal = '<b>safe</b>';
    assert.equal(await run('print("' + literal + '");'), literal);
    assert.equal(await page.locator('#output b, #paint b').count(), 0);
    const long = await run('while (true) { print("0123456789"); }');
    assert.equal(long.length, 65536);
    assert.match(await text('error'), /65,536/);
    await page.fill('#source', 'while (true) { }');
    await page.click('#run');
    await status('Running');
    await page.click('#run');
    await status('Stopped');
    await page.click('#run');
    await status('4 second limit');
    assert.equal(await run('print(6 * 7);'), '42');
    await page.click('#clear');
    assert.equal(await text('output'), '');
    await page.click('#libraries');
    assert.ok((await text('series')).includes(url + 'registry/'));
    await page.keyboard.press('Escape');
    for (const path of ['source.zip', 'community.zip', 'arcticc-starter.zip',
        'desktop.zip', 'microcontroller.zip', 'game.zip', 'registry/index.json',
        'school-kit.zip', 'sdk.zip', 'ecosystem.json', 'registry/catalog.json',
        'registry/sensor-units/1.0.0.json', 'registry/series/1.0.0.json', 'registry/telemetry/1.0.0.json']) {
        const response = await page.request.get(url + path);
        assert.equal(response.status(), 200);
        assert.ok((await response.body()).length > 100);
    }
    await testHandbook(page, root, url);
    await page.goto(url + 'docs.html');
    const guidePages = await page.locator('#chapters a').evaluateAll(nodes => nodes.map(a => a.href));
    assert.ok(guidePages.length >= 12);
    for (const chapter of guidePages) {
        await page.goto(chapter);
        assert.ok(await page.isVisible('article h1'), chapter);
        const missing = await page.locator('a[href^="#"]').evaluateAll(anchors =>
            anchors.filter(a => a.hash && !document.getElementById(decodeURIComponent(a.hash.slice(1)))).map(a => a.hash));
        assert.deepEqual(missing, [], chapter);
    }
    await page.fill('#find', 'slovenian keyword aliases');
    await page.click('#matches a');
    await page.waitForURL(url + 'docs-language-reference.html#slovenian-keyword-aliases');
    assert.ok(await page.isVisible('#slovenian-keyword-aliases'));
    await page.goto(url + 'docs-course.html');
    assert.equal(await page.locator('article a[href^="./?lesson="]').count(), 64);
    for (const path of ['docs.html', 'docs-language-reference.html', 'docs-standard-library.html', 'projects.html']) {
        await page.goto(url + path);
        for (const width of [320, 390, 800, 1280]) {
            await page.setViewportSize({width, height:840});
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), path + ' at ' + width);
        }
    }
    await page.waitForSelector('#example-projects a');
    assert.ok(await page.locator('#example-projects article').count() >= 2);
    for (const project of await page.locator('#example-projects article').all()) {
        assert.match(await project.locator('a[href^="https://github.com/"]').first().getAttribute('href'), /^https:\/\/github\.com\//);
        assert.match(await project.locator('.card-top a').getAttribute('href'), /^people\.html\?author=/);
    }
    await page.goto(url + 'docs.html');
    const example = (await page.locator('article pre code').first().textContent()).trim();
    await page.click('article a[href="./?example=temperature-change"]');
    await status('Completed');
    assert.equal(await page.inputValue('#source'), example);
    assert.equal(await text('output'), '7');
    assert.equal(await run(example.replace('afternoon = 3', 'afternoon = 5')), '9');
    await page.click('#reset');
    assert.equal(await page.inputValue('#source'), example);
    for (const path of ['docs.html', 'docs']) {
        await page.goto(url + path);
        assert.equal(await page.locator('a.try').count(), 2, path);
        await page.locator('a.try').first().click();
        await status('Ready');
        assert.equal(await run(), '7');
    }
    await testPublish(page, url);
    await testCatalog(page, url);
    await testFrostRelay(browser, url);
    await testWorkspace(browser, url);
    await testCup(browser, url);
    await testExport(browser, url);
    await testPeople(page, url);
    await testEcosystem(page, url);
    await testCourse(page, url);
    await testResume(page, url);
    assert.deepEqual(errors, []);
    console.log('Passed: 7 examples, four widths, input, sharing, limits, restart, diagnostics, downloads and Frost Relay.');
} finally {
    await browser?.close();
    server.close();
}
