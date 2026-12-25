'use strict';

const assert = require('node:assert/strict');
const vscode = require('vscode');

async function run() {
    const extension = vscode.extensions.getExtension('arcticc.arcticc-language');
    assert.ok(extension);
    await extension.activate();
    const document = await vscode.workspace.openTextDocument({
        language: 'arcticc',
        content: 'func seštej(a, b) { return a + b; }\nseštej(1, 2);'
    });
    const pos = new vscode.Position(1, 3);
    const execute = vscode.commands.executeCommand;
    const completion = await execute('vscode.executeCompletionItemProvider', document.uri, pos);
    assert.ok(completion.items.some(item => item.label === 'seštej' && item.detail.includes('seštej(a, b)')));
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
