export const $ = selector => document.querySelector(selector);
export const lang = new URL(location.href).searchParams.get('lang') === 'sl' ? 'sl' : 'en';
export const tr = (en, sl) => lang === 'sl' ? sl : en;
document.documentElement.lang = lang;
$('#lang').value = lang;
$('#lang').onchange = event => {
    const url = new URL(location.href);
    url.searchParams.set('lang', event.target.value);
    location.assign(url);
};
for (const name of ['academy', 'community', 'projects', 'cup']) {
    $('nav [href="' + name + '.html"]')?.setAttribute('href', name + '.html?lang=' + lang);
}

export function tag(name, text, cls) {
    const el = document.createElement(name);
    if (text) el.textContent = text;
    if (cls) el.className = cls;
    return el;
}

export function link(text, href, primary = false) {
    const a = tag('a', text, primary ? 'primary' : '');
    a.href = href;
    if (href.endsWith('.zip')) a.download = '';
    return a;
}
export function scrollToSection() {
    const fragment = location.hash.slice(1);
    if (fragment) document.getElementById(fragment)?.scrollIntoView();
}
