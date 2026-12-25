'use strict';

const vscode = require('vscode');
const { LanguageClient } = require('vscode-languageclient/node');

let client;

async function activate() {
    const command = vscode.workspace.getConfiguration('arcticc').get('executable');
    // The executable transport defaults to stdio. An explicit transport
    // adds a separate --stdio argument to the language command.
    const server = { command, args: ['lsp'] };
    const options = {
        documentSelector: [
            { scheme: 'file', language: 'arcticc' },
            { scheme: 'untitled', language: 'arcticc' }
        ]
    };
    client = new LanguageClient('arcticc', 'ArcticC', server, options);
    await client.start();
}

async function deactivate() {
    await client?.stop();
}

module.exports = { activate, deactivate };
