'use strict';

const path = require('node:path');
const os = require('node:os');

async function saveProgram(vscode, resource, action) {
    const { workspace, window } = vscode;
    if (!workspace.isTrusted) return;

    // A title button in a split editor can target a different file from the
    // active editor. Capture the target before waiting for a save or install.
    const document = resource
        ? workspace.textDocuments.find(doc => doc.uri.toString() === resource.toString())
        : window.activeTextEditor?.document;
    if (document?.languageId !== 'arcticc' || !['file', 'untitled'].includes(document.uri.scheme)) {
        void window.showWarningMessage('Open an ArcticC file to ' + action + ' it.');
        return;
    }

    let uri = document.uri;
    if (document.isUntitled) {
        // Older VS Code versions cannot return the new URI after Save As.
        if (!workspace.save) {
            void window.showInformationMessage('Save this program as an .arcticc file, then ' + action + ' it again.');
            return;
        }
        uri = await workspace.save(uri);
        if (!uri || uri.scheme !== 'file') return;
    } else if (document.isDirty && !await document.save()) {
        return;
    }
    if (workspace.isTrusted) return uri;
}

async function runFile(vscode, resource, getCli) {
    const { workspace, window } = vscode;
    try {
        const uri = await saveProgram(vscode, resource, 'run');
        if (!uri) return;
        const cli = await getCli();
        if (!cli || !workspace.isTrusted) return;

        // Pass a real argument vector. Paths are never pasted into a shell.
        // Without an open folder, VS Code requires the home directory and
        // an omitted cwd would make the task resolve a missing workspaceFolder.
        const cwd = workspace.workspaceFolders?.length ? path.dirname(uri.fsPath) : os.homedir();
        const execution = new vscode.ProcessExecution(cli.command, [...cli.args, 'run', uri.fsPath], { cwd });
        const task = new vscode.Task({ type: 'arcticc', file: uri.toString() },
            workspace.getWorkspaceFolder(uri) || vscode.TaskScope.Global,
            'Run ' + path.basename(uri.fsPath), 'ArcticC', execution);
        task.presentationOptions = {
            reveal: vscode.TaskRevealKind.Always, focus: true, panel: vscode.TaskPanelKind.Dedicated,
            clear: true, echo: false, showReuseMessage: false
        };
        await vscode.tasks.executeTask(task);
    } catch (error) {
        void window.showErrorMessage('ArcticC could not run the file. ' + error.message);
    }
}

module.exports = { runFile, saveProgram };
