import {$, lang, tr, tag, link} from './hub.js';

if (lang === 'sl') {
    document.title = 'Avtorji · ArcticC';
    for (const el of document.querySelectorAll('[data-sl]')) el.textContent = el.dataset.sl;
    $('nav').setAttribute('aria-label', 'Glavni meni');
    $('nav .brand + a').href = './?lang=sl';
}
const params = new URLSearchParams(location.search);
const areas = new Map([
    ['all', tr('All topics', 'Vse teme')], ['game', tr('Games', 'Igre')], ['ui', tr('Interfaces', 'Vmesniki')],
    ['web', tr('Web', 'Splet')], ['tests', tr('Tests', 'Preizkusi')], ['docs', tr('Docs', 'Navodila')],
    ['hardware', tr('Hardware', 'Strojna oprema')]
]);
const search = $('#filter'), area = $('#area'), results = $('#results'), status = $('#status-line');
const fold = text => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
const profileUrl = owner => 'people.html?' + new URLSearchParams({lang, author:owner});
const board = 'people.html?lang=' + lang;
const actions = (...items) => {
    const row = tag('div', null, 'actions');
    row.append(...items);
    return row;
};
const github = 'https://github.com/zannx/ArcticC/issues';
const local = (obj, key) => tr(obj[key], obj[key + '_sl'] || obj[key]);
function taskCard(task, author, project) {
    const card = tag('article', null, 'task ' + task.area);
    const top = tag('div', null, 'card-top');
    top.append(tag('span', areas.get(task.area)), link('@' + author.owner, profileUrl(author.owner)));
    const subject = local(task, 'title');
    const ticket = new URLSearchParams({template:'collaboration.yml', title:'[Collaboration] ' + subject,
        project:project.source, task:subject});
    const discussions = new URLSearchParams({q:'is:issue "' + project.source + '"'});
    card.append(top, tag('h3', subject), tag('p', local(task, 'detail')),
        link(local(project, 'name') + ' ↗', project.source),
        actions(link(tr('Discuss on GitHub ↗', 'Predlagaj rešitev ↗'), github + '/new?' + ticket),
            link(tr('Existing threads', 'Pogovori'), github + '?' + discussions)));
    return card;
}

function authorCard(author, full) {
    const card = tag('article', null, full ? 'profile strip' : 'person');
    const top = tag('div', null, 'profile-top');
    const initials = tag('span', author.owner[0].toUpperCase(), 'monogram');
    initials.setAttribute('aria-hidden', 'true');
    const name = tag('div');
    const heading = tag(full ? 'h2' : 'h3');
    if (full) heading.textContent = '@' + author.owner;
    else heading.append(link('@' + author.owner, profileUrl(author.owner)));
    name.append(heading, tag('small', [
        tr('Projects', 'Projekti') + ' ' + author.projects.length,
        tr('Libraries', 'Knjižnice') + ' ' + author.libraries.length,
        tr('Tasks', 'Naloge') + ' ' + author.tasks.length].join(' · ')));
    top.append(initials, name);
    card.append(top);
    if (author.bio) card.append(tag('p', local(author, 'bio')));
    const links = actions(link('GitHub ↗', 'https://github.com/' + author.owner));
    if (!full) links.prepend(link(tr('View profile →', 'Odpri profil →'), profileUrl(author.owner)));
    card.append(links);
    return card;
}

function entries(heading, cards) {
    if (!cards.length) return;
    const grid = tag('div', null, 'grid');
    if (heading) results.append(tag('h2', heading));
    grid.append(...cards);
    results.append(grid);
}
function profile(author, projects, packages) {
    const back = link(tr('← All authors', '← Vsi avtorji'), board + '&view=authors');
    results.append(actions(back, link(tr('All tasks', 'Vse naloge'), board)));
    if (!author) {
        status.textContent = tr('This author is not listed.', 'Tega avtorja ni v imeniku.');
        return;
    }
    document.title = '@' + author.owner + ' · ArcticC';
    results.append(authorCard(author, true));
    entries(tr('Tasks', 'Naloge'), author.tasks.map(t => taskCard(t, author, projects.get(t.project))));
    entries(tr('Projects', 'Projekti'), author.projects.map(id => {
        const p = projects.get(id), card = tag('article', null, 'entry');
        card.append(tag('small', p.kind === 'example' ? tr('ArcticC example', 'Primer ArcticC') :
            tr('Community project', 'Projekt skupnosti')), tag('h3', local(p, 'name')), tag('p', local(p, 'summary')),
            actions(link(tr('Guide ↗', 'Navodila ↗'), p.guide), link(tr('Source ↗', 'Koda ↗'), p.source),
                link(p.license, p.license_url)));
        return card;
    }));
    entries(tr('Libraries', 'Knjižnice'), author.libraries.map(name => {
        const pkg = packages.find(p => p.name === name && p.author.toLowerCase() === author.owner.toLowerCase());
        const card = tag('article', null, 'entry');
        const query = new URLSearchParams({lang, package:name});
        card.append(tag('h3', name), tag('p', local(pkg, 'summary')),
            actions(link(tr('Versions and install →', 'Različice in namestitev →'), 'community.html?' + query + '#libraries-list')));
        return card;
    }));
}

async function get(path) {
    const response = await fetch(path);
    if (!response.ok) throw new Error(path);
    return response.json();
}
async function load() {
    const [people, rows, packages] = await Promise.all(['people.json','projects.json','registry/catalog.json'].map(get));
    const projects = new Map(rows.map(p => [p.id, p]));
    const owner = params.get('author');
    if (owner) return profile(people.find(p => p.owner.toLowerCase() === owner.toLowerCase()), projects, packages);
    const tasks = people.flatMap(person => person.tasks.map(t => ({person,t,p:projects.get(t.project)})));
    for (const [key,label] of areas) {
        if (key === 'all' || tasks.some(({t}) => t.area === key)) area.add(new Option(label,key));
    }
    area.setAttribute('aria-label', tr('Topic', 'Tema'));
    search.value = (params.get('q') || '').slice(0, search.maxLength);
    if (areas.has(params.get('area')) && tasks.some(({t}) => t.area === params.get('area'))) area.value = params.get('area');
    let authors = params.get('view') === 'authors';
    function render() {
        area.hidden = authors;
        $('#authors').setAttribute('aria-pressed', String(authors));
        $('#tasks').setAttribute('aria-pressed', String(!authors));
        search.placeholder = authors ? tr('Author, library or project…','Avtor, knjižnica ali projekt…') :
            tr('Search tasks…','Išči po nalogah…');
        search.setAttribute('aria-label', search.placeholder);
        const q = fold(search.value.trim());
        const match = fields => fold(fields.join(' ')).includes(q);
        const cards = authors
            ? people.filter(a => match(['@' + a.owner, a.bio, a.bio_sl, ...a.libraries,
                ...a.projects.flatMap(id => [projects.get(id).name, projects.get(id).name_sl])])).map(a => authorCard(a, false))
            : tasks.filter(({person,t,p}) => (area.value === 'all' || area.value === t.area) &&
                match([t.title, t.title_sl, t.detail, t.detail_sl, p.name, p.name_sl, '@' + person.owner]))
                .map(({person,t,p}) => taskCard(t, person, p));
        results.replaceChildren();
        entries(null, cards);
        status.textContent = !cards.length ? tr('No matches.', 'Ni zadetkov.') : authors
            ? tr('Listed GitHub accounts', 'Računi GitHub v imeniku') + ' · ' + cards.length
            : tr('Ideas for contributions. GitHub opens a draft for you to review.',
                'Ideje za prispevke. GitHub odpre osnutek, ki ga pred oddajo pregledaš.');
        const url = new URL(location.href);
        for (const [key,value] of [['view', authors ? 'authors' : ''], ['area',area.value === 'all' || authors ? '' : area.value],
                ['q',search.value.trim()]]) {
            if (value) url.searchParams.set(key,value);
            else url.searchParams.delete(key);
        }
        history.replaceState(null, '', url);
    }
    for (const button of ['authors','tasks']) $('#' + button).onclick = () => {
        authors = button === 'authors';
        search.value = '';
        render();
    };
    search.oninput = area.onchange = render;
    render();
    $('#directory').hidden = false;
}
load().catch(() => {
    results.replaceChildren();
    status.textContent = tr('Cannot load the directory. Please reload.', 'Imenika ni mogoče naložiti. Osveži stran.');
});
