import assert from 'node:assert/strict';

export async function testPeople(page, url) {
    const viewport = page.viewportSize();
    const fit = async () => {
        for (const width of [320, 390, 800, 1280]) {
            await page.setViewportSize({width, height:800});
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'Directory width ' + width);
        }
    };
    const people = url + 'people.html';
    const authors = await (await page.request.get(url + 'people.json')).json();
    const maintainer = authors.find(a => a.owner === 'zannx');
    assert.ok(maintainer.tasks.length > 0);
    await page.goto(url + 'projects.html?lang=sl');
    await page.locator('#example-projects .card-top a').first().click();
    await page.waitForSelector('.profile');
    assert.equal(await page.textContent('.profile h2'), '@zannx');
    assert.equal(await page.locator('.profile ~ .grid .entry').count(),
        maintainer.projects.length + maintainer.libraries.length);
    await fit();
    const ticket = new URL(await page.locator('.profile ~ .grid .task a[href*="issues/new"]').first().getAttribute('href'));
    assert.equal(ticket.origin + ticket.pathname, 'https://github.com/zannx/ArcticC/issues/new');
    assert.equal(ticket.searchParams.get('template'), 'collaboration.yml');
    assert.equal(ticket.searchParams.get('task'), maintainer.tasks[0].title_sl);
    assert.match(ticket.searchParams.get('project'), /\/blob\/[\da-f]{40}\//);
    await page.locator('.entry a[href^="community.html"]').first().click();
    await page.waitForSelector('#catalog article');
    assert.equal(await page.inputValue('#filter'), maintainer.libraries[0]);
    await page.locator('#start a[href^="people.html"]').click();
    await page.waitForSelector('#directory');
    await fit();
    await page.selectOption('#area', 'game');
    assert.ok(await page.locator('.task.game').count() > 0);
    assert.equal(await page.locator('.task:not(.game)').count(), 0);
    await page.fill('#filter', 'najkrajsima');
    assert.equal(await page.locator('.task').count(), 1);
    await page.reload();
    await page.waitForSelector('.task');
    assert.equal(await page.inputValue('#filter'), 'najkrajsima');
    await page.click('#authors');
    await page.fill('#filter', 'NE-OBSTAJA-999');
    assert.equal(await page.textContent('#status-line'), 'Ni zadetkov.');
    await page.fill('#filter', 'SENSOR-UNITS');
    await page.locator('.person h3 a').first().click();
    await page.waitForSelector('.profile');
    await page.selectOption('#lang','en');
    await page.waitForSelector('html[lang=en] .profile');
    assert.equal(await page.textContent('.profile p'), maintainer.bio);
    await page.goto(people + '?author=unknown-account');
    await page.waitForSelector('#status-line:not(:empty)');
    assert.equal(await page.locator('.profile').count(), 0);
    assert.equal(await page.textContent('#status-line'), 'This author is not listed.');
    await page.setViewportSize(viewport);
    console.log('Passed: bilingual profiles, contribution drafts, author search, topic filters and library navigation.');
}
