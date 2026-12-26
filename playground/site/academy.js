import {lessons, modules, progressKey} from './course.js';
import {challenges} from './challenges.js';
import {$, lang, tr, tag, link, scrollToSection} from './hub.js';

const topics = {
    weather: ['#6df0dc', 'M6 17a4 4 0 0 1 0-8 6 6 0 0 1 12 1 3.5 3.5 0 1 1 0 7H6Z M8 20v2m4-2v2m4-2v2',
        'Read a station name, filter measurements and print a daily report.',
        'Preberi ime postaje, filtriraj meritve in pripravi dnevno poročilo.'],
    trail: ['#ffcc7d', 'M2 19 10 5l5 8 3-5 5 11H2Zm5-9 3 2 3-2',
        'Work with routes, numbers and lists to plan a hike.',
        'S števili in seznami sestavi načrt pohoda.'],
    robot: ['#a7adff', 'M5 8h14a2 2 0 0 1 2 2v9H3v-9a2 2 0 0 1 2-2ZM12 8V4m-2 0h4M8 12v3m8-3v3M1 12v4m22-4v4',
        'Turn coordinates and commands into a mission for a rover.',
        'Iz koordinat in ukazov sestavi nalogo za raziskovalnega robota.'],
    network: ['#7dd4ff', 'M3 9a13 13 0 0 1 18 0M6 12a9 9 0 0 1 12 0M9 15a5 5 0 0 1 6 0M13 19a1 1 0 1 1-2 0 1 1 0 1 1 2 0',
        'Process sensor packets and build a summary of the network.',
        'Obdelaj pakete senzorjev in pripravi pregled omrežja.']
};
const url = (item, type = 'lesson') => './?' + type + '=' + item.id + '&lang=' + lang;
const done = (item, task = false) => {
    try {
        return localStorage.getItem(task ? 'arcticc.challenge.1.' + lang + '.' + item.id :
            progressKey(lang, item)) === 'ok';
    } catch { return false; }
};
function icon(path) {
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    const drawing = document.createElementNS(svg.namespaceURI, 'path');
    drawing.setAttribute('d', path);
    svg.append(drawing);
    return svg;
}

function render() {
    const count = lessons.filter(item => done(item)).length;
    const first = lessons.find(item => !done(item));
    $('#subtitle').textContent = tr('Write your first program, test it in the browser and build a project of your own.',
        'Napiši prvi program, ga preveri v brskalniku in ustvari svoj projekt.');
    $('#start').replaceChildren(link(first ? (count ? tr('Continue →', 'Nadaljuj →') : tr('Start learning →', 'Začni z vajami →')) :
        tr('Try a challenge →', 'Reši izziv →'), first ? url(first) : '#challenges', true),
        link(tr('Challenges', 'Izzivi'), '#challenges'), link(tr('Team contest', 'Tekmovanje'), '#contest'),
        link(tr('For teachers', 'Za učitelje'), '#schools'));
    $('#lessons h2').textContent = tr('Learning path', 'Učna pot');
    $('#score').textContent = count + ' / ' + lessons.length + tr(' complete on this device', ' opravljenih vaj na tej napravi');
    $('#modules').replaceChildren();
    for (const group of modules) {
        const [tone, drawing, en, sl] = topics[group.id];
        const todo = group.lessons.find(item => !done(item));
        const count = group.lessons.filter(item => done(item)).length;
        const entry = tag('article'), top = tag('div', null, 'card-top'), list = tag('details');
        entry.style.setProperty('--tone', tone);
        top.append(icon(drawing), tag('span', count + ' / ' + group.lessons.length));
        const progress = tag('progress');
        progress.max = group.lessons.length;
        progress.value = count;
        progress.setAttribute('aria-label', group[lang]);
        list.append(tag('summary', tr('All exercises', 'Vse vaje')));
        group.lessons.forEach(item => list.append(link((done(item) ? '✓ ' : '') +
            (lessons.indexOf(item) + 1) + '. ' + item[lang].title, url(item))));
        entry.append(top, tag('h3', group[lang]), tag('p', tr(en, sl)), progress,
            link(todo ? tr('Open exercise →', 'Odpri vajo →') : tr('Review →', 'Ponovi →'), url(todo ?? group.lessons[0])), list);
        $('#modules').append(entry);
    }
    $('#challenges h2').textContent = tr('Project challenges', 'Projektni izzivi');
    $('#challenges p').textContent = tr('Solve in the browser. Download your code and replace main.arcticc in the starter ZIP to run the same checks on GitHub.',
        'Reši izziv v brskalniku. Prenesi svojo kodo in z njo zamenjaj main.arcticc v projektu ZIP za enake preizkuse na GitHubu.');
    $('#tasks').replaceChildren();
    for (const item of challenges) {
        const card = tag('article'), actions = tag('div', null, 'actions');
        actions.append(link(tr('Solve →', 'Reši →'), url(item, 'challenge')),
            link(tr('Starter ZIP ↓', 'Projekt ZIP ↓'), 'challenge-' + item.id + '-' + lang + '.zip'));
        card.append(tag('h3', (done(item, true) ? '✓ ' : '') + item[lang].title), tag('p', item[lang].intro),
            tag('code', item.cases[0].input + ' → ' + item.cases[0].output), actions);
        $('#tasks').append(card);
    }
}
$('#contest h2').textContent = tr('Field station challenge', 'ArcticC na terenu');
$('#contest .heading span').textContent = tr('60 min · 3 tasks · 12 points', '60 min · 3 naloge · 12 točk');
$('#contest p').textContent = tr('Team up for a coding contest. Solve the three projects above, then test your programs on fresh measurements. The organizer ranks anonymous answers offline.',
    'V paru rešita zgornje tri naloge in preizkusita programe z novimi meritvami. Organizator iz anonimnih odgovorov izračuna uvrstitve brez internetne povezave.');
$('#contest .actions').append(link(tr('Contest kit ↓', 'Tekmovalni paket ↓'), 'contest-kit.zip', true),
    link(tr('How to host a round →', 'Kako izvesti tekmovanje →'),
        'docs-challenges.html#' + tr('team-contest', 'tekmovanje-v-parih')));
$('#schools h2').textContent = tr('Teach with ArcticC', 'ArcticC pri pouku');
$('#schools p').textContent = tr('Choose a 45-minute lesson, a 90-minute university lab or a 60-minute project on powering a radio with sunlight. The bilingual kit includes worksheets, tests and separate instructor solutions.',
    'Izberi 45-minutno učno uro, 90-minutne laboratorijske vaje ali 60-minutni projekt s sončnim oddajnikom. Dvojezični paket vsebuje učne liste, preizkuse in ločene rešitve za učitelje.');
$('#schools .actions').append(link(tr('Teacher kit ↓', 'Paket za učitelje ↓'), 'school-kit.zip', true),
    link(tr('Solar relay starter ↓', 'Sončni oddajnik ↓'), 'challenge-relay-' + lang + '.zip'),
    link(tr('Printable worksheet', 'Delovni list za tisk'), 'worksheet-' + lang + '.html'),
    link(tr('Teaching guide →', 'Priročnik za pouk →'), 'docs-education.html'),
    link(tr('Six greenhouse lessons in Slovenian →', 'Pametni rastlinjak · šest učnih ur →'), 'docs-sola.html'));
$('#more').append(link(tr('Course guide', 'Vodnik po vajah'), 'docs-course.html'),
    link(tr('Publish a project', 'Objavi projekt'), 'docs-github.html'),
    link(tr('Explore the SDK', 'Razišči SDK'), 'community.html?lang=' + lang + '#sdk'));
render();
scrollToSection();
window.addEventListener('pageshow', event => { if (event.persisted) render(); });
window.addEventListener('storage', render);
