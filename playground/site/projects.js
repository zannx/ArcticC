function element(tag, value) {
    const node = document.createElement(tag);
    node.textContent = value;
    return node;
}

const status = document.getElementById('directory-status');
try {
    const projects = await (await fetch('projects.json')).json();
    for (const project of projects) {
        const card = document.createElement('article');
        const sl = element('p', project.summary_sl);
        sl.lang = 'sl';
        const links = document.createElement('div');
        for (const [label, target] of [['Guide', project.guide], ['Source', project.source],
            ['Repository', project.repository], [project.license, project.license_url]]) {
            const link = element('a', label);
            link.href = target;
            if (links.childNodes.length) links.append(' · ');
            links.append(link);
        }
        card.append(element('h3', project.name), element('p', project.summary), sl, links);
        document.getElementById(project.kind + '-projects').append(card);
    }
    status.textContent = projects.some(row => row.kind === 'community') ? '' : 'No independent projects have been listed yet.';
} catch {
    status.textContent = 'The project directory could not load. The downloads above are still available.';
}
