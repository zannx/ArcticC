import assert from 'node:assert/strict';

export async function testFrostRelay(browser, url) {
    const page = await browser.newPage({hasTouch: true, viewport: {width: 1080, height: 800}});
    page.setDefaultTimeout(15000);
    const errors = [], localRequests = [];
    page.on('pageerror', error => errors.push(error.message));
    try {
        // The published game must run entirely in the browser, even without the SDK host.
        await page.context().route(u => u.port === '8083' || u.pathname.endsWith('/step'), route => {
            localRequests.push(route.request().url());
            return route.abort();
        });
        await page.goto(url + 'projects.html?category=game&lang=sl');
        await page.click('#play-frost-relay');
        await page.waitForURL(url + 'frost-relay.html?lang=sl');
        await page.waitForSelector('html[lang=sl] canvas#sky');
        await page.waitForSelector('#screen #start:enabled', {timeout: 30000});
        const flying = () => page.locator('#screen[hidden]').waitFor({state: 'attached'});
        const score = () => Number.parseInt(document.getElementById('score').textContent, 10);
        assert.equal(await page.evaluate(score), 0);
        assert.ok((await page.textContent('#fuel')).trim());
        // Observe actual Web Audio starts without relying on an audio output device.
        await page.evaluate(() => {
            window.cues = 0;
            const start = OscillatorNode.prototype.start;
            OscillatorNode.prototype.start = function (...args) {
                const result = start.apply(this, args);
                window.cues++;
                return result;
            };
        });
        await page.click('#sound');
        await page.waitForSelector('#sound[aria-pressed=true]');
        // Once the worker is ready, the entire flight must work offline.
        await page.context().setOffline(true);
        await page.click('#start');
        await flying();

        // The first crystal falls onto the stationary ship. Wait for simulation time,
        // independent of the frame rate or WebAssembly startup speed on the runner.
        await page.waitForFunction(() => Number.parseInt(document.getElementById('score').textContent, 10) >= 1,
            undefined, {timeout: 30000});
        await page.waitForFunction(() => window.cues > 0);
        await page.click('#sound');
        await page.waitForSelector('#sound[aria-pressed=false]');
        assert.ok(await page.locator('#sky').evaluate(canvas =>
            canvas.getContext('2d').getImageData(canvas.width / 2, canvas.height / 2, 1, 1).data[3] > 0));
        await page.keyboard.press('Space');
        await page.waitForSelector('#screen:not([hidden]) #start:enabled');
        const pausedScore = await page.evaluate(score);
        await page.click('#start');
        await flying();
        await page.keyboard.down('ArrowLeft');
        await page.waitForSelector('#left.active');
        await page.keyboard.up('ArrowLeft');
        await page.waitForSelector('#left:not(.active)');
        assert.ok(await page.evaluate(score) >= pausedScore, 'Resume reset the flight');
        await page.click('#pause');
        await page.waitForSelector('#screen:not([hidden]) #start:enabled');

        await page.setViewportSize({width: 320, height: 680});
        assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth),
            'Frost Relay overflows a 320px screen');
        await page.tap('#start');
        await flying();
        // A tap alone can end before the next animation frame. Hold a real touch
        // through a frame and check that releasing it clears pointer capture.
        const touch = await page.context().newCDPSession(page);
        const right = page.locator('#right');
        await right.scrollIntoViewIfNeeded();
        const box = await right.boundingBox();
        assert.ok(box && box.x >= 0 && box.x + box.width <= 320);
        await touch.send('Input.dispatchTouchEvent', {type: 'touchStart',
            touchPoints: [{x: box.x + box.width / 2, y: box.y + box.height / 2}]});
        await page.waitForSelector('#right.active');
        await touch.send('Input.dispatchTouchEvent', {type: 'touchEnd', touchPoints: []});
        await page.waitForSelector('#right:not(.active)');
        await page.tap('#pause');
        await page.waitForSelector('#screen:not([hidden]) #start:enabled');
        assert.deepEqual(localRequests, []);
        assert.deepEqual(errors, []);
    } finally {
        await page.close();
    }
}
