// Keep only the static presentation tags used by std:page. In particular,
// never copy URLs, meta refresh, event attributes or interactive controls.
// The parent document always displays source, errors and output as text.
export function staticPage(html) {
    const policy = "default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'";
    const tags = /^<\/?(html|head|title|style|body|main|h1|h2|section|article|p|div|ul|li|table|thead|tbody|tr|th|td|a)>$/i;
    const body = html.replace(/<[^<>]*>|</g, token => {
        if (tags.test(token) || /^<th scope="col">$/i.test(token)) return token;
        if (/^<html lang="[a-z-]+">$/i.test(token)) return token;
        if (/^<a\s/i.test(token)) return '<a>';
        return token === '<' ? '&lt;' : '';
    });
    return '<!doctype html><meta http-equiv="Content-Security-Policy" content="' + policy + '">' + body;
}
