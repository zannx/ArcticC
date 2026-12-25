'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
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
    console.log("ArcticC editor integration passed");
}

module.exports = { run };
