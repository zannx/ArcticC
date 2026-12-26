import {staticPage} from './static-page.js';

const byId = id => document.getElementById(id);
const run = byId('run'), stop = byId('stop'), input = byId('input'), status = byId('status');
const output = byId('output'), error = byId('error'), preview = byId('preview'), toggle = byId('toggle');
const limit = 32768;
let source, worker, timer;

function showStatus(message, state = '') {
    status.textContent = message;
    status.dataset.state = state;
}

function showPreview(show) {
    preview.hidden = !show;
    output.hidden = show;
    toggle.textContent = show ? 'Text' : 'Preview';
}
toggle.onclick = () => showPreview(preview.hidden);

async function loadSource() {
    if (location.protocol === 'file:')
        throw new Error('Serve this folder over HTTP. See ArcticC-2.2.1.txt for local preview instructions.');
    const response = await fetch('./main.arcticc', {redirect: 'error', signal: AbortSignal.timeout(15000)});
    if (!response.ok) throw new Error('Could not load main.arcticc. Check the exported files and reload.');
    const reader = response.body.getReader();
    const decoder = new TextDecoder('utf-8', {fatal: true});
    let text = '';
    for (;;) {
        const {done, value} = await reader.read();
        text += decoder.decode(value, {stream: !done});
        if (text.length > limit) {
            await reader.cancel();
            throw new Error('Limit main.arcticc to 32,768 characters.');
        }
        if (done) return text;
    }
}

function finish(message, problem = '', terminate = false) {
    clearTimeout(timer);
    if (terminate) {
        worker?.terminate();
        worker = undefined;
    }
    const restoreFocus = document.activeElement === stop;
    input.readOnly = false;
    run.hidden = false;
    stop.hidden = true;
    if (restoreFocus) run.focus({preventScroll: true});
    showStatus(message, problem ? 'error' : '');
    error.textContent = problem;
    error.hidden = !problem;
    if (!problem && !output.textContent) {
        byId('empty').textContent = message === 'Stopped' ? 'Program stopped.' : 'The program produced no output.';
        byId('empty').hidden = false;
    }
}

function execute() {
    clearTimeout(timer);
    showStatus('Running…', 'busy');
    timer = setTimeout(() => finish('Timed out', 'The program exceeded the 4 second limit.', true), 4000);
    worker.postMessage({type: 'run', source, input: input.value});
}

function start() {
    if (run.hidden || run.disabled) return;
    output.textContent = error.textContent = '';
    byId('empty').hidden = error.hidden = toggle.hidden = true;
    preview.removeAttribute('srcdoc');
    showPreview(false);
    if (input.value.length > limit) return finish('Error', 'Limit input to 32,768 characters.');
    const restoreFocus = document.activeElement === run;
    run.hidden = true;
    stop.hidden = false;
    input.readOnly = true;
    if (restoreFocus) stop.focus({preventScroll: true});
    if (worker) return execute();

    showStatus('Loading…', 'busy');
    const unavailable = () => finish('Error', 'Could not load the runtime. Check worker.js and the _framework folder.', true);
    try {
        const session = new Worker('./worker.js', {type: 'module'});
        worker = session;
        timer = setTimeout(unavailable, 45000);
        session.onerror = session.onmessageerror = () => {
            if (worker === session) unavailable();
        };
        session.onmessage = ({data}) => {
            if (worker !== session) return;
            if (data.type === 'ready') return execute();
            if (data.type === 'unavailable') return unavailable();
            if (data.type !== 'result') return finish('Error', 'Program failed. Try running it again.', true);
            output.textContent = data.Output;
            if (data.Error) {
                const position = data.Line ? 'Line ' + data.Line + ', column ' + data.Column + '\n' : '';
                return finish('Error', position + data.Error);
            }
            if (/^\s*<!doctype\s+html\s*>/i.test(data.Output)) {
                preview.srcdoc = staticPage(data.Output);
                toggle.hidden = false;
                showPreview(true);
            }
            finish('Finished');
        };
    } catch { unavailable(); }
}
run.onclick = start;
stop.onclick = () => finish('Stopped', '', true);
input.onkeydown = event => {
    if (event.key === 'Enter' && (event.ctrlKey || event.metaKey)) {
        event.preventDefault();
        start();
    }
};

try {
    source = await loadSource();
    byId('source').textContent = source;
    run.disabled = false;
    showStatus('Ready');
} catch (problem) {
    finish('Error', problem.message || 'Could not read main.arcticc.');
}
