import {createScene} from './frost-scene.js';

const byId = id => document.getElementById(id);
const sl = new URLSearchParams(location.search).get('lang') === 'sl';
const tr = (en, si) => sl ? si : en;
if (sl) {
    document.documentElement.lang = 'sl';
    for (const el of document.querySelectorAll('[data-sl]')) el.textContent = el.dataset.sl;
    for (const id of ['home', 'games']) {
        const url = new URL(byId(id).href);
        url.searchParams.set('lang', 'sl');
        byId(id).href = url;
    }
    Object.assign(byId('language'), {lang: 'en', textContent: 'EN', href: '?lang=en'});
    byId('language').setAttribute('aria-label', 'English');
    byId('left').setAttribute('aria-label', 'Levo');
    byId('right').setAttribute('aria-label', 'Desno');
}
const playEffects = gameAudio(byId('sound'), sl ? ['Zvok izklopljen','Zvok vklopljen'] : ['Sound off','Sound on']);
const draw = createScene(byId('sky'));
const meter = document.querySelector('.meter');
for (let i = 0; i < 10; ++i) meter.append(document.createElement('i'));
const start = byId('start'), pause = byId('pause');
const instructions = byId('message').textContent;
const loading = start.textContent;
const keys = new Map(), touches = new Map();
let phase, worker, watchdog, busy;
let frame, previous, received, sent, reset, effect;
const down = id => [...keys.values(), ...touches.values()].includes(id);
function controls() {
    for (const id of ['left','right']) {
        byId(id).disabled = phase !== 'flying';
        byId(id).classList.toggle('active', down(id));
    }
}
function show(next, title, message, label) {
    phase = next;
    keys.clear();
    touches.clear();
    controls();
    pause.disabled = phase !== 'flying' && phase !== 'paused';
    const paused = phase === 'paused';
    pause.setAttribute('aria-label', paused ? tr('Resume', 'Nadaljuj') : tr('Pause', 'Premor'));
    pause.querySelector('path').setAttribute('d', paused ? 'M5 3l11 7-11 7Z' : 'M6 4v12m8-12v12');
    byId('screen').hidden = phase === 'flying';
    if (phase === 'flying') return;
    byId('title').textContent = title;
    byId('message').textContent = message;
    start.textContent = label;
    start.disabled = phase === 'loading';
}
function suspend() {
    if (phase === 'flying') show('paused', tr('Flight paused', 'Premor'),
        tr('Your flight is on hold.', 'Polet te čaka.'), tr('Resume', 'Nadaljuj'));
}
function toggle() {
    if (phase === 'loading') return;
    if (phase === 'error') return load();
    if (phase === 'flying') return suspend();
    reset = phase === 'lost' || phase === 'won';
    sent = 0;
    previous = effect = null;
    show('flying');
}
function fail() {
    clearTimeout(watchdog);
    worker?.terminate();
    worker = null;
    show('error', 'Frost Relay', tr('Game unavailable. Check your connection and WebAssembly support.',
        'Preveri povezavo in podporo za WebAssembly.'), tr('Retry', 'Poskusi znova'));
}
function load() {
    show('loading', 'Frost Relay', instructions, loading);
    watchdog = setTimeout(fail, 45000);
    try {
        const instance = new Worker(new URL('worker.js', import.meta.url), {type: 'module'});
        worker = instance;
        instance.onerror = () => { if (worker === instance) fail(); };
        instance.onmessage = ({data}) => {
            if (worker !== instance) return;
            if (data.type === 'ready') {
                // Warm up the interpreter before enabling play.
                reset = true;
                requestFrame(0);
            } else if (data.type === 'frame') {
                clearTimeout(watchdog);
                busy = false;
                accept(data.frame);
            } else fail();
        };
    } catch { fail(); }
}
function requestFrame(now) {
    busy = true;
    const ms = sent && !reset ? Math.round(now - sent) : 0;
    sent = now;
    worker.postMessage({type: 'flight', ms, left: down('left'), right: down('right'), reset});
    clearTimeout(watchdog);
    watchdog = setTimeout(fail, 10000);
}
function accept(next) {
    previous = reset ? null : frame;
    reset = false;
    frame = next;
    if (phase === 'flying') playEffects(frame.sounds);
    received = performance.now();
    if (!previous || frame.score !== previous.score || frame.fuel !== previous.fuel) {
        byId('score').textContent = String(frame.score).padStart(2, '0') + ' / 10';
        byId('fuel').textContent = '◆'.repeat(frame.fuel) + '◇'.repeat(3-frame.fuel);
        for (const [i, el] of Array.from(meter.children).entries()) el.classList.toggle('lit', i < frame.score);
        if (previous) effect = {time: received, hit: frame.fuel < previous.fuel, x: frame.sprites[0][1] + 24};
    }
    if (phase === 'loading') {
        show('ready', 'Frost Relay', instructions, tr('Launch', 'Začni polet'));
    } else if (frame.state !== 'flying') {
        const won = frame.state === 'won';
        show(frame.state, won ? tr('Relay complete', 'Cilj dosežen') : tr('Shield depleted', 'Ščit je uničen'),
            tr('Crystals collected', 'Zbrani kristali') + '  ' + frame.score + ' / 10', tr('Fly again', 'Igraj znova'));
    }
}
start.onclick = pause.onclick = toggle;
for (const id of ['left', 'right']) {
    const button = byId(id);
    button.onpointerdown = event => {
        if (phase !== 'flying' || event.button !== 0) return;
        event.preventDefault();
        button.setPointerCapture(event.pointerId);
        touches.set(event.pointerId, id);
        controls();
    };
    button.onpointerup = button.onpointercancel = button.onlostpointercapture = event => {
        if (touches.delete(event.pointerId)) controls();
    };
    button.oncontextmenu = event => event.preventDefault();
}
const actions = {ArrowLeft:'left', ArrowRight:'right', KeyA:'left', KeyD:'right'};
addEventListener('keydown', event => {
    if (event.ctrlKey || event.altKey || event.metaKey) return;
    if (event.code === 'Space') {
        event.preventDefault();
        if (!event.repeat) toggle();
    } else if (phase === 'flying' && actions[event.code]) {
        event.preventDefault();
        keys.set(event.code, actions[event.code]);
        controls();
    }
});
addEventListener('keyup', event => { if (keys.delete(event.code)) controls(); });
addEventListener('blur', suspend);
document.addEventListener('visibilitychange', () => { if (document.hidden) suspend(); });

let lastPaint = -Infinity;
function animate(now) {
    requestAnimationFrame(animate);
    // Keep at most one update in flight. A slow or hidden tab cannot build a queue.
    if (phase === 'flying' && !busy && now - sent >= 14) requestFrame(now);
    if (phase !== 'flying' && now - lastPaint < 50) return;
    lastPaint = now;
    const intro = phase === 'loading' || phase === 'ready' || phase === 'error';
    const mix = previous && phase === 'flying' ? Math.min(1, Math.max(0, (now - received) / 16)) : 1;
    draw(now, intro ? null : frame, previous, mix, effect);
}
load();
requestAnimationFrame(animate);
