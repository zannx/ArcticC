import {$, lang, tr, tag, link, scrollToSection} from './hub.js';

const registry = new URL('registry/', location.href).href;
const tickets = 'https://github.com/zannx/ArcticC/issues/new?template=';
$('h1').textContent = tr('ArcticC Community', 'Skupnost ArcticC');
$('#subtitle').textContent = tr('Browse source libraries, download the SDK and follow public projects.',
    'Poišči knjižnice, prenesi razvojna orodja in spremljaj javne projekte.');
$('#start').append(link(tr('Submit a library →', 'Predlagaj knjižnico →'), 'docs-registry.html#submit-a-library', true),
    link('SDK', '#sdk'), link(tr('Statistics', 'Statistika'), '#statistics'));
$('#libraries-list h2').textContent = tr('Package registry', 'Register knjižnic');
$('#filter').placeholder = tr('Search libraries…', 'Išči po knjižnicah…');
$('#filter').setAttribute('aria-label', $('#filter').placeholder);
$('#note').textContent = tr('Run an install command inside your project with ArcticC CLI 1.2.0. Review the source before use.',
    'Zaženi ukaz za namestitev v mapi projekta s CLI 1.2.0. Pred uporabo preglej izvorno kodo.');
$('#registry-actions').append(link(tr('Package guide', 'Navodila'), 'docs-packages.html'),
    link(tr('Suggest a library ↗', 'Predlog knjižnice ↗'), tickets + 'library.yml'),
    link(tr('Catalog JSON', 'Katalog JSON'), 'registry/catalog.json'));
$('#sdk h2').textContent = tr('Application SDK', 'Orodja za razvoj aplikacij');
$('#sdk p').textContent = tr('Explore a maze, graph battery levels, serve a local weather report or simulate a button and generate Arduino code. Extract the entire ZIP for use with CLI 1.2.0.',
    'Poišči pot po labirintu, nariši graf napolnjenosti baterije, zaženi lokalni vremenski strežnik ali simuliraj gumb in ustvari kodo za Arduino. Za CLI 1.2.0 razširi celoten ZIP.');
$('#sdk .actions').append(link(tr('Download SDK ↓', 'Prenesi SDK ↓'), 'sdk.zip', true),
    link(tr('Examples and guide →', 'Primeri in navodila →'), 'docs-sdk.html'));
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
function card(item) {
    const article = tag('article'), actions = tag('div', null, 'actions');
    const command = tag('code', 'arcticc install ' + item.name + '@' + item.version + ' --registry ' + registry);
    const copy = tag('button', tr('Copy command', 'Kopiraj ukaz'));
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
    actions.append(copy, link(tr('Source ↗', 'Koda ↗'), item.source),
        link('JSON', 'registry/' + item.name + '/' + item.version + '.json'));
    const details = tag('details');
    const deps = Object.entries(item.dependencies).map(([name, version]) => name + '@' + version);
    details.append(tag('summary', tr('Dependencies and SHA-256', 'Odvisnosti in SHA-256')),
        tag('p', deps.join(', ') || tr('No dependencies', 'Brez odvisnosti')), tag('p', item.sha256));
    const info = [item.version, '@' + item.author, item.license];
    if (item.bundled) info.push(tr('Bundled', 'V CLI'));
    article.append(tag('h3', item.name), tag('small', info.join(' · ')),
        tag('p', lang === 'sl' && item.summary_sl || item.summary), command, actions, details);
    return article;
}

async function libraries() {
    const items = await get('registry/catalog.json');
    const filter = $('#filter'), catalog = $('#catalog');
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
