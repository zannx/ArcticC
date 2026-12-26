import assert from 'node:assert/strict';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';

export async function testHandbook(page, root, url) {
    const viewport = page.viewportSize();
    const handbook = url + 'handbook/';
    await page.goto(handbook + 'index.html');
    for (const width of [320, 390, 800, 1280]) {
        await page.setViewportSize({width, height: 850});
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    }
    await page.keyboard.press('/');
    assert.ok(await page.locator('#find').evaluate(input => input === document.activeElement));
    await page.fill('#find', 'krmilnik');
    await page.waitForSelector('#matches a[href^="docs-sola.html"]');
    await page.keyboard.press('Escape');
    assert.ok(await page.locator('#matches').isHidden());
    await page.fill('#find', 'slovenian keyword aliases');
    await page.keyboard.press('Enter');
    await page.waitForURL(handbook + 'docs-language-reference.html#slovenian-keyword-aliases');
    const localPages = await page.locator('#chapters a').evaluateAll(nodes => nodes.map(a => a.href));
    for (const path of localPages) {
        const response = await page.request.get(path);
        assert.equal(response.status(), 200, path);
    }
    // A file URL has no HTTP host. No modules or fetch requests are needed.
    const offline = await page.context().browser().newPage();
    offline.setDefaultTimeout(6000);
    try {
        await offline.route(/^https?:/, route => route.abort());
        await offline.goto(pathToFileURL(join(root, 'handbook', 'index.html')).href);
        await offline.fill('#find', 'arcticc desktop');
        await offline.locator('#matches a[href^="docs-desktop.html"]').first().click();
        await offline.waitForSelector('article h1');
        assert.equal(await offline.locator('#chapters a[aria-current]').textContent(), 'Desktop controls');
        await offline.locator('#chapters a[href="docs.html"]').click();
        assert.equal(await offline.locator('article a[href*="?example="]').first().getAttribute('href'),
            'https://zannx.github.io/ArcticC/?example=temperature-change');
        const href = await offline.locator('a.try').first().getAttribute('href');
        assert.ok(href.startsWith('https://zannx.github.io/ArcticC/#code='));
    } finally {
        await offline.close();
    }
    await page.setViewportSize(viewport);
    console.log('Passed standalone documentation, online and offline navigation, full-text search and mobile widths.');
}
