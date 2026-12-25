import {lessons} from './course.js';

const $ = id => document.getElementById(id);
const labels = {
    en: {course: 'Weather station', step: 'Lesson', hint: 'Hint', solution: 'Solution',
        check: 'Check', next: 'Next lesson →', finish: 'Explore projects →', input: 'Input',
        expected: 'Expected', actual: 'Received', retry: 'Fix the error in the console.',
        passed: 'All checks passed', choose: 'Choose a lesson', reset: 'Reset lesson',
        run: 'Run', stop: 'Stop', output: 'Output', share: 'Share'},
    sl: {course: 'Vremenska postaja', step: 'Vaja', hint: 'Namig', solution: 'Rešitev',
        check: 'Preveri', next: 'Naslednja vaja →', finish: 'Razišči projekte →', input: 'Vhod',
        expected: 'Pričakovano', actual: 'Rezultat', retry: 'Odpravi napako iz konzole.',
        passed: 'Vsi preizkusi so uspeli', choose: 'Izberi vajo', reset: 'Ponastavi vajo',
        run: 'Zaženi', stop: 'Ustavi', output: 'Izpis', share: 'Deli'}
};

export function openCourse(load) {
    const params = new URLSearchParams(location.search);
    if (!params.has('lesson') || location.hash.startsWith('#code=')) return;
    let index = Math.max(0, lessons.findIndex(item => item.id === params.get('lesson')));
    let lang = params.get('lang') === 'sl' ? 'sl' : 'en';
    const picker = $('example'), drafts = new Map(), completed = new Set();
    const key = item => 'arcticc.course.1.' + lang + '.' + item.id;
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
    function resetFeedback() {
        $('next').hidden = $('finish').hidden = true;
        $('feedback').textContent = '';
        delete $('feedback').dataset.state;
    }
    function progress() {
        picker.replaceChildren();
        $('progress').replaceChildren();
        lessons.forEach((item, i) => {
            const done = passed(item);
            const title = (i + 1) + '. ' + item[lang].title;
            picker.add(new Option((done ? '✓ ' : '') + title, i));
            const part = document.createElement('button');
            part.title = title;
            part.setAttribute('aria-label', (done ? '✓ ' : '') + title);
            part.classList.toggle('done', done);
            if (i === index) part.setAttribute('aria-current', 'step');
            part.onclick = () => select(i, lang);
            $('progress').append(part);
        });
        picker.value = index;
    }
    function render() {
        const item = lessons[index], lesson = item[lang], words = labels[lang];
        const url = new URL(location.href);
        url.searchParams.set('lesson', item.id);
        url.searchParams.set('lang', lang);
        history.replaceState(null, '', url);
        $('learn-link').href = url.href;
        $('lang').value = lang;
        $('course').lang = lang;
        document.title = lesson.title + ' · ArcticC';
        $('level').textContent = words.course + '  /  ' + words.step + ' ' + (index + 1) + ' / ' + lessons.length;
        $('lesson-title').textContent = lesson.title;
        for (const id of ['intro', 'task', 'hint']) $(id).textContent = lesson[id];
        $('hint-label').textContent = words.hint;
        $('answer-label').textContent = words.solution;
        $('answer').textContent = lesson.solution;
        $('course').querySelectorAll('details').forEach(el => el.open = false);
        $('verify').querySelector('span').textContent = words.check;
        $('share').querySelector('span').textContent = words.share;
        $('show-output').querySelector('span').textContent = words.output;
        $('show-input').textContent = words.input;
        $('run').querySelector('span').textContent = words.run;
        $('next').textContent = words.next;
        $('finish').textContent = words.finish;
        picker.setAttribute('aria-label', words.choose);
        $('reset').title = words.reset;
        $('reset').setAttribute('aria-label', words.reset);
        progress();
    }
    function select(i, language) {
        drafts.set(key(lessons[index]), {code: $('source').value.split('\n'), input: $('input').value});
        lang = language;
        index = i;
        render();
        load(index, drafts.get(key(lessons[index])));
    }
    picker.onchange = () => select(Number(picker.value), lang);
    $('lang').onchange = () => select(index, $('lang').value);
    $('next').onclick = () => { select(index + 1, lang); $('source').focus(); };
    render();
    return {
        get index() { return index; },
        get labels() { return labels[lang]; },
        get example() { return {code: lessons[index][lang].starter.split('\n'), input: lessons[index].cases[0].input}; },
        get cases() { return lessons[index].cases; },
        resetFeedback,
        finish({check, Output, Error}) {
            const feedback = $('feedback'), words = labels[lang], item = lessons[index];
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
            $(index + 1 < lessons.length ? 'next' : 'finish').hidden = false;
        }
    };
}
