# Changelog

## 1.4.0

- Start **ArcticC: Debug File** or press **F5**. Set line breakpoints with **F9**, step over, into and out of functions, and pause or stop a running program.
- Inspect local and outer variables, expand collections and switch between call frames. Enter input for `readLine()` in the Debug Console.
- Include a matching interpreter and debug adapter for .NET 10 so debugging works with an existing CLI installation.

## 1.3.0

- Click **▶ Run File** in the editor title to save and run an ArcticC program in the integrated terminal using the selected CLI.

## 1.2.1

- Keep the newest verified CLI when multiple VS Code windows finish checking for updates out of order. Concurrent installs of the same version share one copy.

## 1.2.0

- Install the latest stable ArcticC CLI in trusted VS Code windows and make it available in new integrated terminals.
- Check for updates on activation after 24 hours or with **ArcticC: Install or Update CLI**. Keep the last working copy if the check fails.
- Use the .NET 10 runtime on PATH or acquire a private runtime through Microsoft's .NET Install Tool. Respect manual CLI paths, highlighting-only mode and Restricted Mode.

## 1.1.1

- Highlight `izpiši` in both English and Slovenian mode. Keep `izpisi` and `print` highlighted for existing code.
- Use `izpiši` in the Slovenian example. Running this spelling and checking it in the editor require an updated ArcticC CLI. With CLI 1.0.0, use `izpisi` or `print`.

## 1.1.0

- Add TextMate highlighting for English and Slovenian ArcticC source, including typed declarations, strings, interpolation and degree-sign comments.
- Keep highlighting available in Restricted Mode. Use `arcticc.languageServer.enabled` to disable the optional language server.
- Include the standalone grammar's MIT license in the extension.

## 1.0.0

- Connect VS Code to `arcticc lsp` for diagnostics, completions, signature help, hover, Go to Definition and formatting.
