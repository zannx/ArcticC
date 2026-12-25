import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';

// Known round 150 results verified with the offline score.py. These values live
// only in the test suite. No issue is opened and no roster entries are written.
const answers = {
    ascent: ['38/142', '385/400', '451/461', '1295/1284'],
    uptime: ['1/3', '1/3', '3/4', '11/7'],
    battery: ['3/10', '0/14', '26/36', '32/32']
};

export async function testCup(browser, url) {
    for (const lang of ['en', 'sl']) {
        const context = await browser.newContext({viewport:{width:lang === 'sl' ? 320 : 1280, height:800}});
        try {
            const page = await context.newPage();
            page.setDefaultTimeout(30000);
            const errors = [], blocked = [];
            page.on('pageerror', error => errors.push(error.message));
            const alias = 'Polar-7', privateMarker = 'CUP_TEST_SOURCE_ONLY';
            // Even a regression in the draft button must never contact GitHub.
            await context.route(/^https?:\/\//, route => {
                const request = route.request(), target = new URL(request.url());
                if (target.origin !== new URL(url).origin || !['GET', 'HEAD'].includes(request.method()) ||
                    target.href.includes(alias) || target.href.includes(privateMarker)) {
                    blocked.push(request.method() + ' ' + target.origin + target.pathname);
                    return route.abort();
                }
                return route.continue();
            });

            const board = await (await page.request.get(url + 'relay-cup.json')).json();
            const round = await (await page.request.get(url + 'round-150.json')).json();
            const projects = await (await page.request.get(url + 'projects.json')).json();
            assert.equal(board.round, 150);
            assert.equal(round.round, 150);
            assert.deepEqual(Object.keys(round.tasks).sort(), Object.keys(answers).sort());
            for (const cases of Object.values(round.tasks)) assert.equal(cases.length, 4);
            await page.goto(url + 'cup.html?lang=' + lang);
            await page.waitForSelector('#check:enabled');
            assert.equal(await page.getAttribute('html', 'lang'), lang);
            const link = page.locator('#review');
            assert.ok(await link.isHidden());
            await page.waitForFunction(() => document.querySelector('#leaders').textContent.trim().length > 0);
            if (!board.leaders.length) assert.equal(await page.locator('#leaders a[href*="/issues/"]').count(), 0);
            assert.equal(await page.locator('#leaders .row').count(), board.leaders.length);
            await page.waitForFunction(() => document.querySelector('#gallery').textContent.trim().length > 0);
            for (const project of projects.filter(p => p.kind === 'example'))
                assert.ok(!(await page.textContent('#gallery')).includes(project[lang === 'sl' ? 'name_sl' : 'name']),
                    'First-party examples stay outside the independent gallery');
            const proposal = new URL(await page.getAttribute('#share-project', 'href'), page.url());
            assert.equal(proposal.origin + proposal.pathname, 'https://github.com/zannx/ArcticC/issues/new');
            assert.equal(proposal.searchParams.get('template'), 'project-showcase.yml');

            let points = 0;
            for (const task of Object.keys(answers)) {
                const path = new URL('../../community/challenges/' + task + '/solution-' + lang + '.arcticc', import.meta.url);
                const code = (await readFile(path, 'utf8')) + '\n° ' + privateMarker + ' °\n';
                await page.click('#task-' + task);
                await page.fill('#program', code);
                await page.click('#check');
                await page.waitForSelector('#check:enabled');
                points += 4;
                assert.equal((await page.textContent('#points')).trim(), points + ' / 12');
            }
            await page.fill('#team', '7pole');
            assert.equal(await page.locator('#team').evaluate(input => input.checkValidity()), false);
            if (await page.isEnabled('#submit')) await page.click('#submit');
            assert.ok(await link.isHidden());
            await page.fill('#team', alias);
            const [download] = await Promise.all([page.waitForEvent('download'), page.click('#entry')]);
            const json = JSON.parse(await readFile(await download.path(), 'utf8'));
            assert.deepEqual(json, {round:150, answers}, 'Answer file contains only round and answers');
            assert.ok(await link.isHidden());

            const before = page.url();
            await page.click('#submit');
            await link.waitFor({state:'visible'});
            const issue = new URL(await link.getAttribute('href'));
            assert.equal(issue.origin + issue.pathname, 'https://github.com/zannx/ArcticC/issues/new');
            assert.equal(issue.searchParams.get('template'), 'relay-cup.yml');
            assert.equal(issue.searchParams.get('team'), alias);
            assert.deepEqual(JSON.parse(issue.searchParams.get('answers')), json);
            assert.ok(!issue.href.includes(privateMarker), 'Do not share the program in a review link');
            assert.equal(page.url(), before);
            assert.equal(context.pages().length, 1, 'Preparing an issue does not navigate or open GitHub');
            for (const width of [320, 390, 800, 1280]) {
                await page.setViewportSize({width, height:800});
                assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
                    'Relay Cup ' + lang + ' at ' + width);
            }

            // Changing the selected solution invalidates any score and draft based on it.
            await page.fill('#program', 'print("0/0");');
            await page.waitForFunction(() => document.querySelector('#points').textContent.trim() !== '12 / 12');
            assert.ok(await link.isHidden());
            await page.reload();
            await page.waitForSelector('#check:enabled');
            assert.equal((await page.textContent('#points')).trim(), '0 / 12');
            assert.ok(!(await page.inputValue('#program')).includes(privateMarker));
            assert.ok(await link.isHidden());
            assert.deepEqual(blocked, [], 'Relay Cup must keep programs, answers and team aliases local');
            assert.deepEqual(errors, []);
        } finally {
            await context.close();
        }
    }
    console.log('Passed Relay Cup round 150 in both languages, mobile widths, private downloads and issue drafts.');
}
