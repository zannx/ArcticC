const search = document.getElementById('find');
const matches = document.getElementById('matches');
const chapters = document.getElementById('chapters');
if (chapters && matchMedia('(max-width: 780px)').matches) chapters.open = false;

const fold = text => text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
const topics = (window.arcticTopics || []).map(row => ({
    ...row, heading: fold(row.title + ' ' + row.label), text: fold(row.body)
}));
function filter() {
    const term = fold(search.value.trim());
    matches.hidden = !term;
    matches.replaceChildren();
    if (!term) return;
    if (!topics.length) {
        matches.textContent = 'Search unavailable. Browse the chapters below.';
        return;
    }
    const words = term.split(/\s+/);
    const results = topics.filter(row => row.heading.includes(term));
    for (const row of topics) {
        if (results.length >= 24) break;
        if (!row.heading.includes(term) && words.every(word => row.text.includes(word) || row.heading.includes(word)))
            results.push(row);
    }
    if (!results.length) matches.textContent = 'No matching sections.';
    for (const row of results.slice(0, 24)) {
        const link = document.createElement('a');
        link.textContent = row.title + ' / ' + row.label;
        link.href = row.href;
        matches.append(link);
    }
}
search.oninput = filter;
document.addEventListener('keydown', event => {
    if (event.key === '/' && !event.ctrlKey && !event.metaKey && !event.altKey && event.target !== search) {
        event.preventDefault();
        search.focus();
    } else if (event.key === 'Escape' && !matches.hidden) {
        search.value = '';
        filter();
        search.focus();
    }
});
search.onkeydown = event => {
    if (event.key === 'Enter' && !matches.hidden) matches.querySelector('a')?.click();
};
// Some hosts redirect docs.html to /docs. Use the generated chapter selection.
const firstSteps = document.querySelector('#chapters a[href="docs.html"][aria-current="page"]');
for (const code of document.querySelectorAll('pre > .language-arcticc')) {
    if (!firstSteps || code.textContent.includes('"dep:')) continue;
    const link = document.createElement('a');
    link.href = document.body.dataset.playground + '#code=' + encodeURIComponent(code.textContent.trimEnd());
    link.className = 'try';
    link.textContent = 'Open in playground →';
    code.parentNode.after(link);
}
for (const table of document.querySelectorAll('article table')) {
    const wrapper = document.createElement('div');
    wrapper.className = 'scroll';
    table.replaceWith(wrapper);
    wrapper.append(table);
}
