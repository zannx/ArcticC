import {$, lang, tr, tag, link, scrollToSection} from './hub.js';

if (lang === 'sl') {
    document.title = 'Skupnost · ArcticC';
    for (const el of document.querySelectorAll('nav [data-sl]')) el.textContent = el.dataset.sl;
    $('nav').setAttribute('aria-label', 'Glavni meni');
    for (const el of document.querySelectorAll('nav a[href="./"]')) el.search = '?lang=sl';
}

const registry = new URL('registry/', location.href).href;
const tickets = 'https://github.com/zannx/ArcticC/issues/new?template=';
$('h1').textContent = tr('ArcticC Community', 'Skupnost ArcticC');
$('#subtitle').textContent = tr('Browse source libraries, download the SDK and follow public projects.',
    'Poišči knjižnice, prenesi razvojna orodja in spremljaj javne projekte.');
$('#start').append(link(tr('Submit a library →', 'Predlagaj knjižnico →'), 'docs-registry.html#submit-a-library', true),
    link(tr('Authors and collaboration', 'Avtorji in sodelovanje'), 'people.html?lang=' + lang), link('SDK', '#sdk'), link(tr('Statistics', 'Statistika'), '#statistics'));
$('#libraries-list h2').textContent = tr('Package registry', 'Register knjižnic');
$('#filter').placeholder = tr('Library, topic or @author', 'Knjižnica, tema ali @avtor');
$('#filter').setAttribute('aria-label', $('#filter').placeholder);
$('#note').textContent = tr('Choose a version and review its source. Open the details to verify a download or preview an upgrade with CLI 1.5.',
    'Izberi različico in preglej kodo. V podrobnostih najdeš ukaz za preverjanje prenosa in predogled nadgradnje s CLI 1.5.');
$('#registry-actions').append(link(tr('Package guide', 'Navodila'), 'docs-packages.html'),
    link(tr('Upgrade guide', 'Nadgradnje'), 'docs-packages.html#upgrade-dependencies'),
    link(tr('Suggest a library ↗', 'Predlog knjižnice ↗'), tickets + 'library.yml'),
    link(tr('Catalog JSON', 'Katalog JSON'), 'registry/catalog.json'));
$('#sdk h2').textContent = tr('Application SDK', 'Orodja za razvoj aplikacij');
$('#sdk p').textContent = tr('Play Frost Relay here in your browser. To run the game or the weather API locally, extract the SDK and use the latest ArcticC CLI.',
    'Frost Relay lahko igraš kar v brskalniku. Za lokalni zagon igre ali vremenskega API-ja razširi arhiv SDK in uporabi najnovejšo izdajo ArcticC CLI.');
const game = link(tr('Play Frost Relay', 'Igraj Frost Relay'), tr('frost-relay.html', 'frost-relay.html?lang=sl'));
game.id = 'play-frost-relay';
$('#sdk .actions').append(link(tr('Download SDK ↓', 'Prenesi SDK ↓'), 'sdk.zip', true), game,
    link(tr('Examples and guide →', 'Primeri in navodila →'), 'docs-sdk.html'),
    link(tr('Desktop designer', 'Urejevalnik obrazcev'), 'docs-designer.html'));
$('#statistics h2').textContent = tr('Public projects', 'Javni projekti');
$('#statistics p').textContent = tr('This snapshot covers the two core repositories and reviewed community entries. We count distinct GitHub authors on reviewed source files in outside projects. GitHub Linguist evaluates adoption separately.',
    'Pregled zajema oba osnovna repozitorija in pregledane projekte skupnosti. Štejemo različne avtorje s povezanim računom GitHub pri pregledanih datotekah zunanjih projektov. GitHub Linguist razširjenost ocenjuje ločeno.');
$('#sources').append(link(tr('How we count', 'Kako štejemo'), 'docs-ecosystem.html'),
    link(tr('Raw data', 'Podatki JSON'), 'ecosystem.json'));
$('#more').append(link(tr('Projects', 'Projekti'), 'projects.html?lang=' + lang),
    link(tr('Share a project ↗', 'Predlagaj projekt ↗'), tickets + 'project-showcase.yml'),
    link(tr('Challenges', 'Izzivi'), 'academy.html?lang=' + lang + '#challenges'));

async function get(path) {
    const response = await fetch(path);
    if (!response.ok) throw new Error(path);
    return response.json();
}
function copyButton(command, label) {
    const copy = tag('button', label);
    copy.onclick = async () => {
        try {
            await navigator.clipboard.writeText(command.textContent);
            copy.textContent = tr('Copied ✓', 'Kopirano ✓');
        } catch {
            const range = document.createRange();
            range.selectNodeContents(command);
            window.getSelection().removeAllRanges();
            window.getSelection().addRange(range);
            copy.textContent = tr('Copy selection', 'Kopiraj izbor');
        }
    };
    return copy;
}

const releaseId = item => item.name + '-' + item.version;
const releaseLink = (name, version) =>
    'community.html?' + new URLSearchParams({lang, package:name}) + '#' + releaseId({name, version});
const fold = text => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
function card(releases, usedBy, selected = null) {
    const item = releases.find(row => releaseId(row) === selected) || releases[0];
    const article = tag('article'), actions = tag('div', null, 'actions');
    const heading = tag('div', null, 'heading');
    heading.append(tag('h3', item.name));
    if (releases.length > 1) {
        const select = tag('select');
        select.setAttribute('aria-label', tr('Version of ', 'Različica knjižnice ') + item.name);
        for (const row of releases) select.add(new Option(row.version, row.version));
        select.value = item.version;
        select.onchange = () => {
            const id = releaseId({name:item.name, version:select.value});
            const replacement = card(releases, usedBy, id);
            replacement.querySelector('details').open = details.open;
            article.replaceWith(replacement);
            replacement.querySelector('select').focus({preventScroll:true});
            history.replaceState(null, '', '#' + id);
        };
        heading.append(select);
    }
    const command = tag('code', 'arcticc install ' + item.name + '@' + item.version + ' --registry ' + registry);
    const copy = copyButton(command, tr('Copy command', 'Kopiraj ukaz'));
    actions.append(copy, link(tr('Source ↗', 'Koda ↗'), item.source),
        link('JSON', 'registry/' + item.name + '/' + item.version + '.json'));
    const details = tag('details');
    const deps = Object.entries(item.dependencies);
    details.append(tag('summary', tr('Dependencies and SHA-256', 'Odvisnosti in SHA-256')),
        tag('h4', deps.length ? tr('Requires', 'Zahteva') : tr('No dependencies', 'Brez odvisnosti')));
    for (const [name, version] of deps)
        details.append(link(name + '@' + version, releaseLink(name, version)));
    const dependents = usedBy.get(releaseId(item));
    if (dependents) {
        details.append(tag('h4', tr('Used by', 'Uporabljajo')));
        for (const {name, version} of dependents)
            details.append(link(name + '@' + version, releaseLink(name, version)));
    }
    details.append(tag('p', item.sha256, 'digest'));
    const pinned = tag('code', command.textContent + ' --sha256 ' + item.sha256);
    details.append(tag('p', tr('CLI 1.4 · Compare the digest with a trusted source.',
        'CLI 1.4 · Primerjaj SHA-256 z vrednostjo iz zaupanja vrednega vira.')),
        pinned, copyButton(pinned, tr('Copy pinned command', 'Kopiraj ukaz s SHA-256')));
    const preview = tag('code', 'arcticc pkg upgrade ' + item.name + '@' + item.version +
        ' --dry-run --registry ' + registry + ' --sha256 ' + item.sha256);
    details.append(tag('h4', tr('Preview an upgrade from an older version', 'Predogled nadgradnje s starejše različice')),
        preview, copyButton(preview, tr('Copy preview command', 'Kopiraj ukaz za predogled')));
    const info = [item.version, '@' + item.author, item.license];
    if (item.bundled) info.push(tr('Bundled', 'V CLI'));
    const byline = tag('small');
    byline.append(link(info[0], releaseLink(item.name, item.version)), ' · ',
        link(info[1], 'people.html?author=' + item.author + '&lang=' + lang), ' · ' + info.slice(2).join(' · '));
    article.id = releaseId(item);
    article.append(heading, byline,
        tag('p', lang === 'sl' && item.summary_sl || item.summary), command, actions, details);
    return article;
}

async function libraries() {
    const items = await get('registry/catalog.json');
    const filter = $('#filter'), catalog = $('#catalog'), source = $('#library-source');
    const params = new URLSearchParams(location.search);
    source.setAttribute('aria-label', tr('Availability', 'Dostopnost'));
    source.add(new Option(tr('All libraries', 'Vse knjižnice'), 'all'));
    source.add(new Option(tr('Bundled in CLI', 'Vključene v CLI'), 'bundled'));
    source.add(new Option(tr('Registry only', 'Samo v registru'), 'registry'));
    if (['bundled', 'registry'].includes(params.get('scope'))) source.value = params.get('scope');
    filter.value = (params.get('package') || '').slice(0, 100);
    const usedBy = new Map(), index = new Map();
    items.sort((a, b) => a.name.localeCompare(b.name, 'en') ||
        b.version.localeCompare(a.version, 'en', {numeric:true}));
    for (const item of items) {
        for (const [name, version] of Object.entries(item.dependencies)) {
            const id = releaseId({name, version});
            if (!usedBy.has(id)) usedBy.set(id, []);
            usedBy.get(id).push(item);
        }
        index.set(item, fold([item.name + '@' + item.version, '@' + item.author, item.license,
            item.summary, item.summary_sl].join(' ')));
    }
    function show(changed) {
        if (changed) {
            const url = new URL(location.href);
            if (filter.value) url.searchParams.set('package', filter.value);
            else url.searchParams.delete('package');
            if (source.value === 'all') url.searchParams.delete('scope');
            else url.searchParams.set('scope', source.value);
            url.hash = 'libraries-list';
            history.replaceState(null, '', url);
        }
        const query = fold(filter.value).trim().split(/\s+/);
        const matches = items.filter(item => (source.value === 'all' || item.bundled === (source.value === 'bundled')) &&
            query.every(word => index.get(item).includes(word)));
        const groups = new Map();
        for (const item of matches) {
            if (!groups.has(item.name)) groups.set(item.name, []);
            groups.get(item.name).push(item);
        }
        $('#registry-count').textContent = tr('Libraries ', 'Knjižnice ') + groups.size +
            tr(' · Releases ', ' · Različice ') + matches.length;
        catalog.replaceChildren(...Array.from(groups.values(), group => card(group, usedBy, location.hash.slice(1))));
        if (!matches.length) catalog.append(tag('p', tr('No matching library.', 'Ni zadetkov.')));
    }
    filter.oninput = source.onchange = () => show(true);
    window.addEventListener('hashchange', () => { show(); scrollToSection(); });
    show();
}
async function statistics() {
    const snapshot = await get('ecosystem.json');
    $('#date').textContent = new Date(snapshot.checked_at).toLocaleDateString(lang === 'sl' ? 'sl-SI' : 'en-GB',
        {dateStyle:'long', timeZone:'UTC'}) + ' UTC';
    const names = {files: tr('.arcticc files', 'Datoteke .arcticc'), repositories: tr('Repositories', 'Repozitoriji'),
        community_repositories: tr('Community repositories', 'Zunanji repozitoriji'),
        independent_authors: tr('External authors', 'Zunanji avtorji')};
    for (const [key, label] of Object.entries(names)) {
        const row = tag('article');
        row.append(tag('strong', String(snapshot.totals[key])), tag('span', label));
        $('#counts').append(row);
    }
    for (const row of snapshot.repositories) {
        $('#sources').append(link(row.name + ' (' + row.paths.length + ') ↗',
            'https://github.com/' + row.name + '/tree/' + row.commit));
    }
}
const failed = area => () => { $(area).textContent = tr('Could not load data. Reload to try again.',
    'Podatkov ni bilo mogoče naložiti. Osveži stran.'); };
Promise.all([libraries().catch(failed('#catalog')), statistics().catch(failed('#counts'))]).then(scrollToSection);
