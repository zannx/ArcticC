# ArcticC 1.6 · Projects with multiple files

Keep a script in one file for as long as that is convenient. When the
calculations, presentation and tests start changing independently, give
each a file. The same program can run from a folder, the IDE or the
Playground.

## Start a project

Use the [1.6.0 CLI](https://github.com/zannx/ArcticC/releases/tag/v1.6.0)
and a new directory name. Run the following from the parent directory.

~~~sh
arcticc new modular Trip
arcticc check --strict Trip
arcticc test Trip
arcticc run Trip
arcticc graph Trip
~~~

The program prints `Lakeside · 25 km`. Open `Trip/main.arcticc` and follow
its import into `src/report.arcticc`. The report calls `src/distance.arcticc`
to calculate the distance. Tests are in `tests/trip.test.arcticc` and
`arcticc.json` describes the project. The [starter](templates.md) includes
a README and a license. Use `--github` at creation time to include a workflow.

The commands `run`, `check`, `api`, `compile` and `graph` accept a file
or a project directory. A directory selects `main.arcticc` first, then
`src/main.arcticc`. Passing an explicit file lets you try another entry point.

## Name a module

Replace the first import in `main.arcticc` with this line.

~~~arcticc
import src.report;
~~~

Inside `src/report.arcticc` the corresponding import is `import distance;`.
Each name resolves relative to the importing file. The final segment gives
the module its local name. To choose another name use `import src.report as trip;`
and update `report.` references to `trip.`. Keep the original quoted paths
when sharing with earlier compilers such as the workflow's pinned CLI.
See the [language reference](language-reference.md#imports) for exports,
shared module state and inline imports.

## Inspect dependencies

Open **Graf odvisnosti** from **Ctrl+Shift+P** in the Windows IDE. Select
a node to see incoming and outgoing imports. Press Enter to open a local
source file. Open buffers take precedence over the versions on disk.

~~~sh
arcticc graph Trip --svg > trip.svg
arcticc graph Trip --dot
arcticc graph Trip --json
~~~

The graph follows imports reachable from the selected entry without
executing the code. Standard libraries appear as leaves. Missing sources,
syntax errors and cycles produce diagnostics and a nonzero exit status.
Run `check --strict` separately for semantic checks. To inspect the test
entry, run `arcticc graph Trip/tests/trip.test.arcticc`.

## Edit, build and share

- **Import a symbol** with **Ctrl+.** on a call or constructor in the IDE.
  Review the suggested module and alias.
- **Move a function** with **Ctrl+Shift+R** on its declaration. Choose an
  existing module, inspect the changes to callers and apply them to the
  open tabs. **Ctrl+Shift+S** saves all changed tabs. See the
  [refactoring guide](refactoring.md) for supported dependency patterns.
- **Reuse compiled modules** with `arcticc compile Trip --incremental -o trip-1.exe`.
  Repeat with a new output name. The report shows cached and rebuilt objects.
  This mode applies to [native GCC builds](incremental.md). It still checks
  the whole program and links a fresh executable.
- **Open [Project files](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?project=1)** in the Playground.
  Import the starter ZIP or the project folder. Run from
  any tab, follow a diagnostic into its file and download the source tree
  as a ZIP. Keep the original local project for the manifest, assets and
  workflow. The browser retains one local project draft and imports only
  `.arcticc` sources. App export, WebAssembly export and GitHub pairing
  remain in the single-file editor.

## Explore larger examples

In the [application SDK](sdk.md), run `arcticc graph Examples/sdk/orbit`
to separate the Frost Relay server, simulation and resource loader.
Run `arcticc graph Examples/sdk/api` to see how the weather server uses
its station module. These programs require the local CLI for their HTTP
and filesystem operations.
