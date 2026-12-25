'use strict';

const { test } = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { registerDebugger } = require('../debug');
const { contributes, activationEvents } = require('../package.json');

function document(name) {
    const fsPath = path.resolve('test projects', name);
    return {
        languageId: 'arcticc', isDirty: true,
        uri: { scheme: 'file', fsPath, toString: () => 'file:' + fsPath },
        async save() { this.isDirty = false; return true; }
    };
}

function fixture() {
    const current = document('Živjo & svet.arcticc');
    const context = {
        subscriptions: [],
        asAbsolutePath: file => path.resolve('extension root', file)
    };
    const sessions = [], errors = [];
    const registrations = {};
    const vscode = {
        workspace: { isTrusted: true, textDocuments: [current], getWorkspaceFolder: () => undefined },
        window: {
            activeTextEditor: { document: current },
            showErrorMessage: msg => errors.push(msg),
            showWarningMessage: msg => errors.push(msg)
        },
        commands: { registerCommand(name, handler) {
            assert.equal(name, 'arcticc.debugFile');
            registrations.debugFile = handler;
        } },
        debug: {
            registerDebugConfigurationProvider(type, provider) {
                assert.equal(type, 'arcticc');
                registrations.provider = provider;
            },
            registerDebugAdapterDescriptorFactory(type, factory) {
                assert.equal(type, 'arcticc');
                registrations.factory = factory;
            },
            startDebugging(folder, config) { sessions.push({ folder, config }); return true; }
        },
        DebugAdapterExecutable: class {
            constructor(command, args, options) { Object.assign(this, { command, args, options }); }
        }
    };
    const runtime = path.resolve('runtime path', 'dotnet');
    registerDebugger(vscode, context, async () => {
        assert.ok(vscode.workspace.isTrusted);
        return runtime;
    });
    return { current, context, sessions, errors, runtime, ...vscode, ...registrations };
}

test('F5, editor debugging and gutter breakpoints are scoped to ArcticC', () => {
    const [adapter] = contributes.debuggers;
    assert.ok(activationEvents.includes('onDebugResolve:arcticc'));
    assert.equal(adapter.type, 'arcticc');
    assert.deepEqual(adapter.languages, ['arcticc']);
    assert.deepEqual(contributes.breakpoints, [{ language: 'arcticc' }]);
    assert.equal(adapter.initialConfigurations[0].program, '${file}');
    const command = contributes.commands.find(c => c.command === 'arcticc.debugFile');
    assert.equal(command.enablement, 'isWorkspaceTrusted');
    const button = contributes.menus['editor/title'].find(c => c.command === command.command);
    assert.match(button.when, /isWorkspaceTrusted && resourceLangId == arcticc/);
    assert.match(button.group, /^navigation/);
});

test('F5 saves the current program, resolves its directory and uses the bundled interpreter', async () => {
    const { provider, factory, current, context, runtime } = fixture();
    const config = await provider.resolveDebugConfiguration(undefined, {});
    assert.equal(current.isDirty, false);
    const resolved = await provider.resolveDebugConfigurationWithSubstitutedVariables(undefined, config);
    assert.equal(resolved.type, 'arcticc');
    assert.equal(resolved.request, 'launch');
    assert.equal(resolved.stopOnEntry, undefined);
    assert.equal(resolved.program, current.uri.fsPath);
    assert.equal(resolved.cwd, path.dirname(current.uri.fsPath));
    const adapter = await factory.createDebugAdapterDescriptor();
    assert.equal(adapter.command, runtime);
    assert.deepEqual(adapter.args, [context.asAbsolutePath('debug/ArcticC.dll'), 'dap']);
    assert.deepEqual(adapter.options, { cwd: context.asAbsolutePath('debug') });
});

test('Debug File uses the selected split editor and respects canceled saves', async () => {
    const { workspace, current, sessions, debugFile } = fixture();
    const other = document('second.arcticc');
    workspace.textDocuments.push(other);
    const folder = { name: 'project' };
    workspace.getWorkspaceFolder = () => folder;
    await debugFile(other.uri);
    assert.equal(sessions[0].folder, folder);
    assert.equal(sessions[0].config.program, other.uri.fsPath);
    assert.ok(current.isDirty && !other.isDirty);
    current.save = async () => false;
    await debugFile();
    assert.equal(sessions.length, 1);
});

test('F5 uses the returned Save As path or aborts on cancel', async () => {
    const { workspace, current, provider } = fixture();
    current.isUntitled = true;
    current.uri = { scheme: 'untitled' };
    workspace.save = async () => undefined;
    assert.equal(await provider.resolveDebugConfiguration(undefined, {}), undefined);
    const saved = document('saved.arcticc');
    workspace.save = async () => saved.uri;
    const config = await provider.resolveDebugConfiguration(undefined, { program: '${file}' });
    assert.equal(config.program, saved.uri.fsPath);
});

test('explicit launch configs save the target after substitution and preserve program arguments', async () => {
    const { provider, current, errors } = fixture();
    const config = await provider.resolveDebugConfiguration(undefined, {
        program: '${workspaceFolder}/main.arcticc', cwd: path.resolve('my project'),
        args: ['one two', '&', 'Ž'], stopOnEntry: true
    });
    assert.ok(current.isDirty);
    config.program = current.uri.fsPath;
    const resolve = values => provider.resolveDebugConfigurationWithSubstitutedVariables(undefined, values);
    assert.deepEqual(await resolve(config), config);
    assert.equal(current.isDirty, false);
    assert.equal(await resolve({ ...config, program: 'relative.arcticc' }), undefined);
    assert.equal(await resolve({ ...config, cwd: 1 }), undefined);
    assert.equal(await resolve({ ...config, args: ['a', 2] }), undefined);
    assert.equal(errors.length, 3);
    current.isDirty = true;
    current.save = async () => false;
    assert.equal(await resolve(config), undefined);
});

test('restricted windows, canceled requests and unrelated editors do not launch a program', async () => {
    const { provider, workspace, factory, sessions, current, debugFile } = fixture();
    workspace.isTrusted = false;
    await debugFile();
    assert.equal(sessions.length, 0);
    assert.equal(await provider.resolveDebugConfiguration(undefined, {}), undefined);
    assert.equal(await factory.createDebugAdapterDescriptor(), undefined);
    workspace.isTrusted = true;
    assert.equal(await provider.resolveDebugConfiguration(undefined, {}, { isCancellationRequested: true }), undefined);
    current.languageId = 'plaintext';
    assert.equal(await provider.resolveDebugConfiguration(undefined, {}), undefined);
    assert.equal(current.isDirty, true);
});
