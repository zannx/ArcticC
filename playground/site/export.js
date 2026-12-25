const byId = id => document.getElementById(id);
const sl = new URL(location.href).searchParams.get('lang') === 'sl';
const tr = (en, si) => sl ? si : en;

export function setupExport(source) {
    const dialog = byId('export-dialog'), status = byId('export-status');
    const zip = byId('export-zip'), wasm = byId('export-wasm');
    if (sl) {
        byId('relay-cup').href += '?lang=sl';
        byId('export').textContent = 'Izvozi program ↓';
        for (const el of dialog.querySelectorAll('[data-sl]')) el.textContent = el.dataset.sl;
    }
    let job;
    byId('export').onclick = () => {
        dialog.showModal();
        status.textContent = '';
        for (const name of ['site', 'wasm']) {
            const example = byId('try-' + name);
            if (!example.href) fetch(name + '.txt').then(async response => {
                if (!response.ok) throw new Error();
                example.href = './' + (sl ? '?lang=sl' : '') + '#code=' + encodeURIComponent(await response.text());
            }).catch(() => { example.hidden = true; });
        }
    };
    function finish(message = '') {
        job?.abort();
        job = null;
        wasm.disabled = zip.disabled = false;
        status.textContent = message;
    }
    dialog.onclose = () => finish();
    zip.onclick = () => start('zip');
    wasm.onclick = () => start('wasm');
    async function start(kind) {
        if (job) return;
        const code = source.value, numeric = kind === 'wasm';
        const controller = job = new AbortController();
        const signal = controller.signal;
        wasm.disabled = zip.disabled = true;
        status.textContent = tr('Preparing download…', 'Pripravljam prenos…');
        const timer = setTimeout(() => finish(tr('Export timed out.', 'Čas za izvoz je potekel.')), 60000);
        const failed = () => finish(tr('Export unavailable. Reload the page and try again.',
                                      'Izvoz ni na voljo. Osveži stran in poskusi znova.'));
        signal.onabort = () => clearTimeout(timer);
        try {
            const worker = new Worker(new URL('./worker.js', import.meta.url), {type:'module'});
            signal.addEventListener('abort', () => worker.terminate());
            worker.onerror = failed;
            worker.onmessage = async ({data}) => {
                if (signal.aborted) return;
                if (data.type === 'ready') {
                    try {
                        let kit = new Uint8Array();
                        if (!numeric) {
                            const result = await fetch('browser-kit.zip', {signal});
                            if (!result.ok || Number(result.headers.get('Content-Length')) > 48 * 1024 * 1024)
                                throw new Error();
                            kit = new Uint8Array(await result.arrayBuffer());
                            if (!kit.length) throw new Error();
                        }
                        if (!signal.aborted) worker.postMessage({type:'export', source:code, kit}, [kit.buffer]);
                    } catch { if (!signal.aborted) failed(); }
                } else if (data.type === 'download') {
                    const a = document.createElement('a');
                    const blob = new Blob([data.bytes], {type:numeric ? 'application/wasm' : 'application/zip'});
                    a.href = URL.createObjectURL(blob);
                    a.download = numeric ? 'module.wasm' : 'app.zip';
                    a.click();
                    setTimeout(() => URL.revokeObjectURL(a.href), 30000);
                    finish(tr('Ready · ', 'Pripravljeno · ') + a.download);
                } else if (data.type === 'export-error') {
                    finish(data.message);
                } else failed();
            };
        } catch { failed(); }
    }
}
