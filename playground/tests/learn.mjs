import assert from 'node:assert/strict';
import { lessons, modules, progressKey } from '../site/course.js';

export async function testCourse(page, url) {
    const feedback = page.locator('#feedback');
    const done = page.locator('#progress .done');
    const ready = () => page.waitForFunction(() => document.getElementById('status').textContent === 'Ready');
    const idle = () => page.waitForSelector('#run:not(.running)');
    async function check(expected) {
        await page.click('#verify');
        await idle();
        assert.equal(await feedback.getAttribute('data-state'), expected,
            [page.url(), await feedback.textContent(), await page.textContent('#error')].join(' '));
    }

    for (const [lang, text] of [['sl', 'Začni v slovenščini'], ['en', 'Start in English']]) {
        await page.goto(url);
        // Let the home example finish loading the runtime before navigating away.
        await page.waitForSelector('#status[data-state="success"]');
        await page.getByRole('link', {name: text, exact: true}).click();
        await page.waitForURL(url + '?lesson=signal&lang=' + lang);
        await ready();
        assert.equal(await page.textContent('#lesson-title'), lessons[0][lang].title);
        assert.equal(await page.inputValue('#source'), lessons[0][lang].starter);
        assert.equal(await page.textContent('#verify span'), lang === 'sl' ? 'Preveri' : 'Check');
        assert.ok(await page.isHidden('.first-lesson'));
    }
    assert.equal(await page.locator('#example optgroup').count(), modules.length);
    assert.equal(await page.locator('#example option').count(), lessons.length);
    assert.equal(await page.locator('#progress button').count(), modules[0].lessons.length);
    await page.locator('#progress button').nth(1).click();
    assert.equal(await page.inputValue('#example'), '1');
    assert.equal(await page.evaluate(() => document.activeElement.getAttribute('aria-current')), 'step');
    await page.selectOption('#example', '0');
    assert.equal(await page.textContent('#output'), '');
    assert.equal(await page.inputValue('#source'), lessons[0].en.starter);
    await check('error');
    assert.equal(await done.count(), 0);
    assert.ok(await page.isHidden('#next'));

    // Make the edit in the same event turn so a fast worker cannot finish first.
    await page.fill('#source', lessons[0].en.solution);
    await page.evaluate(() => {
        document.getElementById('verify').click();
        const field = document.getElementById('source');
        field.value = 'print("changed");';
        field.dispatchEvent(new Event('input', { bubbles: true }));
    });
    await idle();
    assert.equal(await page.textContent('#output'), 'OK');
    assert.notEqual(await feedback.getAttribute('data-state'), 'success');
    assert.equal(await done.count(), 0);

    await page.fill('#source', 'while (true) { }');
    await page.click('#verify');
    await page.click('#run.running');
    await idle();
    assert.equal(await done.count(), 0);
    await page.fill('#source', lessons[0].en.solution);
    await page.click('#run');
    await idle();
    assert.equal(await page.textContent('#output'), 'OK');
    assert.equal(await done.count(), 0, 'An ordinary run should not mark the lesson complete');
    await page.fill('#source', lessons[0].en.starter);

    for (const lang of ['en', 'sl']) {
        if (lang === 'sl') {
            await page.selectOption('#lang', lang);
            assert.equal(await done.count(), 0, 'Progress belongs to the selected language');
            await page.selectOption('#example', '0');
        }
        for (const [index, lesson] of lessons.entries()) {
            const params = new URL(page.url()).searchParams;
            const content = lesson[lang];
            const group = modules.find(m => m.lessons.includes(lesson));
            assert.equal(params.get('lesson'), lesson.id);
            assert.equal(params.get('lang'), lang);
            assert.ok((await page.textContent('#level')).startsWith(group[lang]));
            assert.equal(await done.count(), group.lessons.indexOf(lesson));
            assert.equal(await page.getAttribute('#learn-link', 'href'), 'academy.html?lang=' + lang);
            assert.equal(await page.inputValue('#example'), String(index));
            assert.equal(await page.textContent('#lesson-title'), content.title);
            assert.equal(await page.inputValue('#source'), content.starter);
            assert.equal(await page.textContent('#answer'), content.solution);

            if (lang === 'en' && lesson.id === 'station') {
                // A constant answer gives the right label for Bled but fails the second case.
                await page.fill('#source', 'print("[Bled]");');
                await check('error');
                assert.match(await feedback.textContent(), /Črni Vrh/);
                assert.ok(await page.isHidden('#next'));
                assert.equal(await done.count(), 1);
                await page.selectOption('#example', '0');
                await page.selectOption('#example', String(index));
                assert.equal(await page.inputValue('#source'), 'print("[Bled]");', 'Keep drafts between lessons');
                assert.equal(await feedback.textContent(), '');
            }
            if (lang === 'sl' && lesson === group.lessons.at(-1)) {
                const previous = page.viewportSize();
                await page.click('#hint-label');
                await page.click('#answer-label');
                for (const width of [390, 320]) {
                    await page.setViewportSize({width, height: 720});
                    const run = await page.locator('#run').boundingBox();
                    const pick = await page.locator('#example').boundingBox();
                    assert.ok(run.y >= pick.y + pick.height, 'Run overlaps lesson picker');
                    await page.locator('#run').click({trial: true});
                    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
                        'Course overflows at ' + width + ' px');
                }
                await page.setViewportSize(previous);
            }

            await page.fill('#source', content.solution);
            await check('success');
            assert.equal(await page.evaluate(key => localStorage.getItem(key), progressKey(lang, lesson)), 'ok');
            assert.equal(await page.textContent('#error'), '');
            const last = index === lessons.length - 1;
            assert.equal(await page.isVisible('#next'), !last);
            assert.equal(await page.isVisible('#finish'), last);
            if (!last) await page.click('#next');
        }
        assert.equal(await done.count(), modules.at(-1).lessons.length);
        assert.equal(await page.locator('#example option').evaluateAll(options =>
            options.filter(o => o.textContent.startsWith('✓')).length), lessons.length);
        assert.equal(new URL(await page.getAttribute('#finish', 'href'), url).href, url + 'projects.html');
        await page.reload();
        await ready();
        assert.equal(await done.count(), modules.at(-1).lessons.length);
        await page.selectOption('#example', '0');
        assert.equal(await done.count(), modules[0].lessons.length);
        assert.equal(await page.textContent('#output'), '');
    }

    const shared = 'print("review first");';
    await page.goto(url + '?lesson=station&lang=sl#code=' + encodeURIComponent(shared));
    await ready();
    assert.equal(await page.inputValue('#source'), shared);
    assert.ok(await page.isHidden('#verify'));
    assert.equal(await page.textContent('#output'), '');
    console.log('Passed course checks in English and Slovenian, saved progress, cancellation and sharing.');
}
