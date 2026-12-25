import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { once } from 'node:events';
import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';
import { join } from 'node:path';

async function pair(page, program) {
    // Always use --dry-run. The real CLI receives the browser's POST, without gh or any credentials.
    const dll = fileURLToPath(new URL('../../ArcticC/bin/Release/net10.0/ArcticC.dll', import.meta.url));
    const cli = spawn('dotnet', [dll, 'github', 'Snow_1', '--playground', '--dry-run'],
        {stdio:['ignore', 'pipe', 'pipe'], windowsHide:true, timeout:30000});
    let stdout = '', stderr = '';
    const closed = once(cli, 'close');
    try {
        const code = await new Promise((resolve, reject) => {
            cli.stdout.setEncoding('utf8').on('data', chunk => {
                stdout += chunk;
                const m = /Pairing code: (\d+-[A-F0-9]{32})/.exec(stdout);
                if (m) resolve(m[1]);
            });
            cli.stderr.on('data', chunk => { stderr += chunk; });
            closed.then(() => reject(new Error('CLI pairing failed. Build the Release CLI first. ' + stderr)), reject);
        });
        await page.fill('#pub-pair', code);
        await page.click('#pub-send');
        await page.waitForFunction(() => document.getElementById('pub-message').textContent.includes('CLI je prejel'));
        const [exit] = await closed;
        assert.equal(exit, 0, stderr);
        assert.ok(stdout.includes(program), 'CLI did not preserve the UTF-8 editor program');
        assert.ok(!stdout.includes('do-not-publish-this-input'));
        assert.ok(stdout.includes('Nothing sent to GitHub.'));
        assert.equal(await page.inputValue('#pub-pair'), '');
        assert.ok(await page.isDisabled('#pub-send'));
    } finally { if (cli.exitCode === null) cli.kill(); }
}

export async function testPublish(page, url) {
    const viewport = page.viewportSize();
    const widths = async selector => {
        for (const width of [320, 390, 800, 1280]) {
            await page.setViewportSize({width, height:830});
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'page ' + width);
            assert.ok(await page.locator(selector).evaluate(node => node.scrollWidth <= node.clientWidth), selector + width);
        }
    };
    await page.goto(url + 'publish.html?template=desktop&lang=sl');
    await page.waitForSelector('#pub-copy:enabled');
    assert.equal(await page.textContent('h1'), 'Začni projekt');
    assert.equal(await page.inputValue('#pub-starter'), 'desktop');
    assert.equal(await page.textContent('#pub-command'), 'arcticc github my-desktop --starter desktop');
    assert.match(await page.textContent('.pub-summary'), /layout.arcticui/);
    await page.check('#pub-template');
    await page.check('#pub-public');
    await page.click('#pub-copy');
    assert.equal(await page.evaluate(() => navigator.clipboard.readText()),
        'arcticc github my-desktop --starter desktop --template --public');
    await widths('#starter-form');
    if (process.env.PLAYGROUND_SCREENSHOTS)
        await page.screenshot({path:join(process.env.PLAYGROUND_SCREENSHOTS,'publish-starter.png'),fullPage:true});
    for (const name of ['game','microcontroller','desktop']) {
        await page.selectOption('#pub-starter', name);
        await page.waitForSelector('#pub-copy:enabled');
        assert.equal(await page.getAttribute('#pub-download','href'), 'github-' + name + '.zip');
        const text = await (await page.request.get(url + 'starters/' + name + '/main.arcticc.txt')).text();
        assert.equal(await page.textContent('#pub-code'), text);
        assert.equal(await page.textContent('#pub-command'), 'arcticc github my-' + name + ' --starter ' + name + ' --template --public');
    }
    await page.selectOption('#lang','en');
    await page.waitForSelector('html[lang=en] #pub-copy:enabled');
    assert.equal(await page.textContent('h1'), 'Start a project');
    await page.goto(url + '?lang=sl');
    await page.waitForSelector('#source');
    assert.equal(await page.locator('nav a[href^="projects.html"]').getAttribute('href'), 'projects.html?lang=sl');
    const program = 'izpiši("<img src=x onerror=alert(1)> Ž");';
    await page.fill('#source', program);
    await page.locator('#input').evaluate(input => { input.value = 'do-not-publish-this-input'; });
    await page.click('#publish');
    assert.equal(await page.textContent('#publish-title'), 'Objavi na GitHubu');
    assert.equal(await page.textContent('#pub-code'), program);
    assert.equal(await page.locator('#pub-code img').count(), 0);
    assert.ok(!page.url().includes('img'));
    assert.equal(await page.textContent('#pub-command'), 'arcticc github my-arcticc --playground');
    await page.fill('#pub-name','unsafe & echo x');
    assert.ok(await page.isDisabled('#pub-copy'));
    assert.equal(await page.textContent('#pub-command'), '—');
    await page.fill('#pub-name','Snow_1');
    await page.fill('#pub-pair','65536-' + 'A'.repeat(32));
    assert.ok(await page.isDisabled('#pub-send'));
    await page.check('#pub-public');
    assert.equal(await page.inputValue('#pub-pair'), '');
    assert.equal(await page.textContent('#pub-file'), 'arcticc github Snow_1 --file main.arcticc --public');
    await page.uncheck('#pub-public');
    const [download] = await Promise.all([page.waitForEvent('download'), page.click('#pub-download')]);
    assert.equal(download.suggestedFilename(), 'main.arcticc');
    assert.equal(await readFile(await download.path(), 'utf8'), program);
    await widths('#publish-dialog');
    if (process.env.PLAYGROUND_SCREENSHOTS)
        await page.screenshot({path:join(process.env.PLAYGROUND_SCREENSHOTS, 'publish-dialog.png')});
    await pair(page, program);
    await page.keyboard.press('Escape');
    await page.waitForSelector('#publish-dialog', {state:'hidden'});
    assert.equal(await page.inputValue('#source'), program);
    await page.goto(url);
    await page.click('#publish');
    assert.equal(await page.textContent('#publish-title'), 'Publish to GitHub');
    await page.click('#pub-close');
    await page.setViewportSize(viewport);
    console.log('Passed: GitHub starter selection, private previews, download and browser → local CLI dry run.');
}
