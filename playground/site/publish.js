export function setupPublish(source) {
    const button = document.getElementById('publish');
    const dialog = document.getElementById('publish-dialog');
    const language = () => document.querySelector('.tools').lang || new URL(location.href).searchParams.get('lang');
    const update = () => {
        const sl = language() === 'sl';
        button.querySelector('span').textContent = sl ? 'Objavi na GitHubu' : 'Publish to GitHub';
        document.querySelector('nav a[href^="projects.html"]').href = sl ? 'projects.html?lang=sl' : 'projects.html';
    };
    new MutationObserver(update).observe(document.querySelector('.tools'), {attributes:true, attributeFilter:['lang']});
    update();
    button.onclick = () => {
        showPublisher(dialog, language() === 'sl' ? 'sl' : 'en', source.value);
        dialog.showModal();
        dialog.scrollTop = 0;
    };
}

function markup(project, t) {
    // All interpolated labels are constants. User input is assigned via textContent.
    return `
    ${project ? `<label class="pub-field">${t('Project type', 'Vrsta projekta')}
        <select id="pub-starter">
          <option value="game">${t('Game · Ice puzzle', 'Igra · Ledena uganka')}</option>
          <option value="desktop">${t('Desktop · Temperature converter', 'Namizje · Pretvornik temperature')}</option>
          <option value="microcontroller">${t('Microcontroller · LED pulses', 'Mikrokrmilnik · Utripanje LED')}</option>
          <option value="modular">${t('Modules · Trip report', 'Moduli · Poročilo o poti')}</option>
        </select></label>` : `<button id="pub-close" aria-label="${t('Close','Zapri')}">×</button>
        <h2 id="publish-title">${t('Publish to GitHub','Objavi na GitHubu')}</h2>`}
    <p class="pub-summary"></p>
    <details class="pub-preview">
      <summary>${t('Review','Preglej')} main.arcticc</summary>
      <pre id="pub-code" tabindex="0" dir="ltr"></pre>
    </details>
    <label class="pub-field">${t('New repository name','Ime novega repozitorija')}
      <input id="pub-name" autocomplete="off" spellcheck="false" maxlength="80" placeholder="my-project" aria-describedby="pub-rule" required>
    </label>
    <small id="pub-rule">${t('Use letters A–Z, digits, - or _. Start with a letter or digit.',
        'Uporabi črke A–Z, števke, - ali _. Začni s črko ali števko.')}</small>
    <label class="pub-check"><input id="pub-public" type="checkbox">${t('Make public','Javno dostopen')}</label>
    ${project ? `<label class="pub-check"><input id="pub-template" type="checkbox">${t('Allow reuse as a GitHub template','Omogoči uporabo kot predlogo na GitHubu')}</label>` : ''}
    <p id="pub-privacy"></p>
    <h3>${t('Run in your terminal','Zaženi v terminalu')}</h3>
    <p>${t('Use ArcticC CLI 1.3+ and sign in with','Uporabi ArcticC CLI 1.3+ in se prijavi z ukazom')} <code>gh auth login</code>.
      <a href="docs-github.html" target="_blank" rel="noopener">${t('Setup','Navodila')} ↗</a></p>
    <div class="pub-row"><code id="pub-command"></code><button id="pub-copy">${t('Copy','Kopiraj')}</button></div>
    ${project ? '' : `<label class="pub-field">${t('Pairing code from your terminal','Povezovalna koda iz terminala')}
        <input id="pub-pair" autocomplete="off" spellcheck="false" maxlength="38" placeholder="12345-…"></label>
        <small>${t('Valid for 3 minutes on this computer. Never paste a GitHub token.',
            'Velja 3 minute na tem računalniku. Sem nikoli ne vnašaj žetona GitHub.')}</small>
        <button id="pub-send">${t('Send to local CLI','Pošlji lokalnemu CLI-ju')}</button>`}
    <p id="pub-message" role="status"></p>
    <p>${t('Remove any secrets. Type owner/name in the terminal to confirm or press Enter to cancel.',
        'Odstrani gesla in ključe. V terminalu potrdi z lastnik/ime ali prekliči z Enter.')}</p>
    <div class="pub-alt">
      <a id="pub-download" download></a>
      <a href="https://github.com/new" rel="noopener noreferrer" target="_blank">${t('Create manually','Ustvari ročno')} ↗</a>
    </div>
    ${project ? `<small>${t('Extract the ZIP first. Include the hidden .github folder when pushing with Git.',
      'Razširi ZIP. Pri prenosu z Gitom vključi tudi skrito mapo .github.')}</small>` :
      `<small>${t('If pairing is blocked, download the file and run','Če je povezava blokirana, prenesi datoteko in zaženi')} <code id="pub-file"></code></small>`}`;
}

export function showPublisher(box, lang, source = null) {
    const t = (en, sl) => lang === 'sl' ? sl : en;
    const project = source === null;
    const $ = id => box.querySelector('#' + id);
    box.lang = lang;
    box.innerHTML = markup(project, t);
    const repo = $('pub-name'), access = $('pub-public'), starter = $('pub-starter');
    const copy = $('pub-copy'), command = $('pub-command'), message = $('pub-message');
    const download = $('pub-download'), pair = $('pub-pair'), send = $('pub-send');
    const preview = $('pub-code');
    let ready = false, loading = 0, pending = false;
    const validName = () => /^[a-zA-Z0-9][a-zA-Z0-9_-]{0,79}$/.test(repo.value);
    const validPair = () => /^[1-9]\d{3,4}-[0-9a-f]{32}$/i.test(pair.value.trim())
        && Number(pair.value.split('-')[0]) >= 1024 && Number(pair.value.split('-')[0]) <= 65535;
    function refresh() {
        const valid = validName();
        repo.setAttribute('aria-invalid', String(!valid));
        const flag = access.checked ? ' --public' : '';
        const mode = project ? '--starter ' + starter.value + ($('pub-template').checked ? ' --template' : '') : '--playground';
        const prefix = 'arcticc github ' + repo.value + ' ';
        command.textContent = valid && ready ? prefix + mode + flag : '—';
        copy.disabled = !valid || !ready || pending;
        if (!project) {
            send.disabled = copy.disabled || !validPair();
            $('pub-file').textContent = valid && ready ? prefix + '--file main.arcticc' + flag : '—';
        }
        $('pub-privacy').textContent = access.checked
            ? t('Public · Anyone can read your code.', 'Javno · Kodo lahko prebere vsak.')
            : t('Private · You choose who can see your code.', 'Zasebno · Sam izbereš, kdo lahko vidi kodo.');
        $('pub-privacy').classList.toggle('warn', access.checked);
    }
    function changed() {
        if (pair) pair.value = '';
        message.textContent = '';
        refresh();
    }
    repo.oninput = access.onchange = changed;
    copy.onclick = async () => {
        try {
            await navigator.clipboard.writeText(command.textContent);
            message.textContent = t('Command copied.', 'Ukaz je kopiran.');
        } catch { message.textContent = t('Select and copy the command above.', 'Označi in kopiraj zgornji ukaz.'); }
    };
    const summary = box.querySelector('.pub-summary');
    if (project) {
        const selected = new URL(location.href).searchParams.get('template');
        if (['game','desktop','microcontroller','modular'].includes(selected)) starter.value = selected;
        $('pub-template').onchange = changed;
        starter.onchange = async () => {
            const template = starter.value;
            const revision = ++loading;
            const url = new URL(location.href);
            url.searchParams.set('template', template);
            history.replaceState(null, '', url);
            if (!repo.value || repo.value === repo.defaultValue) repo.value = 'my-' + template;
            repo.defaultValue = 'my-' + template;
            download.href = `github-${template}.zip`;
            download.textContent = t('Download project ZIP','Prenesi ZIP projekta');
            summary.textContent = t('Includes main.arcticc, logic, tests, a manifest, README, MIT license and a GitHub Actions workflow.',
                'Vključuje main.arcticc, logiko, teste, manifest, README, licenco MIT in postopek GitHub Actions.')
                + (template === 'desktop' ? t(' The window layout is in layout.arcticui.', ' Postavitev okna je v layout.arcticui.') : '')
                + (template === 'modular' ? t(' The modules live in src/. Use CLI 1.6+ to generate this starter.',
                    'Moduli so v mapi src/. Za ustvarjanje te predloge uporabi CLI 1.6 ali novejši.') : '');
            preview.textContent = '…';
            ready = false;
            changed();
            try {
                const response = await fetch(`starters/${template}/main.arcticc.txt`);
                if (!response.ok) throw new Error();
                const code = await response.text();
                if (revision !== loading) return;
                preview.textContent = code;
                ready = true;
            } catch {
                if (revision !== loading) return;
                preview.textContent = message.textContent = t('Preview unavailable. Download the ZIP to inspect it.',
                    'Predogled ni na voljo. Preglej datoteke v ZIP-u.');
            }
            refresh();
        };
        starter.onchange();
        return;
    }
    repo.value = 'my-arcticc';
    summary.textContent = t('Only main.arcticc from this editor will be sent. Input and output stay here.',
        'Poslana bo samo datoteka main.arcticc iz urejevalnika. Vhod in izpis ostaneta tu.');
    preview.textContent = source;
    ready = !!source.trim() && source.length <= 32768 && !source.includes('\0');
    if (!ready) summary.textContent = t('Enter a program of up to 32768 characters first.', 'Najprej vnesi program z največ 32768 znaki.');
    download.href = URL.createObjectURL(new Blob([source], {type:'text/plain;charset=utf-8'}));
    download.download = 'main.arcticc';
    download.textContent = t('Download main.arcticc', 'Prenesi main.arcticc');
    $('pub-close').onclick = () => box.close();
    let transfer;
    box.onclose = () => {
        transfer?.abort();
        URL.revokeObjectURL(download.href);
        box.replaceChildren();
    };
    pair.oninput = () => { message.textContent = ''; refresh(); };
    send.onclick = async () => {
        if (pending || !validName() || !validPair() || !ready) return;
        const [port, key] = pair.value.trim().split('-');
        const url = `http://127.0.0.1:${port}/arcticc/${key.toUpperCase()}/${repo.value}/${access.checked ? 'public' : 'private'}`;
        pending = repo.disabled = access.disabled = pair.disabled = true;
        refresh();
        message.textContent = t('Connecting to local CLI…','Povezujem se z lokalnim CLI-jem…');
        transfer = new AbortController();
        const timeout = setTimeout(() => transfer.abort(), 15000);
        try {
            const response = await fetch(url, {method:'POST', credentials:'omit', cache:'no-store',
                redirect:'error', referrerPolicy:'no-referrer', headers:{'Content-Type':'application/octet-stream'},
                body:new TextEncoder().encode(source), signal:transfer.signal});
            if (response.status !== 200 || (await response.text()).trim() !== 'received') throw new Error();
            pair.value = '';
            message.textContent = t('Received by your CLI. Confirm in the terminal to publish.',
                'CLI je prejel program. Objava čaka na potrditev v terminalu.');
        } catch {
            if (!pair.isConnected) return;
            message.textContent = t('Could not pair. Check the command and code, or download the file below.',
                'Povezava ni uspela. Preveri ukaz in kodo ali prenesi spodnjo datoteko.');
            pending = repo.disabled = access.disabled = pair.disabled = false;
            refresh();
        } finally { clearTimeout(timeout); }
    };
    refresh();
}
