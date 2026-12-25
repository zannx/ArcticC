'use strict';

const vscode = require('vscode');
const path = require('node:path');
const { findRuntime, installCli } = require('./cli');
const { runFile } = require('./run');
const { registerDebugger } = require('./debug');

let client;
let stopped = false;
let pending = Promise.resolve();

async function activate(context) {
    stopped = false;
    const output = vscode.window.createOutputChannel('ArcticC CLI');
    let active;
    const env = context.environmentVariableCollection;
    env.persistent = false;
    const usesArcticC = () => vscode.workspace.textDocuments.some(doc =>
        doc.languageId === 'arcticc' && ['file', 'untitled'].includes(doc.uri.scheme));
    const getRuntime = () => findRuntime(() => vscode.commands.executeCommand('dotnet.acquire', {
        version: '10.0', requestingExtensionId: context.extension.id, mode: 'runtime'
    }));

    async function configure(force, forRun) {
        if (stopped || !vscode.workspace.isTrusted) return;
        const config = vscode.workspace.getConfiguration('arcticc');
        if (!forRun && !config.get('languageServer.enabled')) return;
        const explicit = config.get('executable')?.trim();
        const managed = !explicit && config.get('cli.autoInstall');
        let next;
        if (managed) {
            next = await vscode.window.withProgress({
                location: vscode.ProgressLocation.Window, title: 'ArcticC CLI'
            }, async progress => {
                const dotnet = await getRuntime();
                return installCli({
                    root: context.globalStorageUri.fsPath, dotnet, force,
                    report: message => progress.report({ message })
                });
            });
            if (stopped) return;
            if (next.updateError) {
                const message = next.updateError + ' Continuing with ArcticC ' + next.version + '.';
                output.appendLine(message);
                if (force) void vscode.window.showWarningMessage(message);
            } else if (force) {
                void vscode.window.showInformationMessage('ArcticC ' + next.version + ' is ready. Open a new terminal to use it.');
            }
            output.appendLine('ArcticC ' + next.version + ' in ' + next.directory);
            env.prepend('PATH', next.directory + path.delimiter);
        } else {
            if (force) {
                void vscode.window.showInformationMessage('Clear ArcticC: Executable and enable automatic installation to manage the CLI.');
                return;
            }
            next = { command: explicit || 'arcticc', args: [] };
        }
        if (client && active?.directory !== next.directory) {
            await client.stop();
            client = undefined;
        }
        active = next;
    }

    // Installation can start after startup. Start a server only for ArcticC documents.
    function schedule(force = false, forRun = false) {
        pending = pending.then(async () => {
            if (stopped || !vscode.workspace.isTrusted) return;
            if (!active || force) await configure(force, forRun);
            if (!stopped && !forRun && active && !client && usesArcticC() &&
                vscode.workspace.getConfiguration('arcticc').get('languageServer.enabled')) {
                client = await startServer(active);
            }
        }).catch(error => {
            if (stopped) return;
            output.appendLine(error.message);
            void vscode.window.showWarningMessage('ArcticC: ' + error.message +
                ' Syntax highlighting is still available.', 'Show Output').then(choice => {
                if (choice) output.show();
            });
        });
        return pending;
    }

    registerDebugger(vscode, context, getRuntime);
    context.subscriptions.push(output,
        vscode.commands.registerCommand('arcticc.runFile', resource => runFile(vscode, resource, async () => {
            await schedule(false, true);
            return stopped ? undefined : active;
        })),
        vscode.commands.registerCommand('arcticc.updateCli', () => schedule(true)),
        vscode.workspace.onDidGrantWorkspaceTrust(() => schedule()),
        vscode.workspace.onDidOpenTextDocument(doc => {
            if (doc.languageId === 'arcticc') void schedule();
        }));
    await schedule();
}

async function startServer(cli) {
    const { LanguageClient } = require('vscode-languageclient/node');
    // The executable transport defaults to stdio. An explicit transport
    // adds a separate --stdio argument to the language command.
    const server = { command: cli.command, args: [...cli.args, 'lsp'] };
    const options = {
        documentSelector: [
            { scheme: 'file', language: 'arcticc' },
            { scheme: 'untitled', language: 'arcticc' }
        ]
    };
    const serverClient = new LanguageClient('arcticc', 'ArcticC', server, options);
    await serverClient.start();
    return serverClient;
}

async function deactivate() {
    stopped = true;
    await pending;
    await client?.stop();
    client = undefined;
}

module.exports = { activate, deactivate };
