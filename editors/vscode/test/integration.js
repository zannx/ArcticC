'use strict';

const assert = require('node:assert/strict');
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
    await testRunFile();
    console.log("ArcticC editor integration passed");
}

async function testRunFile() {
    const parent = fs.realpathSync(os.tmpdir());
    const directory = fs.mkdtempSync(path.join(parent, 'arcticc-run-'));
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
        assert.equal(path.dirname(fs.realpathSync(directory)), parent);
        assert.match(path.basename(directory), /^arcticc-run-[a-zA-Z0-9]{6}$/);
        assert.ok(fs.lstatSync(directory).isDirectory());
        fs.rmSync(directory, { recursive: true, maxRetries: 5 });
    }
}

module.exports = { run };
