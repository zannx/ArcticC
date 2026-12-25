'use strict';

const path = require('node:path');
const { saveProgram } = require('./run');

const launch = { type: 'arcticc', request: 'launch', name: 'ArcticC: Debug File' };

function registerDebugger(vscode, context, getRuntime) {
    const { workspace, window, debug } = vscode;

    async function debugFile(resource) {
        try {
            const uri = await saveProgram(vscode, resource, 'debug');
            if (!uri) return;
            return await debug.startDebugging(workspace.getWorkspaceFolder(uri), { ...launch, program: uri.fsPath });
        } catch (error) {
            void window.showErrorMessage('ArcticC could not debug the file. ' + error.message);
        }
    }

    const provider = {
        async resolveDebugConfiguration(folder, config, token) {
            if (!workspace.isTrusted || token?.isCancellationRequested) return;
            // F5 with no launch.json supplies an empty configuration. Capture the
            // current document before Save As can change the active editor.
            if (config.program === undefined || config.program === '${file}') {
                if (window.activeTextEditor?.document.languageId !== 'arcticc') return;
                const uri = await saveProgram(vscode, undefined, 'debug');
                if (!uri || token?.isCancellationRequested) return;
                return { ...launch, ...config, program: uri.fsPath };
            }
            return { ...launch, ...config };
        },

        async resolveDebugConfigurationWithSubstitutedVariables(folder, config, token) {
            if (!workspace.isTrusted || token?.isCancellationRequested) return;
            const { program, cwd, args, stopOnEntry } = config;
            if (typeof program !== 'string' || !path.isAbsolute(program) ||
                (cwd !== undefined && (typeof cwd !== 'string' || !path.isAbsolute(cwd)))) {
                void window.showErrorMessage('ArcticC debugging requires absolute paths for program and cwd.');
                return;
            }
            if ((stopOnEntry !== undefined && typeof stopOnEntry !== 'boolean') ||
                (args !== undefined && (!Array.isArray(args) || args.some(arg => typeof arg !== 'string')))) {
                void window.showErrorMessage('Use a boolean for stopOnEntry and an array of strings for args.');
                return;
            }
            // A launch configuration may target an open file in another editor.
            const doc = workspace.textDocuments.find(d => d.uri.scheme === 'file' && d.uri.fsPath === program);
            if (doc?.isDirty && !await doc.save()) return;
            if (!workspace.isTrusted || token?.isCancellationRequested) return;
            return { ...config, cwd: cwd ?? path.dirname(program) };
        }
    };

    const factory = {
        async createDebugAdapterDescriptor() {
            if (!workspace.isTrusted) return;
            const dotnet = await getRuntime();
            if (!workspace.isTrusted) return;
            // The interpreter and adapter ship together. Neither the workspace
            // nor the user's configured CLI determines the adapter executable.
            const adapter = context.asAbsolutePath('debug/ArcticC.dll');
            return new vscode.DebugAdapterExecutable(dotnet, [adapter, 'dap'], { cwd: path.dirname(adapter) });
        }
    };

    context.subscriptions.push(
        vscode.commands.registerCommand('arcticc.debugFile', debugFile),
        debug.registerDebugConfigurationProvider(launch.type, provider),
        debug.registerDebugAdapterDescriptorFactory(launch.type, factory));
}

module.exports = { registerDebugger };
