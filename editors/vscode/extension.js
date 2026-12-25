'use strict';

const vscode = require('vscode');

let client;

async function activate(context) {
    if (!vscode.workspace.isTrusted) {
        context.subscriptions.push(vscode.workspace.onDidGrantWorkspaceTrust(startServer));
        return;
    }
    await startServer();
}

async function startServer() {
    const config = vscode.workspace.getConfiguration('arcticc');
    if (!config.get('languageServer.enabled')) return;
    const { LanguageClient } = require('vscode-languageclient/node');
    const command = config.get('executable');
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
