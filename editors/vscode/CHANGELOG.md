# Changelog

## 1.1.1

- Highlight `izpiši` in both English and Slovenian mode. Keep `izpisi` and `print` highlighted for existing code.
- Use `izpiši` in the Slovenian example. Running this spelling and checking it in the editor require an updated ArcticC CLI. With CLI 1.0.0, use `izpisi` or `print`.

## 1.1.0

- Add TextMate highlighting for English and Slovenian ArcticC source, including typed declarations, strings, interpolation and degree-sign comments.
- Keep highlighting available in Restricted Mode. Use `arcticc.languageServer.enabled` to disable the optional language server.
- Include the standalone grammar's MIT license in the extension.

## 1.0.0

- Connect VS Code to `arcticc lsp` for diagnostics, completions, signature help, hover, Go to Definition and formatting.
