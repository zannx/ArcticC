'use strict';

const assert = require('node:assert/strict');
const { EventEmitter, once } = require('node:events');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const vscode = require('vscode');

async function run() {
    const extension = vscode.extensions.getExtension('arcticc.arcticc-language');
    assert.ok(extension);
    const [grammar] = extension.packageJSON.contributes.grammars;
    assert.equal(grammar.scopeName, 'source.arcticc');
    const syntax = fs.readFileSync(path.join(extension.extensionPath, grammar.path));
    assert.deepEqual(syntax, fs.readFileSync(path.resolve(__dirname, '../../grammar', grammar.path)));
    assert.deepEqual(fs.readFileSync(path.join(extension.extensionPath, 'syntaxes/LICENSE.txt')),
        fs.readFileSync(path.resolve(__dirname, '../../grammar/LICENSE')));
    await extension.activate();
    const document = await vscode.workspace.openTextDocument({
        language: 'arcticc',
        content: 'func seštej(a, b) { return a + b; }\nseštej(1, 2);'
    });
    const pos = new vscode.Position(1, 3);
    const execute = vscode.commands.executeCommand;
    // The first ArcticC document starts the server asynchronously after installation.
    let ready = false;
    for (let i = 0; i < 100 && !ready; i++) {
        const completion = await execute('vscode.executeCompletionItemProvider', document.uri, pos);
        ready = completion?.items.some(item => item.label === 'seštej' && item.detail?.includes('seštej(a, b)'));
        if (!ready) await new Promise(resolve => setTimeout(resolve, 100));
    }
    assert.ok(ready, 'ArcticC language server did not start');
    const sl = await vscode.workspace.openTextDocument({ language: 'arcticc', content: '#jezik sl\nizpis' });
    const aliases = await execute('vscode.executeCompletionItemProvider', sl.uri, new vscode.Position(1, 5));
    assert.ok(aliases.items.some(item => item.label === 'izpiši'));
    const definitions = await execute('vscode.executeDefinitionProvider', document.uri, pos);
    assert.ok(definitions.some(item => item.range.start.isEqual(new vscode.Position(0, 5))));
    const signature = await execute('vscode.executeSignatureHelpProvider', document.uri, new vscode.Position(1, 10));
    assert.equal(signature.signatures[0].label, 'seštej(a, b)');
    assert.equal(signature.activeParameter, 1);
    const edits = await execute('vscode.executeFormatDocumentProvider', document.uri,
        { tabSize: 4, insertSpaces: true });
    assert.ok(edits.length > 0);
    const parent = fs.realpathSync(os.tmpdir());
    const directory = fs.mkdtempSync(path.join(parent, 'arcticc-run-'));
    try {
        await testRunFile(directory);
        await testDebugFile(directory);
    } finally {
        assert.equal(path.dirname(fs.realpathSync(directory)), parent);
        assert.match(path.basename(directory), /^arcticc-run-[a-zA-Z0-9]{6}$/);
        assert.ok(fs.lstatSync(directory).isDirectory());
        fs.rmSync(directory, { recursive: true, maxRetries: 5 });
    }
    console.log("ArcticC editor integration passed");
}

async function testRunFile(directory) {
    const file = path.join(directory, 'run & save.arcticc');
    const marker = path.join(directory, 'result.txt');
    const output = vscode.workspace.workspaceFolders?.length ? 'result.txt' : marker.split(path.sep).join('/');
    let listener, timer;
    try {
        fs.writeFileSync(file, 'import "std:fs" as fs;\n');
        const document = await vscode.workspace.openTextDocument(vscode.Uri.file(file));
        const editor = await vscode.window.showTextDocument(document);
        assert.ok(await editor.edit(edit => edit.insert(new vscode.Position(1, 0),
            `assert(fs.writeText(${JSON.stringify(output)}, "OK").ok);\n`)));
        assert.ok(document.isDirty);

        // Subscribe first so a short program cannot finish before we start listening.
        const finished = new Promise((resolve, reject) => {
            listener = vscode.tasks.onDidEndTaskProcess(({ execution, exitCode }) => {
                const task = execution.task;
                if (task.source === 'ArcticC' && task.definition.type === 'arcticc') resolve(exitCode);
            });
            timer = setTimeout(() => reject(new Error('ArcticC run task did not finish')), 30000);
        });
        const [exitCode] = await Promise.all([
            finished, vscode.commands.executeCommand('arcticc.runFile', document.uri)
        ]);
        assert.equal(exitCode, 0);
        assert.equal(document.isDirty, false);
        assert.equal(fs.readFileSync(file, 'utf8'), document.getText());
        assert.equal(fs.readFileSync(marker, 'utf8'), 'OK');
    } finally {
        clearTimeout(timer);
        listener?.dispose();
    }
}

async function testDebugFile(directory) {
    const file = path.join(directory, 'začetek & test.arcticc');
    fs.writeFileSync(file, '#jezik sl\nfunc zvišaj(x) {\n    y = x + 1;\n    vrni y;\n}\nn = 2;\n');
    const doc = await vscode.workspace.openTextDocument(vscode.Uri.file(file));
    const editor = await vscode.window.showTextDocument(doc);
    const call = new vscode.Position(6, 0);
    assert.ok(await editor.edit(edit => edit.insert(call, 'n = zvišaj(n);\nizpiši(n);\n')));
    assert.ok(doc.isDirty);

    const point = new vscode.SourceBreakpoint(new vscode.Location(doc.uri, call));
    const events = new EventEmitter();
    const thread = { threadId: 1 };
    let timer, session, exitCode, output = '', phase = 'launch';
    const tracker = vscode.debug.registerDebugAdapterTrackerFactory('arcticc', {
        createDebugAdapterTracker(candidate) {
            if (candidate.configuration.program !== doc.uri.fsPath) return;
            session = candidate;
            return {
                onDidSendMessage(message) {
                    if (message.type !== 'event') return;
                    const { event, body } = message;
                    if (event === 'output' && body.category === 'stdout') output += body.output;
                    if (event === 'exited') exitCode = body.exitCode;
                    if (event === 'stopped') events.emit('stopped', body);
                }
            };
        }
    });
    const listener = vscode.debug.onDidTerminateDebugSession(ended => {
        if (ended.id !== session?.id) return;
        session = undefined;
        events.emit('done');
    });

    async function stop(command, line) {
        phase = command;
        // Subscribe first. A small program can stop before the command resolves.
        const stopped = once(events, 'stopped');
        if (command === 'launch') assert.ok(await vscode.commands.executeCommand('arcticc.debugFile', doc.uri));
        else await session.customRequest(command, thread);
        const [body] = await stopped;
        assert.equal(body.reason, command === 'launch' ? 'breakpoint' : 'step');
        assert.equal(body.threadId, thread.threadId);
        const { stackFrames } = await session.customRequest('stackTrace', thread);
        assert.equal(stackFrames[0].line, line);
        return stackFrames[0].id;
    }

    async function debug() {
        await stop('launch', 7);
        assert.equal(doc.isDirty, false);
        assert.equal(fs.readFileSync(file, 'utf8'), doc.getText());
        const frameId = await stop('stepIn', 3);
        const { scopes } = await session.customRequest('scopes', { frameId });
        const { variablesReference } = scopes.find(scope => scope.name === 'Locals');
        const { variables } = await session.customRequest('variables', { variablesReference });
        assert.equal(variables.find(v => v.name === 'x').value, '2');
        await stop('next', 4);
        const caller = await stop('stepOut', 8);
        const watch = await session.customRequest('evaluate', { frameId: caller, expression: 'n', context: 'watch' });
        assert.equal(watch.result, '3');
        phase = 'continue';
        const finished = once(events, 'done');
        await session.customRequest('continue', thread);
        await finished;
        assert.equal(exitCode, 0);
        assert.equal(output, '3');
    }

    try {
        vscode.debug.addBreakpoints([point]);
        const timeout = new Promise((_, reject) => {
            timer = setTimeout(() => reject(new Error('ArcticC debugger timed out during ' + phase)), 30000);
        });
        await Promise.race([debug(), timeout]);
    } finally {
        clearTimeout(timer);
        tracker.dispose();
        listener.dispose();
        vscode.debug.removeBreakpoints([point]);
        if (session) await vscode.debug.stopDebugging(session);
    }
}

module.exports = { run };
