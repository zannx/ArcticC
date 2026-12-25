import assert from 'node:assert/strict';
import {execFileSync} from 'node:child_process';
import {readFile} from 'node:fs/promises';
import {fileURLToPath} from 'node:url';
import {join} from 'node:path';

const python = process.env.PYTHON || (process.platform === 'win32' ? 'python' : 'python3');
const starter = fileURLToPath(new URL('../../Examples/starters/modular/', import.meta.url));

function starterZip(extra = '') {
    return execFileSync(python, ['-c', [
        'import io, sys, pathlib, zipfile',
        'root, extra = pathlib.Path(sys.argv[1]), sys.argv[2]',
        'data = io.BytesIO()',
        'with zipfile.ZipFile(data, "w", zipfile.ZIP_DEFLATED) as z:',
        ' for p in root.rglob("*.arcticc"): z.write(p,p.relative_to(root))',
        ' if extra: z.writestr(extra, "hidden")',
        'sys.stdout.buffer.write(data.getvalue())'
    ].join('\n'), starter, extra]);
}

export async function testWorkspace(browser,url) {
    const page = await browser.newPage();
    page.setDefaultTimeout(45000);
    const errors = [], external = [];
    page.on('pageerror', e => errors.push(e.message));
    page.on('request', req => {
        if (!req.url().startsWith(url) || /private-input|\.arcticc/.test(req.url())) external.push(req.url());
    });
    page.on('dialog', dialog => dialog.accept());
    const source = page.locator('#source');
    const text = id => page.textContent('#' + id);
    const file = name => page.getByRole('button', {name, exact:true});
    const ready = () => page.locator('#status').filter({hasText:/Ready|Pripravljeno/}).waitFor();
    async function run(code) {
        if (code !== undefined) await source.fill(code);
        await page.click('#run');
        await page.locator('#status[data-state=error], #status[data-state=success]').waitFor();
        return await text('output');
    }
    async function create(type, path) {
        await page.click('#add-' + type);
        await page.fill('#item-path', path);
        await page.click('#item-create');
    }
    const open = buffer => page.setInputFiles('#project-upload', {name:'test.zip',mimeType:'application/zip',buffer});
    try {
        await page.goto(url + '?project=1');
        await ready();
        assert.equal(await text('output'), '');
        assert.match(await run(), /Station\n.*\n.*\n4°C → 39\.2°F/);
        for (const width of [1440,1024,800,390,320]) {
            await page.setViewportSize({width,height:780});
            assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth), 'Project width ' + width);
            if (process.env.PLAYGROUND_SCREENSHOTS)
                await page.screenshot({path:join(process.env.PLAYGROUND_SCREENSHOTS,'workspace-' + width + '.png'),fullPage:true});
        }
        await page.setViewportSize({width:1280,height:840});
        await create('folder','math');
        await create('file','math/scale');
        const scale = 'export func twice(n) { return n * 2; }';
        await source.fill(scale);
        await file('weather.arcticc').click();
        await source.fill('import "../math/scale.arcticc" as scale;\nexport func convert(n) { return scale.twice(n); }');
        await file('main.arcticc').click();
        const program = 'import src.weather as air;\nprint(air.convert(21));';
        assert.equal(await run(program),'42');
        await file('scale.arcticc').click();
        assert.equal(await source.inputValue(), scale);
        await run('export func twice(n) {\n  print(;\n}');
        assert.match(await text('error'), /math\/scale\.arcticc.*Line 2/);
        await file('main.arcticc').click();
        await page.click('#error');
        assert.equal(await text('filename'),'math/scale.arcticc');
        await source.fill(scale);
        assert.equal(await run(),'42');
        await page.click('#show-input');
        await page.fill('#input', 'private-input');
        await page.reload();
        await ready();
        assert.equal(await text('output'),'');
        assert.equal(await page.inputValue('#input'),'');
        assert.equal(await run(),'42');
        assert.ok(!await page.evaluate(() => JSON.stringify(localStorage).includes('private-input')));
        for (const path of ['../leak', 'CON', 'SRC/weather','src/Weather.arcticc','/root','src/../test']) {
            await create('file',path);
            assert.ok(await text('item-error'),path);
            await page.keyboard.press('Escape');
        }
        await page.click('#show-input');
        await page.fill('#input','private-input');
        const downloaded = page.waitForEvent('download');
        await page.click('#save-project');
        const data = await readFile(await (await downloaded).path());
        assert.ok(!data.includes('private-input'));
        await file('Delete math/').click();
        assert.equal(await file('scale.arcticc').count(),0);
        await run();
        assert.match(await text('error'), /not found/);
        await open(data);
        await file('scale.arcticc').waitFor();
        assert.equal(await run(),'42');
        await file('main.arcticc').click();
        for (const path of ['../workspace/src/weather.arcticc','dep:private','std:http','/workspace/src/weather.arcticc','main.arcticc']) {
            await run('import "' + path + '" as bad;');
            assert.match(await text('error'), /outside this project|unavailable in the browser|Circular import/,path);
        }
        await source.fill(program);
        await open(starterZip('../leak.arcticc'));
        await page.waitForSelector('#toast:visible');
        assert.equal(await source.inputValue(),program);
        await open(await (await page.request.get(url+'modular.zip')).body());
        await file('trip.test.arcticc').waitFor();
        assert.equal((await run()).trim(),'Lakeside · 25 km');
        await page.goto(url + '?project=1&lang=sl');
        await ready();
        assert.equal(await text('save-project'),'Prenesi ZIP ↓');
        assert.equal(await text('files-heading'),'Datoteke');
        await page.click('#demo-project');
        assert.match(await run(), /Postaja/);
        await page.click('#empty-project');
        assert.equal(await source.inputValue(),'');
        await page.setInputFiles('#folder-upload',starter);
        await file('trip.test.arcticc').waitFor();
        assert.equal((await run()).trim(),'Lakeside · 25 km');
        assert.ok(!(await text('project-tree')).includes('arcticc.json'));
        assert.deepEqual(errors,[]);
        assert.deepEqual(external,[]);
        console.log('Passed browser project edits, nested imports, error jumps, ZIP roundtrip, storage and sandbox checks.');
    } finally { await page.close(); }
}
