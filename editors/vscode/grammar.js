'use strict';

const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const extension = require('./package.json');
const grammar = require('../grammar/package.json');

// The standalone grammar directory is the only source of the syntax rules.
// Copy its bytes and license both for local development and for the VSIX.
function copyGrammar(stage) {
    const source = path.resolve(__dirname, '../grammar');
    assert.deepEqual(extension.contributes.grammars, grammar.contributes.grammars);
    const [contribution] = grammar.contributes.grammars;
    const syntax = path.join(source, contribution.path);
    const definition = JSON.parse(fs.readFileSync(syntax, 'utf8'));
    assert.equal(definition.scopeName, contribution.scopeName);
    assert.deepEqual(extension.contributes.languages[0].extensions, definition.fileTypes.map(ext => '.' + ext));
    fs.mkdirSync(path.join(stage, 'syntaxes'), { recursive: true });
    fs.copyFileSync(syntax, path.join(stage, contribution.path));
    fs.copyFileSync(path.join(source, 'LICENSE'), path.join(stage, 'syntaxes', 'LICENSE.txt'));
}

if (require.main === module) copyGrammar(__dirname);
module.exports = copyGrammar;
