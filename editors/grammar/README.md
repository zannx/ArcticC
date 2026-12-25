# ArcticC TextMate grammar

The grammar in [syntaxes/arcticc.tmLanguage.json](syntaxes/arcticc.tmLanguage.json)
recognizes `.arcticc` files with the TextMate scope `source.arcticc`.
This directory is self-contained and licensed under [MIT](LICENSE).
It works without the ArcticC compiler, language server or VS Code extension.

The grammar recognizes English keywords, typed declarations, functions,
qualified types, numbers, characters, strings and expressions embedded in
interpolated strings. The `°` delimiter starts and ends a block comment.
A `#jezik sl` directive before the first code token also enables Slovenian
keywords for the rest of the file, including interpolated expressions.

~~~arcticc
#jezik sl
° Celsius to Fahrenheit °
func pretvori(c: število): število {
    vrni c * 9 / 5 + 32;
}
lokalno meritev: število = 12.5;
izpiši($"{{F}} = {pretvori(meritev)}");
~~~

The grammar recognizes `izpiši`, the older `izpisi` spelling and `print`
as output functions in both keyword modes. Running the new spelling
requires an updated ArcticC CLI. Use `izpisi` or `print` with CLI 1.0.0.

## Test

Use Node.js 20 or newer. From this directory, run

~~~sh
npm ci --ignore-scripts
npm test
~~~

Tests use VS Code's TextMate engine and Oniguruma WebAssembly bindings.
To test a packaged copy, point the `ARCTICC_GRAMMAR_PATH` environment
variable at the extracted JSON file. The tests compare its bytes to the
standalone grammar and tokenize both language modes.

## Reuse

Copy this directory without `node_modules` to use it as an independent
grammar repository. Keep the license with the grammar. The package manifest
records the scope and language association. The grammar uses no external
grammar includes. A language definition using this grammar should reference
`source.arcticc`.

TextMate highlights lexical patterns. Validation, symbol resolution and type
checking belong to the [ArcticC language server](https://github.com/zannx/ArcticC/blob/master/docs/lsp.md).
For example, comments or line breaks inside a declaration header may prevent
the name or its annotation from receiving a declaration-specific color.
