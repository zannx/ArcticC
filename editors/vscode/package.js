'use strict';

const fs = require('node:fs');
const path = require('node:path');
const os = require('node:os');
const { execFileSync } = require('node:child_process');
const manifest = require('./package.json');
const lock = require('./package-lock.json');
const copyGrammar = require('./grammar');
const buildDebugAdapter = require('./build-debug');

const root = path.resolve(__dirname, '../..');
const output = path.join(root, 'artifacts', 'ArcticC-' + manifest.version);
const vsix = path.join(output, manifest.name + '-' + manifest.version + '.vsix');
const stage = fs.mkdtempSync(path.join(os.tmpdir(), 'arcticc-vsix-'));

function npm(...args) {
    execFileSync(process.execPath, [process.env.npm_execpath, ...args], { cwd: stage, stdio: 'inherit' });
}

try {
    // Use a clean staging directory. Never include a developer's untracked
    // files or a previously populated node_modules directory in the VSIX.
    fs.mkdirSync(output, { recursive: true });
    const files = ['package.json', 'package-lock.json', 'extension.js', 'run.js', 'debug.js', 'cli.js', 'record-lock.js', 'releases.js', 'unpack.js',
        'language-configuration.json', 'README.md', 'CHANGELOG.md', '.vscodeignore'];
    for (const file of files)
        fs.copyFileSync(path.join(__dirname, file), path.join(stage, file));
    fs.copyFileSync(path.join(root, 'LICENSE'), path.join(stage, 'LICENSE'));
    copyGrammar(stage);
    buildDebugAdapter(stage);
    npm('ci', '--ignore-scripts', '--no-fund', '--no-audit');

    const notices = [];
    for (const [folder, pkg] of Object.entries(lock.packages)) {
        if (!folder || pkg.dev) continue;
        const directory = path.join(stage, folder);
        const license = fs.readdirSync(directory).find(name => /^license(\..*)?$/i.test(name));
        if (!license) throw new Error('Missing license for ' + folder);
        const name = JSON.parse(fs.readFileSync(path.join(directory, 'package.json'), 'utf8')).name;
        notices.push(name + ' ' + pkg.version + ' (' + pkg.license + ')\n' +
            fs.readFileSync(path.join(directory, license), 'utf8').trim());
    }
    fs.writeFileSync(path.join(stage, 'THIRD-PARTY-NOTICES.txt'), notices.join('\n\n') + '\n');
    npm('exec', '--yes', '--ignore-scripts', '--package=@vscode/vsce@3.6.2', '--',
        'vsce', 'package', '--out', vsix);
} finally {
    fs.rmSync(stage, { recursive: true, force: true });
}
