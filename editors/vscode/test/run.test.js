'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { runFile } = require('../run');
const manifest = require('../package.json');

function file(name) {
    const fsPath = path.resolve('test projects', name);
    return { scheme: 'file', fsPath, toString: () => 'file:' + fsPath };
}

function fixture() {
    const document = { uri: file('Živjo & svet.arcticc'), languageId: 'arcticc', isDirty: true };
    const actions = [];
    document.save = async () => { actions.push('save'); return true; };
    const cli = { command: path.resolve('runtime path', 'dotnet'), args: ['tool path/ArcticC.dll'] };
    const getCli = async () => { actions.push('cli'); return cli; };
    const tasks = [];
    const messages = [];
    const vscode = {
        workspace: {
            isTrusted: true, textDocuments: [document], getWorkspaceFolder: () => undefined
        },
        window: {
            activeTextEditor: { document },
            showWarningMessage: msg => messages.push(msg),
            showErrorMessage: msg => messages.push(msg)
        },
        TaskScope: { Global: 1 }, TaskRevealKind: { Always: 1 }, TaskPanelKind: { Dedicated: 2 },
        ProcessExecution: class {
            constructor(command, args, options) { Object.assign(this, { command, args, options }); }
        },
        Task: class {
            constructor(definition, scope, name, source, execution) {
                Object.assign(this, { definition, scope, name, source, execution });
            }
        },
        tasks: { executeTask: task => { actions.push('run'); tasks.push(task); } }
    };
    return { vscode, document, getCli, cli, tasks, actions, messages };
}

test('the editor title offers Run File for trusted ArcticC editors', () => {
    const { commands, menus } = manifest.contributes;
    const run = commands.find(c => c.command === 'arcticc.runFile');
    assert.equal(run.icon, '$(play)');
    assert.equal(run.enablement, 'isWorkspaceTrusted');
    const button = menus['editor/title'].find(c => c.command === run.command);
    assert.match(button.when, /resourceLangId == arcticc/);
    assert.match(button.group, /^navigation/);
});

test('the palette saves the active program, then launches a process with separate arguments', async () => {
    const { vscode, document, getCli, cli, tasks, actions } = fixture();
    await runFile(vscode, undefined, getCli);
    assert.deepEqual(actions, ['save', 'cli', 'run']);
    const [task] = tasks;
    assert.equal(task.execution.command, cli.command);
    assert.deepEqual(task.execution.args, ['tool path/ArcticC.dll', 'run', document.uri.fsPath]);
    assert.equal(task.execution.options.cwd, require('node:os').homedir());
    assert.equal(task.presentationOptions.focus, true);
    assert.equal(task.scope, vscode.TaskScope.Global);
});

test('a title click runs the selected split editor with the configured executable', async () => {
    const { vscode, tasks, actions } = fixture();
    const other = { uri: file('other.arcticc'), languageId: 'arcticc', isDirty: false };
    vscode.workspace.textDocuments.push(other);
    const folder = { name: 'project' };
    vscode.workspace.workspaceFolders = [folder];
    vscode.workspace.getWorkspaceFolder = () => folder;
    await runFile(vscode, other.uri, () => ({ command: 'my-arcticc', args: [] }));
    assert.deepEqual(actions, ['run']);
    assert.equal(tasks[0].scope, folder);
    assert.equal(tasks[0].execution.options.cwd, path.dirname(other.uri.fsPath));
    assert.equal(tasks[0].execution.command, 'my-arcticc');
    assert.deepEqual(tasks[0].execution.args, ['run', other.uri.fsPath]);
});

test('a canceled save never executes old contents or starts the CLI', async () => {
    const { vscode, document, getCli, actions } = fixture();
    document.save = async () => false;
    await runFile(vscode, document.uri, getCli);
    document.isUntitled = true;
    vscode.workspace.save = async () => undefined;
    await runFile(vscode, undefined, getCli);
    assert.deepEqual(actions, []);
});

test('an untitled program uses the path returned by Save As', async () => {
    const { vscode, document, getCli, tasks } = fixture();
    document.uri = { scheme: 'untitled' };
    document.isUntitled = true;
    const saved = file('saved.arcticc');
    vscode.workspace.save = async () => saved;
    await runFile(vscode, undefined, getCli);
    assert.equal(tasks[0].execution.args.at(-1), saved.fsPath);
});

test('restricted windows, virtual documents, stale resources and other languages cannot run', async () => {
    const { vscode, document, getCli, actions } = fixture();
    vscode.workspace.isTrusted = false;
    await runFile(vscode, document.uri, getCli);
    vscode.workspace.isTrusted = true;
    await runFile(vscode, file('closed.arcticc'), getCli);
    document.languageId = 'plaintext';
    await runFile(vscode, undefined, getCli);
    document.languageId = 'arcticc';
    document.uri.scheme = 'git';
    await runFile(vscode, undefined, getCli);
    assert.deepEqual(actions, []);
});

test('failed CLI setup skips the task and launch errors are visible', async () => {
    const { vscode, tasks, messages } = fixture();
    await runFile(vscode, undefined, () => undefined);
    assert.equal(tasks.length, 0);
    await runFile(vscode, undefined, () => { throw new Error('test failure'); });
    assert.match(messages[0], /test failure/);
});
