// A project lives in this tab. The browser stores just one recoverable copy;
// importing, exporting and running never include the console input in a file.
const $ = id => document.getElementById(id);
const query = new URLSearchParams(location.search);
const sl = query.get('lang') === 'sl';
const tr = (en, si) => sl ? si : en;
const main = 'main.arcticc';
const key = 'arcticc.workspace.1';
const example = {
    [main]: [
        'import src.weather as wx;',
        '',
        'print("' + tr('Station', 'Postaja') + '\\n");',
        'for (c : [-12, 0, 4]) {',
        '    local f = wx.toF(c);',
        '    print($"{c}°C → {f}°F\\n");',
        '}', ''
    ].join('\n'),
    'src/weather.arcticc': 'export func toF(c) {\n    return c * 9 / 5 + 32;\n}\n'
};
const badPath = tr('Use names with letters, numbers, underscores, dots or hyphens. Separate folders with /.',
    'Uporabi črke, številke, podčrtaje, pike ali vezaje. Mape loči z /.');
const collision = tr('A file or folder with that name already exists.', 'Datoteka ali mapa s tem imenom že obstaja.');
const limits = tr('Limit the project to 64 items, 32,768 characters per file and 262,144 in total.',
    'Projekt lahko vsebuje 64 elementov, 32.768 znakov na datoteko in 262.144 znakov skupaj.');

// Check the same invariants when creating paths and loading untrusted archives
// or saved data. Materialize parent folders so a ZIP need not contain them.
function normalize(raw) {
    if (!raw || typeof raw !== 'object' || !Object.hasOwn(raw, main))
        throw Error(tr('Place main.arcticc in the project root.', 'V korenu projekta manjka main.arcticc.'));
    const items = Object.create(null), names = new Map();
    let size = 0;
    for (const [path, code] of Object.entries(raw)) {
        const folder = path.endsWith('/');
        if (typeof code !== 'string' || (folder ? code !== '' : !path.endsWith('.arcticc')) ||
            path.length > 180 || code.includes('\0')) throw Error(badPath);
        const parts = (folder ? path.slice(0, -1) : path).split('/');
        let prefix = '';
        for (const [index, part] of parts.entries()) {
            if (part.length > 64 || !/^[\p{L}\p{Nd}_-][\p{L}\p{Nd}_.-]*$/u.test(part) || /[\uD800-\uDFFF]/.test(part) ||
                part.endsWith('.') || /^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)/i.test(part))
                throw Error(badPath);
            const name = prefix + part, lower = name.toLowerCase();
            const file = !folder && index === parts.length - 1;
            prefix = file ? name : name + '/';
            if (names.has(lower) && names.get(lower) !== prefix) throw Error(collision);
            names.set(lower, prefix);
            items[prefix] = file ? code.replace(/\r\n?/g, '\n') : '';
        }
        size += code.length;
        if (names.size > 64 || code.length > 32768 || size > 262144) throw Error(limits);
    }
    return items;
}

// Desktop starters include one enclosing directory and project metadata.
// Only import source files, even if a workflow or manifest is present.
function sourceArchive(items) {
    const paths = Object.keys(items);
    const first = paths[0]?.split('/')[0];
    const root = first && /^[\p{L}\p{Nd}_-][\p{L}\p{Nd}_.-]*$/u.test(first) &&
        paths.every(path => path.startsWith(first + '/')) ? first + '/' : '';
    const sources = Object.create(null);
    const skip = new Set(['README.md','LICENSE','arcticc.json','.github/workflows/arcticc.yml']);
    for (const [name,text] of Object.entries(items)) {
        const path = name.slice(root.length);
        if ((root && name === root && !text) || skip.has(path)) continue;
        sources[path] = text;
    }
    return sources;
}

// Keep archive decoding separate from running code. A malformed ZIP or a stop
// in the execution worker cannot replace edits in the current workspace.
function archive(message) {
    return new Promise((resolve, reject) => {
        const worker = new Worker(new URL('worker.js', import.meta.url), {type:'module'});
        const timer = setTimeout(fail, 45000);
        function fail() {
            clearTimeout(timer);
            worker.terminate();
            reject(Error(tr('Cannot open this ZIP. Use a source project with only .arcticc files.',
                'Arhiva ni mogoče odpreti. Uporabi projekt ZIP samo z datotekami .arcticc.')));
        }
        worker.onerror = fail;
        worker.onmessage = ({data}) => {
            if (data.type === 'ready') return worker.postMessage({type:'archive', ...message});
            if (data.type !== 'opened' && data.type !== 'packed') return fail();
            clearTimeout(timer);
            worker.terminate();
            resolve(data);
        };
    });
}

export function openWorkspace(source, refresh, changed, toast, reset) {
    if (query.get('project') !== '1' || query.has('lesson') || query.has('challenge') || location.hash) return;
    document.body.classList.add('project-mode');
    for (const id of ['project-tools','files']) $(id).hidden = false;
    for (const id of ['publish','share','reset','download','open-workspace','export','play-frost-relay','relay-cup']) $(id).hidden = true;
    $('example').closest('label').hidden = true;
    const labels = {
        run:tr('Run', 'Zaženi'), stop:tr('Stop', 'Ustavi'),
        line:tr('Line', 'Vrstica'), column:tr('column', 'stolpec')
    };
    const messages = sl ? {
        'Ready':'Pripravljeno', 'Running…':'Izvajam…', 'Stopped':'Ustavljeno',
        'Error':'Napaka', 'Completed':'Končano', 'Edited · run again':'Spremenjeno · znova zaženi',
        'Loading runtime…':'Nalagam izvajalnik…', 'Stopped · 4 second limit':'Ustavljeno po 4 sekundah',
        'Program stopped unexpectedly':'Program se je nepričakovano ustavil',
        'Runtime unavailable · Run to retry':'Izvajalnik ni dosegljiv · poskusi znova'
    } : {};
    document.querySelector('.hero h1').textContent = tr('Project files', 'Datoteke projekta');
    document.querySelector('.playground-intro p').textContent =
        tr('Run starts main.arcticc. Code and folders are saved locally.',
           'Zagon se začne v main.arcticc. Koda in mape se shranijo lokalno.');
    if (sl) {
        document.documentElement.lang = 'sl';
        $('files-heading').textContent = 'Datoteke';
        $('empty-project').textContent = 'Nov';
        $('demo-project').textContent = 'Primer';
        $('open-project').textContent = 'Odpri ZIP';
        $('open-folder').textContent = 'Odpri mapo';
        $('save-project').textContent = 'Prenesi ZIP ↓';
        $('item-label').textContent = 'Pot od korena projekta';
        $('item-create').textContent = 'Ustvari';
        $('show-input').textContent = 'Vnos';
        $('show-output').querySelector('span').textContent = 'Izpis';
        $('help').textContent = 'Pomoč';
        $('input').placeholder = 'Ena vrstica za vsak klic preberi()';
        $('status').textContent = messages['Loading runtime…'];
        $('clear').title = 'Počisti izpis';
        $('copy-output').title = 'Kopiraj izpis';
        $('add-file').title = 'Nova datoteka';
        $('add-folder').title = 'Nova mapa';
        for (const id of ['add-file','add-folder','clear','copy-output']) $(id).setAttribute('aria-label', $(id).title);
    }

    const help = $('guide');
    help.querySelector('h2').textContent = tr('Project files', 'Datoteke projekta');
    const tips = [
        tr('Run always starts main.arcticc. To try the example, open src/weather.arcticc and change the calculation.',
            'Zaženi vedno uporabi main.arcticc. V primeru odpri src/weather.arcticc in spremeni izračun.'),
        tr('Use + to add a file or folder. Import src/units.arcticc from main.arcticc with import src.units; and call units.convert(42).',
            'S tipko + dodaj datoteko ali mapo. V main.arcticc uvozi src/units.arcticc z import src.units; in pokliči units.convert(42).'),
        tr('Open a folder or source ZIP with main.arcticc in the project root. Only .arcticc sources are imported. Review them before running.',
            'Odpri mapo ali ZIP z main.arcticc v korenu projekta. Uvozijo se le datoteke .arcticc. Pred zagonom preveri kodo.'),
        tr('One draft is kept in this browser. Download ZIP to keep a copy. The console input stays in the tab. Each run has four seconds.',
            'Brskalnik hrani en osnutek. Kopijo shraniš s Prenesi ZIP. Vnos v konzoli ostane v zavihku. Izvajanje traja največ štiri sekunde.') + ' ' + limits
    ];
    help.querySelectorAll('p').forEach((item,i) => item.textContent = tips[i]);

    let files, active, saved, selectedFolder = '';
    const views = new Map(), collapsed = new Set();
    function budget() {
        const other = Object.entries(files).reduce((n,[p,s]) => n + (p === active ? 0 : s.length),0);
        source.maxLength = Math.min(32768, 262144 - other);
    }
    function save() {
        const note = $('project-storage');
        try {
            if (localStorage.getItem(key) !== saved) {
                note.textContent = tr('Another tab changed the draft. Download ZIP.', 'Osnutek je spremenjen drugje. Prenesi ZIP.');
                note.dataset.warn = 'true';
                return;
            }
            const value = JSON.stringify({files, active});
            localStorage.setItem(key, value);
            saved = value;
            note.textContent = tr('Saved in this browser', 'Shranjeno v brskalniku');
            delete note.dataset.warn;
        } catch {
            note.textContent = tr('Tab only · download ZIP', 'Samo v zavihku · prenesi ZIP');
            note.dataset.warn = 'true';
        }
    }

    function select(path) {
        if (!Object.hasOwn(files, path) || path.endsWith('/')) return false;
        if (path === active) return true;
        if (active && Object.hasOwn(files, active))
            views.set(active, [source.selectionStart, source.selectionEnd, source.scrollTop, source.scrollLeft]);
        active = path;
        selectedFolder = path.slice(0, path.lastIndexOf('/') + 1);
        for (const dir of collapsed) if (path.startsWith(dir)) collapsed.delete(dir);
        $('filename').textContent = $('filename').title = path;
        budget();
        source.value = files[path];
        const [start, end, top, left] = views.get(path) || [0,0,0,0];
        source.setSelectionRange(start, end);
        source.scrollTop = top;
        source.scrollLeft = left;
        refresh();
        draw();
        return true;
    }

    function remove(path) {
        if (path === main || !confirm(tr('Delete this item and its contents? ', 'Izbrišem element z vsebino? ') + path)) return;
        for (const name of Object.keys(files)) {
            if (name === path || (path.endsWith('/') && name.startsWith(path))) {
                delete files[name];
                views.delete(name);
                collapsed.delete(name);
            }
        }
        if (selectedFolder.startsWith(path)) selectedFolder = '';
        if (!Object.hasOwn(files, active)) select(main);
        else { budget(); draw(); }
        changed();
        save();
    }

    function draw() {
        const tree = $('project-tree');
        tree.replaceChildren();
        const children = path => {
            const paths = Object.keys(files).filter(name => name.startsWith(path) && name !== path &&
                !name.slice(path.length).replace(/\/$/, '').includes('/'));
            paths.sort((a,b) => a === main ? -1 : b === main ? 1 :
                Number(b.endsWith('/')) - Number(a.endsWith('/')) || a.localeCompare(b));
            for (const name of paths) {
                const folder = name.endsWith('/');
                const item = document.createElement('div'), label = document.createElement('button');
                item.style.setProperty('--level', path.split('/').length - 1);
                const leaf = name.slice(path.length).replace(/\/$/, '');
                label.textContent = leaf;
                label.title = name;
                if (folder) {
                    label.setAttribute('aria-expanded', !collapsed.has(name));
                    label.onclick = () => {
                        if (collapsed.has(name)) collapsed.delete(name);
                        else collapsed.add(name);
                        selectedFolder = collapsed.has(name) ? path : name;
                        draw();
                    };
                } else {
                    if (name === active) label.setAttribute('aria-current','true');
                    label.onclick = () => {
                        select(name);
                        source.focus({preventScroll:true});
                    };
                }
                item.append(label);
                if (name !== main) {
                    const del = document.createElement('button');
                    del.textContent = '×';
                    del.title = tr('Delete ', 'Izbriši ') + name;
                    del.setAttribute('aria-label', del.title);
                    del.onclick = () => remove(name);
                    item.append(del);
                }
                tree.append(item);
                if (folder && !collapsed.has(name)) children(name);
            }
        };
        children('');
    }

    function replace(items, path = main) {
        files = normalize(items);
        active = undefined;
        views.clear();
        collapsed.clear();
        reset();
        select(path) || select(main);
        save();
    }

    const dialog = $('create-item'), field = $('item-path');
    function promptItem(folder) {
        const button = folder ? $('add-folder') : $('add-file');
        $('item-title').textContent = button.title;
        $('item-hint').textContent = folder ? tr('Example: src/utils', 'Primer: src/utils') :
            tr('Example: src/weather.arcticc. Import it with import src.weather;',
               'Primer: src/weather.arcticc. Uvozi jo z import src.weather;');
        $('item-error').textContent = '';
        field.value = selectedFolder;
        $('item-form').onsubmit = event => {
            event.preventDefault();
            let path = field.value.trim();
            if (folder) path = path.replace(/\/?$/, '/');
            else if (!path.endsWith('.arcticc')) path += '.arcticc';
            try {
                if (Object.hasOwn(files,path)) throw Error(collision);
                files = normalize({...files, [path]:''});
                dialog.close();
                if (folder) {
                    selectedFolder = path;
                    for (const name of collapsed) if (path.startsWith(name)) collapsed.delete(name);
                    draw();
                } else {
                    select(path);
                    source.focus();
                }
                changed();
                save();
            } catch (problem) { $('item-error').textContent = problem.message; }
        };
        dialog.showModal();
        field.setSelectionRange(field.value.length,field.value.length);
    }
    $('add-file').onclick = () => promptItem(false);
    $('add-folder').onclick = () => promptItem(true);
    function confirmReplace(importing = false) {
        const note = importing ? tr('This imports .arcticc sources only. ', 'Uvožene bodo le datoteke .arcticc. ') : '';
        return confirm(note + tr('Replace this project and its input? Download a ZIP first to keep a copy.',
                          'Zamenjam projekt in vnos? Če želiš obdržati kopijo, najprej prenesi ZIP.'));
    }
    $('empty-project').onclick = () => { if (confirmReplace()) replace({[main]:''}); };
    $('demo-project').onclick = () => { if (confirmReplace()) replace(example); };
    const upload = $('project-upload'), folderInput = $('folder-upload');
    $('open-folder').hidden = !('webkitdirectory' in folderInput);
    $('open-folder').onclick = () => folderInput.click();
    $('open-project').onclick = () => upload.click();
    async function readFolder(entries) {
        const items = Object.create(null);
        let total = 0;
        for (const entry of entries) {
            if (!entry.name.endsWith('.arcticc')) continue;
            const path = entry.webkitRelativePath.split('/').slice(1).join('/');
            if (Object.hasOwn(items,path)) throw Error(collision);
            if ((total += entry.size) > 1048576 || Object.keys(items).length >= 64) throw Error(limits);
            items[path] = new TextDecoder('utf-8', {fatal:true}).decode(await entry.arrayBuffer());
        }
        return items;
    }
    async function transfer(file, entries) {
        const open = $('open-project'), folder = $('open-folder'), download = $('save-project');
        if (open.disabled) return;
        open.disabled = folder.disabled = download.disabled = true;
        try {
            if (file || entries) {
                if (file?.size > 1048576) throw Error(tr('ZIP exceeds 1 MiB.', 'ZIP presega 1 MiB.'));
                const items = entries ? await readFolder(entries) :
                    sourceArchive((await archive({bytes:new Uint8Array(await file.arrayBuffer())})).files);
                const imported = normalize(items);
                if (confirmReplace(true)) replace(imported);
            } else {
                const {bytes} = await archive({files:normalize(files)});
                const link = document.createElement('a');
                link.href = URL.createObjectURL(new Blob([bytes], {type:'application/zip'}));
                link.download = 'arcticc-project.zip';
                link.click();
                setTimeout(() => URL.revokeObjectURL(link.href), 30000);
            }
        } catch (problem) { toast(problem.message); }
        finally { open.disabled = folder.disabled = download.disabled = false; }
    }
    folderInput.onchange = () => {
        if (folderInput.files.length) transfer(null, Array.from(folderInput.files));
        folderInput.value = '';
    };
    upload.onchange = () => {
        if (upload.files.length) transfer(upload.files[0]);
        upload.value = '';
    };
    $('save-project').onclick = () => transfer();

    try {
        saved = localStorage.getItem(key);
        if (saved) {
            const draft = JSON.parse(saved);
            replace(draft.files, draft.active);
        }
    } catch { saved = undefined; }
    if (!active) replace(example);

    return {
        labels, messages, files: () => files, select,
        edit() {
            if (source.value.length > source.maxLength) {
                source.value = files[active];
                toast(limits);
                return;
            }
            files[active] = source.value;
            save();
        }
    };
}
