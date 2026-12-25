import {lessons, modules, progressKey} from './course.js';
import {challenges} from './challenges.js';

const $ = id => document.getElementById(id);
const labels = {
    en: {step: 'Lesson', hint: 'Hint', solution: 'Solution', language: 'Course language',
        done: 'complete', challenge: 'Challenge', selectProject: 'Choose a challenge', resetProject: 'Reset challenge',
        download: 'Get GitHub project', nextProject: 'Next challenge →', all: 'All challenges →',
        check: 'Check', next: 'Next lesson →', finish: 'Explore projects →', input: 'Input',
        expected: 'Expected', actual: 'Received', retry: 'Fix the error in the console.',
        passed: 'All checks passed', choose: 'Choose a lesson', reset: 'Reset lesson',
        run: 'Run', stop: 'Stop', output: 'Output', share: 'Share'},
    sl: {step: 'Vaja', hint: 'Namig', solution: 'Rešitev', language: 'Jezik tečaja',
        done: 'opravljeno', challenge: 'Izziv', selectProject: 'Izberi izziv', resetProject: 'Ponastavi izziv',
        download: 'Prenesi projekt za GitHub', nextProject: 'Naslednji izziv →', all: 'Vsi izzivi →',
        check: 'Preveri', next: 'Naslednja vaja →', finish: 'Razišči projekte →', input: 'Vhod',
        expected: 'Pričakovano', actual: 'Rezultat', retry: 'Odpravi napako iz konzole.',
        passed: 'Vsi preizkusi so uspeli', choose: 'Izberi vajo', reset: 'Ponastavi vajo',
        run: 'Zaženi', stop: 'Ustavi', output: 'Izpis', share: 'Deli'}
};

export function openCourse(load) {
    const params = new URLSearchParams(location.search);
    const challenge = params.has('challenge');
    const param = challenge ? 'challenge' : 'lesson';
    if (!params.has(param) || location.hash.startsWith('#code=')) return;
    const groups = challenge ? [{en: 'GitHub projects', sl: 'Projekti na GitHubu', lessons: challenges}] : modules;
    const items = challenge ? challenges : lessons;
    let index = Math.max(0, items.findIndex(item => item.id === params.get(param)));
    let lang = params.get('lang') === 'sl' ? 'sl' : 'en';
    const picker = $('example'), drafts = new Map(), completed = new Set();
    const key = item => challenge ? 'arcticc.challenge.1.' + lang + '.' + item.id : progressKey(lang, item);
    const passed = item => {
        if (completed.has(key(item))) return true;
        try { return localStorage.getItem(key(item)) === 'ok'; } catch { return false; }
    };
    document.body.classList.add('learning');
    $('course').hidden = $('verify').hidden = false;
    document.querySelector('.hero').hidden = true;
    $('editor-link').removeAttribute('aria-current');
    $('editor-link').classList.remove('active');
    $('learn-link').classList.add('active');
    $('learn-link').setAttribute('aria-current', 'page');
    if (challenge) {
        const download = document.createElement('a');
        download.id = 'project-download';
        download.download = '';
        $('answer').closest('details').replaceWith(download);
    }
    $('progress').setAttribute('role', 'group');
    function resetFeedback() {
        $('next').hidden = $('finish').hidden = true;
        $('feedback').textContent = '';
        delete $('feedback').dataset.state;
    }
    function progress() {
        const words = labels[lang], current = items[index];
        picker.replaceChildren();
        $('progress').replaceChildren();
        let start = 0;
        for (const group of groups) {
            const active = group.lessons.includes(current);
            const section = document.createElement('optgroup');
            const count = group.lessons.filter(passed).length;
            section.label = group[lang] + ' · ' + count + '/' + group.lessons.length + ' ' + words.done;
            picker.append(section);
            if (active) {
                $('progress').setAttribute('aria-label', section.label);
                $('level').textContent = group[lang] + '  /  ' + (challenge ? words.challenge : words.step) +
                    ' ' + (index + 1) + ' / ' + items.length;
            }
            for (const item of group.lessons) {
                const i = start++, done = passed(item);
                const title = (i + 1) + '. ' + item[lang].title;
                section.append(new Option((done ? '✓ ' : '') + title, i));
                if (!active) continue;
                const part = document.createElement('button');
                part.title = title + (done ? ' · ' + words.done : '');
                part.setAttribute('aria-label', part.title);
                part.classList.toggle('done', done);
                if (i === index) part.setAttribute('aria-current', 'step');
                part.onclick = () => {
                    select(i, lang);
                    $('progress').querySelector('[aria-current]').focus();
                };
                $('progress').append(part);
            }
        }
        picker.value = index;
    }
    function render() {
        const item = items[index], lesson = item[lang], words = labels[lang];
        const url = new URL(location.href);
        url.searchParams.delete(challenge ? 'lesson' : 'challenge');
        url.searchParams.set(param, item.id);
        url.searchParams.set('lang', lang);
        history.replaceState(null, '', url);
        $('learn-link').href = 'academy.html?lang=' + lang + (challenge ? '#challenges' : '');
        $('lang').setAttribute('aria-label', words.language);
        $('lang').value = lang;
        $('course').lang = lang;
        document.querySelector('.tools').lang = lang;
        document.title = lesson.title + ' · ArcticC';
        $('lesson-title').textContent = lesson.title;
        for (const id of ['intro', 'task', 'hint']) $(id).textContent = lesson[id];
        $('hint-label').textContent = words.hint;
        if (challenge) {
            $('project-download').textContent = words.download;
            $('project-download').href = 'challenge-' + item.id + '-' + lang + '.zip';
            $('finish').href = $('learn-link').href;
        } else {
            $('answer-label').textContent = words.solution;
            $('answer').textContent = lesson.solution;
        }
        $('course').querySelectorAll('details').forEach(el => el.open = false);
        $('verify').querySelector('span').textContent = words.check;
        $('share').querySelector('span').textContent = words.share;
        $('show-output').querySelector('span').textContent = words.output;
        $('show-input').textContent = words.input;
        $('run').querySelector('span').textContent = words.run;
        $('next').textContent = challenge ? words.nextProject : words.next;
        $('finish').textContent = challenge ? words.all : words.finish;
        picker.setAttribute('aria-label', challenge ? words.selectProject : words.choose);
        $('reset').title = challenge ? words.resetProject : words.reset;
        $('reset').setAttribute('aria-label', $('reset').title);
        progress();
    }
    function select(i, language) {
        drafts.set(key(items[index]), {code: $('source').value.split('\n'), input: $('input').value});
        lang = language;
        index = i;
        render();
        load(index, drafts.get(key(items[index])));
    }
    picker.onchange = () => select(Number(picker.value), lang);
    $('lang').onchange = () => select(index, $('lang').value);
    $('next').onclick = () => { select(index + 1, lang); $('source').focus(); };
    render();
    return {
        get index() { return index; },
        get labels() { return labels[lang]; },
        get example() { return {code: items[index][lang].starter.split('\n'), input: items[index].cases[0].input}; },
        get cases() { return items[index].cases; },
        resetFeedback,
        finish({check, Output, Error}) {
            const feedback = $('feedback'), words = labels[lang], item = items[index];
            feedback.dataset.state = check.passed ? 'success' : 'error';
            if (!check.passed) {
                const test = item.cases[check.index];
                const value = s => JSON.stringify(s.length > 100 ? s.slice(0, 100) + '…' : s);
                feedback.textContent = (check.index + 1) + '/' + item.cases.length + '  ·  ' +
                    (test.input ? words.input + ' ' + value(test.input) + '  ·  ' : '') +
                    (Error ? words.retry : words.expected + ' ' + value(test.output) + '  ·  ' + words.actual + ' ' + value(Output));
                return;
            }
            completed.add(key(item));
            // Only completed IDs persist. Source, answers and input stay in this document.
            try { localStorage.setItem(key(item), 'ok'); } catch { /* Storage is optional. */ }
            progress();
            feedback.textContent = '✓ ' + words.passed + ' (' + item.cases.length + ')';
            $(index + 1 < items.length ? 'next' : 'finish').hidden = false;
        }
    };
}
