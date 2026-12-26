import assert from 'node:assert/strict';

export async function testCatalog(page, url) {
    const viewport = page.viewportSize();
    const rows = await (await page.request.get(url + 'projects.json')).json();
    const examples = rows.filter(p => p.kind === 'example');
    const games = examples.filter(p => p.category === 'game');
    const apps = examples.filter(p => p.category === 'app');
    assert.ok(games.length >= 2 && apps.length >= 2);
    const cards = page.locator('#example-projects article');
    const projects = url + 'projects.html';
    await page.goto(projects);
    await page.waitForSelector('#tools');
    assert.equal(await cards.count(), examples.length);
    for (const width of [320, 390, 800, 1280]) {
        await page.setViewportSize({width, height: 800});
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
        await page.locator('#categories button[data-category="app"]').click({trial: true});
    }
    const gameGuide = await page.locator('#frost-relay').getAttribute('href');
    assert.equal(gameGuide, 'docs-sdk.html#real-time-2d-games');
    const guide = await page.request.get(url + gameGuide);
    assert.ok(guide.ok());
    assert.match(await guide.text(), /id="real-time-2d-games"/);
    await page.click('[data-category="app"]');
    assert.equal(await cards.count(), apps.length);
    await page.click('[data-category="game"]');
    assert.equal(await cards.count(), games.length);
    assert.equal(new URL(page.url()).searchParams.get('category'), 'game');
    await page.selectOption('#lang', 'sl');
    await page.waitForSelector('html[lang=sl] #tools');
    assert.equal(await cards.count(), games.length);
    assert.equal(await page.textContent('#categories [aria-pressed=true]'), 'Igre');
    await page.fill('#filter', 'STAR MAZE');
    assert.equal(await cards.count(), 1);
    assert.equal(await cards.locator('h3').textContent(), 'Zvezdni labirint');
    await page.fill('#filter', 'no-match-for-this-project');
    assert.equal(await cards.count(), 0);
    assert.equal(await page.textContent('#directory-status'), 'Ni zadetkov.');
    await page.click('#reset-filter');
    assert.equal(await cards.count(), examples.length);
    await page.fill('#filter', 'POROCILO');
    assert.ok(await cards.count() >= 1, 'Search with Slovenian diacritics omitted');
    await page.fill('#filter', '@zannx');
    assert.equal(await cards.count(), examples.length);
    const hrefs = await cards.locator('a').evaluateAll(nodes => nodes.map(a => a.getAttribute('href')));
    for (const id of ['game', 'desktop', 'microcontroller']) {
        assert.ok(hrefs.includes('publish.html?template=' + id + '&lang=sl'));
        assert.ok(hrefs.includes('github-' + id + '.zip'));
    }
    for (const zip of new Set(hrefs.filter(href => href.endsWith('.zip')))) {
        const response = await page.request.get(url + zip);
        assert.equal(response.status(), 200, zip);
        assert.equal((await response.body()).toString('ascii', 0, 2), 'PK');
    }

    const demos = hrefs.filter(href => href.startsWith('./?lang=sl#code='));
    assert.equal(demos.length, 2);
    for (const demo of demos) {
        const destination = new URL(demo, projects);
        const code = decodeURIComponent(destination.hash.slice(6));
        assert.ok(examples.some(item => item.demo === code));
        await page.goto(destination.href);
        await page.waitForFunction(() => document.getElementById('status').textContent === 'Ready');
        assert.equal(await page.inputValue('#source'), code);
        assert.equal(await page.textContent('#output'), '', 'Demo waits for explicit Run');
        const game = code.includes('"std:game"');
        if (game) {
            await page.click('#show-input');
            await page.fill('#input', 'd\ns\ns\nd\nd\nw\nw\nd\n');
        }
        await page.click('#run');
        await page.waitForSelector('#run:not(.running)');
        assert.equal(await page.textContent('#error'), '');
        assert.match(await page.textContent('#output'), game ? /Star found in 8 moves!/ : /52 ms  ON\n185 ms  OFF/);
        await page.goto(projects); // Leave the editor before opening another hash link.
    }

    // Exercise independent submissions without relying on or publishing a live project.
    const extra = {...games[0], kind:'community', name:'Polar <b>Quest</b>',
        repository:'https://github.com/example/game', demo:undefined, template:undefined, bundle:undefined};
    await page.route(url + 'projects.json', route => route.fulfill({json:[...rows, extra]}));
    await page.goto(projects + '?category=game');
    await page.waitForSelector('#community-projects article');
    await page.fill('#filter', '@example');
    const indie = page.locator('#community-projects article').last();
    assert.equal(await indie.locator('h3').textContent(), extra.name);
    assert.equal(await indie.locator('b, [download], a[href*="#code="]').count(), 0);
    await page.fill('#filter', '');
    await page.check('#independent');
    assert.equal(await cards.count(), 0);
    assert.equal(new URL(page.url()).searchParams.get('independent'), '1');
    await page.reload();
    await page.waitForSelector('#community-projects article');
    assert.ok(await page.isChecked('#independent'));
    await page.click('#reset-filter');
    assert.equal(await cards.count(), examples.length);
    const listed = await (await page.request.get(url + 'independent.json')).json();
    assert.deepEqual(listed, rows.filter(p => p.kind === 'community'));
    await page.click('.review summary');
    await page.fill('#repo', 'https://github.com/example/game');
    await page.fill('#revision', 'abcde'.repeat(8));
    await page.fill('#entry', '../private.arcticc');
    await page.click('#candidate button');
    assert.equal(await page.locator('#preview a').count(), 0);
    await page.fill('#entry', 'src/čaj.arcticc');
    await page.click('#candidate button');
    const draft = new URL(await page.locator('#preview a').last().getAttribute('href'));
    assert.equal(draft.pathname, '/zannx/ArcticC/issues/new');
    assert.equal(draft.searchParams.get('repository'), 'https://github.com/example/game');
    assert.ok(draft.searchParams.get('evidence').includes('/src/%C4%8Daj.arcticc'));
    assert.equal(await page.inputValue('#preview textarea'), draft.searchParams.get('evidence'));
    await page.fill('#revision', '');
    assert.equal(await page.locator('#preview textarea').count(), 0);
    assert.equal(await page.locator('#preview a').count(), 0);
    await page.unroute(url + 'projects.json');
    await page.setViewportSize(viewport);
    console.log('Passed app/game catalog, bilingual search, downloads, two live demos and independent submissions.');
}
