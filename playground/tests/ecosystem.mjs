import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { lessons } from '../site/course.js';

export async function testEcosystem(page, url) {
    const viewport = page.viewportSize();
    async function fit() {
        for (const width of [320, 390, 800, 1280]) {
            await page.setViewportSize({width, height: 800});
            assert.ok((await page.locator('#lang').boundingBox()).height < 60, 'Language picker overlaps content');
            if (width === 320 && await page.locator('.hub').count()) {
                assert.ok((await page.locator('header').boundingBox()).height < 105, 'Mobile navigation wraps to three rows');
                await page.locator('nav a[href^="community.html"]').click({trial: true});
            }
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
                'Horizontal scrolling at ' + width + ' on ' + page.url());
        }
    }
    for (const lang of ['en', 'sl']) {
        for (const role of ['worksheet', 'teacher']) {
            await page.goto(url + role + '-' + lang + '.html');
            assert.ok(await page.locator('table').count() >= 2);
            assert.equal(await page.locator('h2[id^="b-"]').count(), 1);
            assert.equal(await page.locator('h2[id^="c-"]').count(), 1);
            assert.equal(await page.locator('html').getAttribute('lang'), lang);
        }
    }
    await page.goto(url + 'academy.html');
    await page.waitForSelector('#modules article');
    assert.equal(await page.locator('#modules article').count(), 4);
    assert.equal(await page.locator('#modules details a').count(), 32);
    assert.equal(await page.locator('#tasks article').count(), 3);
    const classroom = async (lang, heading) => {
        for (const [selector, name] of [['#schools .primary', 'school-kit.zip'],
            ['#schools a[download]:not(.primary)', 'challenge-relay-' + lang + '.zip'],
            ['#contest .primary', 'contest-kit.zip']]) {
            assert.equal(await page.locator(selector).getAttribute('href'), name);
            assert.ok((await page.request.get(url + name)).ok(), name);
        }
        const guide = await page.locator('#contest a:not([download])').getAttribute('href');
        assert.equal(guide, 'docs-challenges.html#' + heading);
        const html = await (await page.request.get(url + 'docs-challenges.html')).text();
        assert.ok(html.includes('id="' + heading + '"'));
    };
    await classroom('en', 'team-contest');
    await page.locator('#modules summary').first().click();
    await fit();
    await page.selectOption('#lang', 'sl');
    await page.waitForURL(url + 'academy.html?lang=sl');
    await page.waitForSelector('#modules article');
    assert.equal(await page.locator('#modules h3').first().textContent(), 'Vremenska postaja');
    await classroom('sl', 'tekmovanje-v-parih');
    assert.equal(await page.locator('#start a').first().getAttribute('href'), './?lesson=signal&lang=sl');
    await page.locator('#tasks a').first().click();
    await page.waitForFunction(() => document.getElementById('status').textContent === 'Ready');
    const check = async state => {
        await page.click('#verify');
        await page.waitForSelector('#run:not(.running)');
        assert.equal(await page.getAttribute('#feedback', 'data-state'), state,
            [page.url(), await page.textContent('#feedback'), await page.textContent('#error')].join(' '));
    };
    assert.equal(await page.locator('#answer').count(), 0);
    await check('error');
    await fit();
    for (const lang of ['sl', 'en']) {
        await page.selectOption('#lang', lang);
        await page.selectOption('#example', '0');
        for (const id of ['ascent', 'uptime', 'battery']) {
            const folder = new URL('../../community/challenges/' + id + '/', import.meta.url);
            const task = JSON.parse(await readFile(new URL('task.json', folder), 'utf8'));
            assert.equal(await page.inputValue('#source'), task[lang].starter);
            const file = 'challenge-' + id + '-' + lang + '.zip';
            assert.equal(await page.getAttribute('#project-download', 'href'), file);
            assert.ok((await page.request.get(url + file)).ok());
            await page.fill('#source', await readFile(new URL('solution-' + lang + '.arcticc', folder), 'utf8'));
            await check('success');
            if (id !== 'battery') await page.click('#next');
        }
        assert.equal(await page.getAttribute('#finish', 'href'), url + 'academy.html?lang=' + lang + '#challenges');
    }
    await page.click('#finish');
    await page.waitForSelector('#tasks h3');
    assert.equal(await page.locator('#tasks h3').evaluateAll(nodes => nodes.filter(n => n.textContent.startsWith('✓')).length), 3);
    assert.match(await page.textContent('#score'), /^0 \/ 32 /);
    await page.goto(url + 'community.html?lang=sl');
    await page.waitForSelector('#catalog article');
    await page.waitForSelector('#counts strong');
    assert.ok(await page.locator('#catalog article').count() >= 3);
    const data = await (await page.request.get(url + 'ecosystem.json')).json();
    assert.equal(Number(await page.locator('#counts strong').first().textContent()),
        data.repositories.reduce((n, r) => n + r.paths.length, 0));
    await page.locator('#catalog summary').first().click();
    await fit();
    await page.fill('#filter', 'no matches here');
    assert.equal(await page.locator('#catalog article').count(), 0);
    await page.fill('#filter', '@zannx ODCITKE');
    assert.equal(await page.locator('#catalog article').count(), 1);
    assert.match(await page.locator('#catalog article h3').textContent(), /sensor-units/);
    await page.selectOption('#library-source', 'bundled');
    assert.equal(await page.locator('#catalog article').count(), 0);
    await page.fill('#filter', '');
    assert.equal(await page.locator('#catalog article').count(), 2);
    await page.locator('#series-1\\.0\\.0 summary').click();
    await page.locator('#catalog details a').filter({hasText:'telemetry@1.0.0'}).click();
    await page.waitForSelector('#catalog article h3');
    assert.equal(await page.locator('#catalog h3').first().textContent(), 'telemetry');
    assert.equal(await page.inputValue('#filter'), 'telemetry');
    await page.fill('#filter', 'sensor-units');
    const command = 'arcticc install sensor-units@1.0.0 --registry ' + url + 'registry/';
    const entry = page.locator('#catalog article').filter({has: page.getByText('sensor-units', {exact:true})}).first();
    assert.equal(await entry.locator('select').inputValue(), '1.1.0');
    await entry.locator('select').selectOption('1.0.0');
    assert.equal(new URL(page.url()).hash, '#sensor-units-1.0.0');
    await page.reload();
    await page.waitForSelector('#catalog article select');
    assert.equal(await entry.locator('select').inputValue(), '1.0.0');
    assert.equal(await entry.locator(':scope > code').textContent(), command);
    await entry.locator(':scope > .actions button').click();
    assert.equal(await page.evaluate(() => navigator.clipboard.readText()), command);
    const items = await (await page.request.get(url + 'registry/catalog.json')).json();
    const item = items.find(row => row.name === 'sensor-units' && row.version === '1.0.0');
    assert.match(item.sha256, /^[0-9a-f]{64}$/);
    await entry.locator('summary').click();
    await entry.locator('details button').first().click();
    assert.equal(await page.evaluate(() => navigator.clipboard.readText()), command + ' --sha256 ' + item.sha256);
    await entry.locator('select').selectOption('1.1.0');
    const updated = items.find(row => row.name === 'sensor-units' && row.version === '1.1.0');
    await entry.locator('details button').last().click();
    assert.equal(await page.evaluate(() => navigator.clipboard.readText()),
        'arcticc pkg upgrade sensor-units@1.1.0 --dry-run --registry ' + url + 'registry/ --sha256 ' + updated.sha256);
    await fit();
    await page.locator('#start a').first().click();
    await page.waitForSelector('#submit-a-library');
    await page.setViewportSize(viewport);
    console.log('Passed academy and challenge navigation, 6 solutions, 4 widths, catalog, install command and totals.');
}

export async function testResume(page, url) {
    await page.goto(url + 'academy.html?lang=sl');
    await page.waitForSelector('#score:not(:empty)');
    assert.match(await page.textContent('#score'), /^32 \/ 32 /);
    await page.evaluate(id => localStorage.removeItem('arcticc.course.1.sl.' + id), lessons[9].id);
    await page.reload();
    await page.waitForSelector('#modules article');
    assert.equal(await page.locator('#start a').first().getAttribute('href'), './?lesson=' + lessons[9].id + '&lang=sl');
}
