import {$, lang, tr, tag, link, scrollToSection} from './hub.js';

if (lang === 'sl') {
    document.title = 'Projekti · ArcticC';
    for (const el of document.querySelectorAll('[data-sl]')) el.textContent = el.dataset.sl;
    $('nav').setAttribute('aria-label', 'Glavni meni');
    $('#categories').setAttribute('aria-label', 'Vrsta projekta');
    $('#play-frost-relay').href = 'frost-relay.html?lang=sl';
    for (const el of document.querySelectorAll('nav a[href="./"], #create, #challenges, #sdk, #people, #relay-cup')) el.search = '?lang=sl';
}
const search = $('#filter'), status = $('#directory-status'), reset = $('#reset-filter');
const independent = $('#independent');
if (lang === 'sl') {
    $('#indie-link').href += '&lang=sl';
    $('#browse-independent').search += '&lang=sl';
}
$('#candidate').oninput = () => $('#preview').replaceChildren();
$('#candidate').onsubmit = event => {
    event.preventDefault();
    const repo = $('#repo').value.trim().replace(/\/$/, '');
    const revision = $('#revision').value.trim();
    const paths = ['#entry', '#instructions', '#license'].map(id => $(id).value.trim());
    const match = /^https:\/\/github\.com\/([a-z\d][a-z\d-]{0,38})\/([\w.-]{1,100})$/i.exec(repo);
    const preview = $('#preview');
    const valid = path => path.split('/').every(part => /^[\p{L}\p{N}_. -]+$/u.test(part)
        && part.trim() === part && part !== '.' && part !== '..');
    if (!match || match[1].toLowerCase() === 'zannx' || !valid(match[2]) ||
        !/^[a-f0-9]{40}$/i.test(revision) || /^0+$/.test(revision) ||
        !paths.every(valid) || !paths[0].endsWith('.arcticc') || new Set(paths).size !== 3) {
        preview.textContent = tr('Check the independent repository, commit and three distinct file paths.',
            'Preveri neodvisni repozitorij, revizijo in tri različne poti do datotek.');
        return;
    }
    const urls = paths.map(path => repo + '/blob/' + revision + '/' + path.split('/').map(encodeURIComponent).join('/'));
    const issue = new URL('https://github.com/zannx/ArcticC/issues/new');
    issue.search = new URLSearchParams({template: 'project-showcase.yml', repository: repo, evidence: urls.join('\n')});
    const evidence = tag('textarea');
    evidence.readOnly = true;
    evidence.rows = 4;
    evidence.value = urls.join('\n');
    evidence.setAttribute('aria-label', tr('Source, instructions and license', 'Izvorna koda, navodila in licenca'));
    evidence.onfocus = () => evidence.select();
    preview.replaceChildren(...urls.map((url, i) => link(paths[i], url)),
        link(tr('Review draft on GitHub ↗', 'Preglej osnutek na GitHubu ↗'), issue.href),
        tag('span', tr('If the draft is empty, paste these links into Source and license.',
            'Če je osnutek prazen, prilepi te povezave v polje Izvorna koda in licenca.')), evidence);
};
search.placeholder = tr('Search by project or author…', 'Išči po projektu ali avtorju…');
search.setAttribute('aria-label', search.placeholder);
const categories = [...document.querySelectorAll('[data-category]')];
const kinds = {game: tr('Game', 'Igra'), app: tr('App', 'Aplikacija')};

// Fixed drawings for the bundled examples. Community entries get a category icon.
const icons = new Map([
    ['game', 'M9 10h6M7 14h4M9 12v4M15 15h.1M17 13h.1M7 7h10q3 0 4 5l1 5q0 5-5 1l-2-2H9l-2 2q-5 4-5-1l1-5q1-5 4-5Z'],
    ['app', 'M3 4h18v16H3ZM3 9h18M6 6.5h.2M9 6.5h.2M7 14l2 2-2 2M12 18h4'],
    ['star-maze', 'M5 2h10v4H9v8h6v6H2V10h3M5 6H2V2M5 17V9M19 11l1 2.4 2.5.2-2 1.8.7 2.6-2.2-1.6-2.2 1.6.7-2.6-2-1.8 2.5-.2Z'],
    ['temperature', 'M9 14V5a3 3 0 0 1 6 0v9a5 5 0 1 1-6 0ZM12 10v8M18 5h3M18 9h2'],
    ['beacon', 'M7 17v-6a5 5 0 1 1 10 0v6M5 17h14M10 17v5M14 17v3M12 1v2M4 4l2 2M20 4l-2 2M2 11h2M20 11h2'],
    ['ice-run', 'M6 4v10l-2 3h16q1-5-4-5l-4-2V4ZM3 21h15q3 0 4-2M9 17v4M15 17v4M6 8h3'],
    ['battery', 'M2 6h18v12H2ZM22 10v4M5 14l3-4 3 3 5-4'],
    ['weather', 'M5 13a4 4 0 1 1 6-5M6 4V2M2 6 1 5M13 4l1-1M8 20a4 4 0 0 1 0-8 5 5 0 0 1 10-1 4.5 4.5 0 0 1 0 9Z'],
    ['button', 'M2 16h4V6h4v10h4V6h8'],
    ['sensor-report', 'M12 13v8M8 21h8M12 10h.1M8 6q-4 4 0 8M16 6q4 4 0 8M5 3q-7 7 0 14M19 3q7 7 0 14'],
    ['benchmark-report', 'M3 3v18h18M7 16v-6M12 16V4M17 16v-4']
]);
function icon(project) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('aria-hidden', 'true');
    svg.setAttribute('viewBox', '0 0 24 24');
    const path = document.createElementNS(svg.namespaceURI, 'path');
    path.setAttribute('d', icons.get(project.id) || icons.get(project.category));
    svg.append(path);
    return svg;
}

function card(project) {
    const article = tag('article', null, project.category);
    const top = tag('div', null, 'card-top'), links = tag('div', null, 'actions');
    top.append(icon(project), tag('span', kinds[project.category]),
        link('@' + project.repository.split('/')[3], 'people.html?author=' + project.repository.split('/')[3] + '&lang=' + lang));
    article.append(top, tag('h3', tr(project.name, project.name_sl)),
        tag('p', tr(project.summary, project.summary_sl)));
    if (project.demo) {
        const href = tr('./#code=', './?lang=sl#code=') + encodeURIComponent(project.demo);
        links.append(link(tr('Open demo →', 'Odpri primer →'), href));
    }
    if (project.template) {
        const href = 'publish.html?template=' + project.template + '&lang=' + lang;
        links.append(link(tr('Use template →', 'Uporabi predlogo →'), href),
            link('ZIP + CI ↓', 'github-' + project.template + '.zip'));
    } else if (project.bundle) {
        const download = project.bundle === 'sdk' ? 'SDK ZIP ↓' : tr('Examples ZIP ↓', 'Primeri ZIP ↓');
        links.append(link(download, project.bundle + '.zip'));
    }
    const refs = tag('div', null, 'refs');
    refs.append(link(tr('Guide ↗', 'Navodila ↗'), project.guide),
        link(tr('Source ↗', 'Koda ↗'), project.source), link(project.license, project.license_url));
    if (links.childElementCount) article.append(links);
    article.append(refs);
    return article;
}

const fold = text => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
async function load() {
    const response = await fetch('projects.json');
    if (!response.ok) throw new Error('projects.json');
    const projects = await response.json();
    const hasCommunity = projects.some(item => item.kind === 'community');
    const params = new URLSearchParams(location.search);
    independent.checked = params.get('independent') === '1';
    const external = projects.filter(p => p.kind === 'community');
    const owners = new Set(external.map(p => p.repository.split('/')[3].toLowerCase())).size;
    $('#community-count').textContent = tr(
        'Reviewed projects · ' + external.length + '   /   Independent owners · ' + owners,
        'Pregledani projekti · ' + external.length + '   /   Neodvisni lastniki · ' + owners);
    let category = categories.find(button => button.dataset.category === params.get('category'))?.dataset.category || 'all';
    function show() {
        const query = fold(search.value.trim());
        const pool = independent.checked ? external : projects;
        const results = pool.filter(item => (category === 'all' || category === item.category) &&
            fold([item.name, item.name_sl, item.summary, item.summary_sl, '@' + item.repository.split('/')[3]]
                .join(' ')).includes(query));
        for (const button of categories) {
            button.setAttribute('aria-pressed', button.dataset.category === category);
        }
        for (const kind of ['community', 'example']) {
            const grid = $('#' + kind + '-projects');
            grid.replaceChildren(...results.filter(p => p.kind === kind).map(card));
            grid.hidden = !grid.childElementCount;
        }
        $('#examples').hidden = $('#example-projects').hidden;
        $('#community-status').textContent = !hasCommunity
            ? tr('No independent projects have been listed yet.', 'Za zdaj v katalogu še ni neodvisnih projektov.')
            : $('#community-projects').hidden
                ? tr('No community projects match.', 'Ni zadetkov med projekti skupnosti.') : '';
        status.textContent = results.length ? tr('Showing ', 'Prikazano ') + results.length + ' / ' + pool.length
            : tr('No matching projects.', 'Ni zadetkov.');
        reset.hidden = !search.value && category === 'all' && !independent.checked;
    }
    function select(value) {
        category = value;
        const url = new URL(location.href);
        if (independent.checked) url.searchParams.set('independent', '1');
        else url.searchParams.delete('independent');
        if (category === 'all') url.searchParams.delete('category');
        else url.searchParams.set('category', category);
        history.replaceState(null, '', url);
        show();
    }
    for (const button of categories) button.onclick = () => select(button.dataset.category);
    independent.onchange = () => select(category);
    reset.onclick = () => { search.value = ''; independent.checked = false; select('all'); search.focus(); };
    search.oninput = show;
    show();
    $('#tools').hidden = false;
}
load().catch(() => {
    status.textContent = tr('Could not load projects. Reload or download a template below.',
        'Projektov ni mogoče naložiti. Osveži stran ali prenesi spodnjo predlogo.');
}).then(scrollToSection);
