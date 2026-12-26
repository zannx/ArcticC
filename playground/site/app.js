import {staticPage} from './static-page.js';
import {setupExport} from './export.js';
import {setupPublish} from './publish.js';
import {examples} from './examples.js';
import {openCourse} from './learn.js';
import {openWorkspace} from './workspace.js';

const $ = id => document.getElementById(id);
const source = $('source'), input = $('input'), run = $('run'), picker = $('example');
const output = $('output'), error = $('error'), status = $('status'), paint = $('paint');
const kinds = ['kw', 'directive', 'string', 'num', 'comment', 'op', 'punct', 'invalid'];
let worker, startupTimer, deadline, started, ready = false, running = false;
let revision = 0, edition = 0, pending = false, highlightTimer, toastTimer, lastRun, failedAt;
let selected = 0;
let project, exercise, checking = false;
const params = new URLSearchParams(location.search);
if (params.get('lang') === 'sl') {
    const game = $('play-frost-relay');
    $('open-workspace').textContent = 'Datoteke projekta ↗';
    $('open-workspace').href = '?project=1&lang=sl';
    $('preview-page').textContent = 'Predogled strani ↗';
    $('page-heading').textContent = 'Predogled spletne strani';
    game.lang = 'sl';
    game.textContent = 'Igraj Frost Relay';
    game.href = 'frost-relay.html?lang=sl';
}
setupPublish(source);
setupExport(source);

function showStatus(text, state = '') {
    status.textContent = project?.messages[text] ?? text;
    status.dataset.state = state;
}
function toast(text) {
    $('toast').textContent = text;
    $('toast').hidden = false;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => $('toast').hidden = true, 2500);
}
function showInput(show) {
    $('show-input').setAttribute('aria-pressed', show);
    $('show-output').setAttribute('aria-pressed', !show);
    $('result').hidden = $('clear').hidden = $('copy-output').hidden = show;
    input.hidden = !show;
    if (show) input.focus();
}
$('preview-page').onclick = () => {
    $('site-preview').srcdoc = staticPage(output.textContent);
    $('page-dialog').showModal();
};
$('page-dialog').onclose = () => $('site-preview').removeAttribute('srcdoc');
function clearOutput() {
    $('preview-page').hidden = true;
    output.textContent = $('time').textContent = error.textContent = '';
    error.hidden = true;
    $('result').scrollTop = 0;
    lastRun = undefined;
    if (ready && !running) showStatus('Ready');
}
function cursor() {
    const start = source.selectionStart;
    const prefix = source.value.slice(0, start);
    $('cursor').textContent = 'Ln ' + prefix.split('\n').length + ', Col ' + (start - prefix.lastIndexOf('\n'));
}
function syncScroll() {
    paint.style.transform = 'translate(' + -source.scrollLeft + 'px,' + -source.scrollTop + 'px)';
    $('numbers').style.transform = 'translateY(' + -source.scrollTop + 'px)';
}
function colorize(spans) {
    const code = source.value;
    const fragment = document.createDocumentFragment();
    let offset = 0;
    for (const token of spans.split(';')) {
        if (!token) continue;
        const [start, length, kind] = token.split(',').map(Number);
        if (start > offset) fragment.append(code.slice(offset, start));
        const span = document.createElement('span');
        span.className = kinds[kind];
        span.textContent = code.slice(start, start + length);
        fragment.append(span);
        offset = start + length;
    }
    fragment.append(code.slice(offset) + '\n');
    paint.replaceChildren(fragment);
    syncScroll();
}
function highlight() {
    if (ready && !running) worker.postMessage({type: 'highlight', revision, source: source.value});
}
function dirty() {
    const example = exercise?.example ?? examples[selected];
    return source.value !== example.code.join('\n') || input.value !== (example.input || '');
}
function changed() {
    // Autostart only the bundled example. Edits during startup require an explicit run.
    if (!running) pending = false;
    ++edition;
    exercise?.resetFeedback();
    $('modified').hidden = !!project || !dirty();
    if (lastRun !== undefined && !running) showStatus('Edited · run again');
    refreshEditor();
}
// Switching files changes highlighting, but keeps diagnostics from this run valid.
function refreshEditor() {
    ++revision;
    colorize('');
    $('numbers').textContent = source.value.split('\n').map((_, i) => i + 1).join('\n');
    cursor();
    clearTimeout(highlightTimer);
    highlightTimer = setTimeout(highlight, 80);
}
function loadExample(index, draft) {
    if (running) cancel();
    selected = index;
    picker.value = index;
    const example = draft ?? exercise?.example ?? examples[index];
    source.value = example.code.join('\n');
    input.value = example.input || '';
    source.setSelectionRange(0, 0);
    source.scrollTop = source.scrollLeft = 0;
    clearOutput();
    showInput(false);
    changed();
}
function busy(value) {
    running = value;
    run.classList.toggle('running', value);
    const labels = exercise?.labels ?? project?.labels ?? {stop: 'Stop', run: 'Run'};
    run.querySelector('span').textContent = value ? labels.stop : labels.run;
    run.querySelector('use').setAttribute('href', value ? '#stop' : '#play');
    run.title = value ? labels.stop : labels.run + ' (Ctrl / ⌘ + Enter)';
    $('clear').disabled = $('copy-output').disabled = value;
    $('verify').disabled = value;
    if (!value) clearTimeout(deadline);
}
function shutdown() {
    worker?.terminate();
    worker = undefined;
    ready = pending = false;
    checking = false;
    clearTimeout(startupTimer);
    busy(false);
}
function unavailable() {
    shutdown();
    showStatus('Runtime unavailable · Run to retry', 'error');
}
function start() {
    try {
        worker = new Worker(new URL('worker.js', import.meta.url), {type: 'module'});
    } catch { unavailable(); return; }
    startupTimer = setTimeout(unavailable, 45000);
    worker.onerror = () => running ? cancel('Program stopped unexpectedly') : unavailable();
    worker.onmessage = ({ data }) => {
        switch (data.type) {
            case 'ready':
                clearTimeout(startupTimer);
                ready = true;
                highlight();
                if (pending) execute();
                else if (status.dataset.state !== 'error') showStatus('Ready');
                break;
            case 'tokens':
                if (data.revision === revision) colorize(data.spans);
                break;
            case 'result':
                busy(false);
                output.textContent = data.Output;
                $('preview-page').hidden = !!data.Error || !/^\s*<!doctype\s+html\s*>/i.test(data.Output);
                $('time').textContent = Math.round(performance.now() - started) + ' ms';
                if (data.Error) {
                    failedAt = [data.Line, data.Column, data.File];
                    error.textContent = (data.File ? data.File + ' · ' : '') +
                        (data.Line ? (project?.labels.line ?? 'Line') + ' ' + data.Line + ', ' +
                            (project?.labels.column ?? 'column') + ' ' + data.Column + '\n' : '') + data.Error;
                    error.hidden = false;
                    showStatus('Error', 'error');
                } else showStatus('Completed', 'success');
                if (lastRun !== edition) showStatus('Edited · run again');
                else if (data.check) {
                    exercise.finish(data);
                    if (!data.check.passed && !data.Error) showStatus('Output differs', 'error');
                }
                checking = false;
                highlight();
                break;
            case 'failed':
                if (running) cancel('Program stopped unexpectedly');
                else unavailable();
                break;
            case 'unavailable':
                unavailable();
                break;
        }
    };
}
function cancel(reason = 'Stopped') {
    shutdown();
    showStatus(reason, 'error');
    start();
}
function execute() {
    clearOutput();
    showInput(false);
    if (!ready) {
        pending = true;
        showStatus('Loading runtime…');
        busy(true);
        if (!worker) start();
        return;
    }
    pending = false;
    busy(true);
    lastRun = edition;
    showStatus('Running…');
    started = performance.now();
    worker.postMessage(checking
        ? {type: 'check', source: source.value, cases: exercise.cases}
        : {type: 'run', source: source.value, files: project?.files(), input: input.value});
    deadline = setTimeout(() => cancel('Stopped · 4 second limit'), 4000);
}
function restart() {
    if (running) cancel();
    else execute();
}
run.onclick = restart;
$('verify').onclick = () => {
    if (!exercise || running) return;
    exercise.resetFeedback();
    checking = true;
    execute();
};
document.addEventListener('keydown', event => {
    if ((event.ctrlKey || event.metaKey) && event.key === 'Enter' && !document.querySelector('dialog[open]')) {
        event.preventDefault();
        restart();
    }
});
source.addEventListener('scroll', syncScroll);
source.addEventListener('input', () => {
    project?.edit();
    changed();
});
input.addEventListener('input', changed);
document.addEventListener('selectionchange', cursor);
source.addEventListener('selectionchange', cursor);
$('show-input').onclick = () => showInput(true);
$('show-output').onclick = () => showInput(false);
$('clear').onclick = clearOutput;
error.onclick = () => {
    if (lastRun !== edition || !failedAt[0]) return;
    if (project && !project.select(failedAt[2])) return;
    const lines = source.value.split('\n');
    const start = lines.slice(0, failedAt[0] - 1).reduce((n, line) => n + line.length + 1, 0);
    const offset = start + failedAt[1] - 1;
    source.focus();
    source.setSelectionRange(offset, offset + 1);
    source.scrollTop = Math.max(0, (failedAt[0] - 3) * parseFloat(getComputedStyle(source).lineHeight));
};
$('libraries').onclick = () => $('library-info').showModal();
$('help').onclick = () => $('guide').showModal();
for (const name of ['series', 'telemetry']) {
    $(name).textContent = 'arcticc pkg add ' + name + '@1.0.0 --registry ' + new URL('registry/', location.href).href;
}
async function copy(text, message) {
    try {
        await navigator.clipboard.writeText(text);
        toast(message);
    } catch {
        const dialog = $('copy-link');
        const field = dialog.querySelector('textarea');
        field.value = text;
        dialog.showModal();
        field.select();
    }
}
$('copy-output').onclick = () => copy(output.textContent + error.textContent, 'Output copied');
$('share').onclick = () => {
    const url = new URL(location.href);
    url.search = '';
    url.hash = 'code=' + encodeURIComponent(source.value);
    copy(url.href, 'Link copied · includes your code');
};
$('download').onclick = () => {
    const link = document.createElement('a');
    link.href = URL.createObjectURL(new Blob([source.value], {type:'text/plain;charset=utf-8'}));
    link.download = 'main.arcticc';
    link.click();
    setTimeout(() => URL.revokeObjectURL(link.href), 1000);
};
examples.forEach(({name}, index) => picker.add(new Option(name, index)));
for (const link of document.querySelectorAll('.first-lesson a')) {
    link.addEventListener('click', event => {
        if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey || !dirty()) return;
        const message = link.lang === 'sl'
            ? 'Začneš prvo vajo? Neshranjena koda in vnos bosta izgubljena.'
            : 'Start the first lesson? Your unsaved code and input will be lost.';
        if (!confirm(message)) event.preventDefault();
    });
}
picker.onchange = () => {
    if (dirty() && !confirm('Replace your current code and input?')) picker.value = selected;
    else loadExample(Number(picker.value));
};
$('reset').onclick = () => {
    if (!dirty() || confirm('Reset this example and its input?')) loadExample(selected);
};
function sharedCode() {
    if (!location.hash.startsWith('#code=')) return false;
    try {
        if (location.hash.length > 32768 * 9 + 6) throw new RangeError();
        const code = decodeURIComponent(location.hash.slice(6));
        if (code.length > 32768) throw new RangeError();
        examples.push({name:'Shared program', code:code.split('\n')});
        picker.add(new Option('Shared program', examples.length - 1));
        loadExample(examples.length - 1);
        toast('Review this shared program before running it');
    } catch { toast('Invalid or oversized link'); }
    return true;
}
if (/Mac|iPhone|iPad/.test(navigator.platform)) run.querySelector('kbd').textContent = '⌘ ↵';
project = openWorkspace(source, refreshEditor, changed, toast, () => {
    if (running) cancel();
    clearOutput();
    input.value = '';
    showInput(false);
});
if (project) busy(false);
else {
    exercise = openCourse(loadExample);
    const exampleId = params.get('example');
    const index = examples.findIndex(item => item.id === exampleId);
    loadExample(exercise?.index ?? Math.max(0, index));
    pending = !exercise && !sharedCode();
}
start();
