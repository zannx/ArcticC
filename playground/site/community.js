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
$('#filter').placeholder = tr('Search libraries…', 'Išči po knjižnicah…');
$('#filter').setAttribute('aria-label', $('#filter').placeholder);
$('#note').textContent = tr('Run the command in your project with CLI 1.3 or later. Open the details for an exact SHA-256 pin in 1.4. Review the source before use.',
    'Ukaz zaženi v mapi projekta s CLI 1.3 ali novejšim. V podrobnostih je za CLI 1.4 tudi ukaz s preverjanjem SHA-256. Pred uporabo preglej izvorno kodo.');
$('#registry-actions').append(link(tr('Package guide', 'Navodila'), 'docs-packages.html'),
    link(tr('Suggest a library ↗', 'Predlog knjižnice ↗'), tickets + 'library.yml'),
    link(tr('Catalog JSON', 'Katalog JSON'), 'registry/catalog.json'));
$('#sdk h2').textContent = tr('Application SDK', 'Orodja za razvoj aplikacij');
$('#sdk p').textContent = tr('Play Frost Relay here in your browser. To run the game or the weather API locally, extract the SDK and use ArcticC CLI 1.4.',
    'Frost Relay lahko igraš kar v brskalniku. Za lokalni zagon igre ali vremenskega API-ja razširi arhiv SDK in uporabi ArcticC CLI 1.4.');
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

function card(item) {
    const article = tag('article'), actions = tag('div', null, 'actions');
    const command = tag('code', 'arcticc install ' + item.name + '@' + item.version + ' --registry ' + registry);
    const copy = copyButton(command, tr('Copy command', 'Kopiraj ukaz'));
    actions.append(copy, link(tr('Source ↗', 'Koda ↗'), item.source),
        link('JSON', 'registry/' + item.name + '/' + item.version + '.json'));
    const details = tag('details');
    const deps = Object.entries(item.dependencies).map(([name, version]) => name + '@' + version);
    details.append(tag('summary', tr('Dependencies and SHA-256', 'Odvisnosti in SHA-256')),
        tag('p', deps.join(', ') || tr('No dependencies', 'Brez odvisnosti')), tag('p', item.sha256));
    const pinned = tag('code', command.textContent + ' --sha256 ' + item.sha256);
    details.append(tag('p', tr('CLI 1.4 · Compare the digest with a trusted source.',
        'CLI 1.4 · Primerjaj SHA-256 z vrednostjo iz zaupanja vrednega vira.')),
        pinned, copyButton(pinned, tr('Copy pinned command', 'Kopiraj ukaz s SHA-256')));
    const info = [item.version, '@' + item.author, item.license];
    if (item.bundled) info.push(tr('Bundled', 'V CLI'));
    const byline = tag('small');
    byline.append(info[0] + ' · ', link(info[1], 'people.html?author=' + item.author + '&lang=' + lang),
        ' · ' + info.slice(2).join(' · '));
    article.id = item.name + '-' + item.version;
    article.append(tag('h3', item.name), byline,
        tag('p', lang === 'sl' && item.summary_sl || item.summary), command, actions, details);
    return article;
}

async function libraries() {
    const items = await get('registry/catalog.json');
    const filter = $('#filter'), catalog = $('#catalog');
    filter.value = (new URL(location.href).searchParams.get('package') || '').slice(0, 100);
    function show() {
        const query = filter.value.trim().toLowerCase();
        const matches = items.filter(item => [item.name, item.author, item.summary, item.summary_sl]
            .join(' ').toLowerCase().includes(query));
        catalog.replaceChildren(...matches.map(card));
        if (!matches.length) catalog.append(tag('p', tr('No matching library.', 'Ni zadetkov.')));
    }
    filter.oninput = show;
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
