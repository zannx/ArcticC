const search = document.getElementById('find');
const matches = document.getElementById('matches');
const chapters = document.getElementById('chapters');
if (matchMedia('(max-width: 780px)').matches) chapters.open = false;

let headings;
async function filter() {
    const term = search.value.trim().toLowerCase();
    matches.hidden = !term;
    if (!term) return;
    try {
        headings ??= fetch('topics.json').then(response => response.json());
        const topics = await headings;
        if (term !== search.value.trim().toLowerCase()) return;
        matches.replaceChildren();
        const results = topics.filter(row => (row.title + ' ' + row.label).toLowerCase().includes(term));
        if (!results.length) matches.textContent = 'No matching headings.';
        for (const row of results) {
            const link = document.createElement('a');
            link.textContent = row.title + ' / ' + row.label;
            link.href = row.href;
            matches.append(link);
        }
    } catch {
        headings = null;
        matches.textContent = 'Search unavailable. Browse the chapters below.';
    }
}
search.oninput = filter;
search.onkeydown = event => {
    if (event.key === 'Enter' && !matches.hidden) matches.querySelector('a')?.click();
};
// Some hosts redirect docs.html to /docs. Use the generated chapter selection.
const firstSteps = document.querySelector('#chapters a[href="docs.html"][aria-current="page"]');
for (const code of document.querySelectorAll('pre > .language-arcticc')) {
    if (!firstSteps || code.textContent.includes('"dep:')) continue;
    const link = document.createElement('a');
    link.href = './#code=' + encodeURIComponent(code.textContent.trimEnd());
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
