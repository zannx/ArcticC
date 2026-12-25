import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { lessons, modules, progressKey } from '../site/course.js';

const cli = fileURLToPath(new URL('../../ArcticC/bin/Release/net10.0/ArcticC.dll', import.meta.url));
const dir = mkdtempSync(join(tmpdir(), 'arcticc-course-'));
const file = join(dir, 'lesson.arcticc');
const ids = new Set();
let programs = 0, runs = 0;

function execute(label, args, input = '') {
    const result = spawnSync('dotnet', [cli, ...args, file], {
        // Avoid inheriting a legacy console input code page on Windows.
        cwd: dir, input, encoding: 'utf8', windowsHide: true, timeout: 10000
    });
    if (result.error) throw result.error;
    assert.equal(result.status, 0, `${label}: ${result.stderr || result.stdout}`);
    assert.equal(result.stderr, '', label);
    return result.stdout;
}

try {
    assert.equal(lessons.length, 32);
    assert.deepEqual(modules.map(group => group.id), ['weather', 'trail', 'robot', 'network']);
    assert.deepEqual(lessons, modules.flatMap(group => group.lessons));
    for (const group of modules) {
        assert.equal(group.lessons.length, 8, group.id);
        assert.ok(group.en && group.sl, group.id);
    }
    assert.equal(progressKey('sl', lessons[0]), 'arcticc.course.1.sl.signal');
    for (const { id, cases, ...translations } of lessons) {
        assert.match(id, /^[a-z][a-z0-9-]*$/);
        assert.ok(!ids.has(id), `Duplicate lesson ${id}`);
        ids.add(id);
        assert.ok(cases.length > 0, id);
        assert.equal(new Set(cases.map(c => c.input)).size, cases.length, id);
        for (const { input, output } of cases) {
            assert.equal(typeof input, 'string', id);
            assert.equal(typeof output, 'string', id);
        }
        for (const lang of ['en', 'sl']) {
            const content = translations[lang];
            assert.notEqual(content.starter, content.solution, `${id} ${lang} starter`);
            for (const key of ['title', 'intro', 'task', 'hint', 'starter', 'solution']) {
                assert.match(content[key], /\S/, `${id} ${lang} ${key}`);
            }
            for (const key of ['starter', 'solution']) {
                const label = `${id} ${lang} ${key}`;
                if (lang === 'sl') {
                    assert.match(content[key], /^#jezik sl\n/, label);
                    assert.match(content[key], /izpiši\(/, label);
                }
                writeFileSync(file, content[key]);
                execute(label, ['check', '--strict']);
                programs++;
                let passed = 0;
                for (const { input, output } of cases) {
                    const test = `${label} input ${JSON.stringify(input)}`;
                    const actual = execute(test, ['run'], input);
                    runs++;
                    if (key === 'solution') assert.equal(actual, output, test);
                    if (actual === output) passed++;
                }
                if (key === 'starter') assert.ok(passed < cases.length, `${label} already solves the task`);
            }
        }
    }
    console.log(`Passed ${ids.size} lessons in English and Slovenian, ${programs} strict checks and ${runs} runs.`);
} finally {
    rmSync(dir, { recursive: true, force: true });
}
