'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { test, before, after } = require('node:test');
const tm = require('vscode-textmate');
const onig = require('vscode-oniguruma');
const manifest = require('../package.json');

const contribution = manifest.contributes.grammars[0];
const source = path.resolve(__dirname, '..', contribution.path);
const file = process.env.ARCTICC_GRAMMAR_PATH || source;
let registry;
let grammar;

before(async () => {
    await onig.loadWASM(fs.readFileSync(require.resolve('vscode-oniguruma/release/onig.wasm')));
    registry = new tm.Registry({
        onigLib: Promise.resolve(onig),
        loadGrammar: async scope => {
            assert.equal(scope, 'source.arcticc');
            return tm.parseRawGrammar(fs.readFileSync(file, 'utf8'), file);
        }
    });
    grammar = await registry.loadGrammar(contribution.scopeName);
});

after(() => registry?.dispose());

function tokenize(...lines) {
    let state = tm.INITIAL;
    return lines.map(line => {
        const { tokens, ruleStack } = grammar.tokenizeLine(line, state);
        state = ruleStack;
        return tokens.map(token => ({
            text: line.slice(token.startIndex, token.endIndex),
            scopes: token.scopes
        }));
    });
}

function expect(tokens, text, scope, occurrence = 0) {
    const token = tokens.filter(t => t.text === text)[occurrence];
    assert.ok(token, 'Missing token ' + JSON.stringify(text));
    assert.ok(token.scopes.includes(scope + '.arcticc'), JSON.stringify(token) + ' expected ' + scope);
}

test('standalone manifest and packaged grammar agree on the ArcticC scope', () => {
    assert.equal(manifest.license, 'MIT');
    assert.match(fs.readFileSync(path.resolve(__dirname, '../LICENSE'), 'utf8'), /MIT License/);
    const raw = JSON.parse(fs.readFileSync(file, 'utf8'));
    assert.equal(contribution.scopeName, raw.scopeName);
    assert.deepEqual(raw.fileTypes, ['arcticc']);
    assert.equal(manifest.contributes.languages[0].id, contribution.language);
    assert.deepEqual(manifest.contributes.languages[0].extensions, ['.arcticc']);
    assert.deepEqual(fs.readFileSync(file), fs.readFileSync(source));
});

test('English control flow, logical operators and constants', () => {
    const words = 'if else while for switch case default break continue fallthrough return';
    const [tokens] = tokenize(words + ' and or not xor true false null');
    for (const word of words.split(' ')) expect(tokens, word, 'keyword.control');
    for (const op of ['and', 'or', 'not', 'xor']) expect(tokens, op, 'keyword.operator.logical');
    expect(tokens, 'true', 'constant.language.boolean');
    expect(tokens, 'false', 'constant.language.boolean');
    expect(tokens, 'null', 'constant.language.null');
});

for (const mode of ['English', 'Slovenian']) {
    test(mode + ' highlights izpiši, izpisi and print only as direct calls', () => {
        const [, direct, other] = tokenize(mode === 'Slovenian' ? '#jezik sl' : '',
            'izpiši("Živjo"); izpisi (1); print(2);',
            'log.izpiši(3); izpišiVse(4); izpiši = 5;');
        for (const name of ['izpiši', 'izpisi', 'print'])
            expect(direct, name, 'support.function.builtin');
        expect(other, 'izpiši', 'entity.name.function.call');
        expect(other, 'izpišiVse', 'entity.name.function.call');
        expect(other, 'izpiši', 'variable.other.readwrite', 1);
        assert.ok(other.every(token => !token.scopes.includes('support.function.builtin.arcticc')));
    });
}

test('Slovenian is opt-in and remains enabled inside expressions', () => {
    const [plain, , late] = tokenize('za = in + lokalno + nič;', '#jezik sl', 'če = 3;');
    for (const name of ['za', 'in', 'lokalno', 'nič']) expect(plain, name, 'variable.other.readwrite');
    expect(late, 'če', 'variable.other.readwrite');
    const words = 'če sicer dokler za izberi primer privzeto prekini nadaljuj preidi vrni';
    const [, directive, tokens, text, declaration] = tokenize('° uvod °', '  #jezik sl ',
        words + ' in ali ne res neres nič return', '$"{res in ne neres}"',
        'func prikaz(privzetoIme: logično = res): število { vrni 3; }');
    expect(directive, '#jezik sl', 'keyword.control.directive');
    for (const word of words.split(' ')) expect(tokens, word, 'keyword.control');
    for (const op of ['in', 'ali', 'ne']) expect(tokens, op, 'keyword.operator.logical');
    expect(tokens, 'return', 'keyword.control');
    expect(tokens, 'nič', 'constant.language.null');
    expect(text, 'res', 'constant.language.boolean');
    expect(text, 'ne', 'keyword.operator.logical');
    expect(declaration, 'res', 'constant.language.boolean');
    expect(declaration, 'število', 'support.type');
});

test('contextual names, annotations, qualified types and Unicode identifiers', () => {
    const [imports, type, fn, local, values, names] = tokenize(
        'import "measure.arcticc" as m;', 'export type Čas { čas: number; }',
        'export func preberiČas(vhod: m.Vrednost, n: number = 1): Čas { return Čas(n); }',
        'local ura_2: m.Vrednost = 2.75;', 'enum Barva { Črna, Modra }',
        'local = enum + export + number + čevelj + ifx;');
    expect(imports, 'import', 'keyword.control.import');
    expect(imports, 'as', 'keyword.control.import');
    expect(type, 'export', 'storage.modifier.export');
    expect(type, 'Čas', 'entity.name.type');
    expect(type, 'čas', 'variable.other.member');
    expect(fn, 'preberiČas', 'entity.name.function');
    expect(fn, 'vhod', 'variable.parameter');
    expect(fn, 'm', 'entity.name.namespace');
    expect(fn, 'Vrednost', 'support.type');
    expect(fn, 'Čas', 'support.type');
    expect(local, 'ura_2', 'variable.other.definition');
    expect(local, '2.75', 'constant.numeric');
    expect(values, 'enum', 'storage.type.enum');
    for (const name of ['local', 'enum', 'export', 'number', 'čevelj', 'ifx'])
        expect(names, name, 'variable.other.readwrite');
});

test('Slovenian declarations and imports preserve public names', () => {
    const [, imports, type, values, local] = tokenize('#jezik sl', 'uvozi "x.arcticc" kot x;',
        'export tip Barva { ime: niz; }', 'naštevanje Smer { Levo, Desno }',
        'lokalno moč: število = 4;');
    expect(imports, 'uvozi', 'keyword.control.import');
    expect(imports, 'kot', 'keyword.control.import');
    expect(type, 'export', 'storage.modifier.export');
    expect(type, 'tip', 'storage.type');
    expect(type, 'niz', 'support.type');
    expect(values, 'naštevanje', 'storage.type.enum');
    expect(local, 'lokalno', 'storage.modifier.local');
});

test('degree comments persist over lines and quotes suppress comment delimiters', () => {
    const [first, second, third] = tokenize('° func "ignored"', '#jezik sl',
        '° print("°if°", \'č\', "\\n\\\"\\\\\\q");');
    expect(first, ' func "ignored"', 'comment.block');
    expect(second, '#jezik sl', 'comment.block');
    expect(third, 'print', 'support.function.builtin');
    expect(third, '°if°', 'string.quoted.double');
    expect(third, 'č', 'string.quoted.single');
    for (const escape of ['\\n', '\\"', '\\\\']) expect(third, escape, 'constant.character.escape');
    expect(third, '\\q', 'invalid.illegal.escape');
});

test('nested interpolation, quoted braces and expression comments', () => {
    const [tokens] = tokenize('print($"{{{user.name}}} {f($"nested {n + 1}", "}", ° } ° x)}");');
    expect(tokens, '{{', 'constant.character.escape.brace');
    expect(tokens, '}}', 'constant.character.escape.brace');
    expect(tokens, 'name', 'variable.other.member');
    expect(tokens, 'f', 'entity.name.function.call');
    expect(tokens, 'n', 'meta.embedded.inline');
    expect(tokens, '+', 'keyword.operator.arithmetic');
    expect(tokens, ' } ', 'comment.block');
    expect(tokens, ';', 'punctuation.terminator.statement');
    assert.equal(tokens.filter(t => t.scopes.includes('punctuation.section.interpolation.end.arcticc')).length, 3);
});

test('unterminated quotes recover on the next line, comparisons and calls retain their roles', () => {
    const [, , line] = tokenize('text = "incomplete', "ch = 'a", 'if (a <= 3 && b != 0) { items.push(x); }');
    expect(line, 'if', 'keyword.control');
    expect(line, '<=', 'keyword.operator.comparison');
    expect(line, '!=', 'keyword.operator.comparison');
    expect(line, '&&', 'keyword.operator.logical');
    expect(line, 'push', 'entity.name.function.call');
});
