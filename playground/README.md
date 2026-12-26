# ArcticC Playground

## Standalone handbook

From the repository root with the .NET 10 SDK, choose an empty output folder.

~~~sh
dotnet run --project playground/manual/Manual.csproj -c Release -- artifacts/handbook-2.2 --standalone
~~~

Open `artifacts/handbook-2.2/index.html` directly or host that directory on any static server.
Press `/` to search the text of the chapters. Local navigation and search work offline.
Links to the Playground, source repository and online downloads require internet access.
The full Playground build also includes `handbook/index.html` and a portable `handbook.zip`.

## Multi-file projects in ArcticC 1.6

Choose **Project files** in the editor or open `?project=1` on your local
Playground. Use `?project=1&lang=sl` for Slovenian project controls. The new
tab starts with a small weather station or restores one draft saved on this
origin. Restored and imported code waits for **Run**.

1. Select `src/weather.arcticc` and edit the conversion formula. Press
   **Run** or Ctrl / ⌘ + Enter from any file to run `main.arcticc`.
2. Use **New file** to create `src/units.arcticc`. Paste
   `export func twice(n) { return n * 2; }`. In `main.arcticc`, enter
   `import src.units;` followed by `print(units.twice(21));`. Run to see
   `42`. You can also use `import "./src/units.arcticc" as units;`.
3. Use **New folder** for empty directories. File paths also create missing
   parent folders. Click a diagnostic to jump to the file and position.
   The × button next to a file or folder asks before deleting it and all
   its children. The entry file stays in place.
4. Choose **Download ZIP** to keep a copy. Extract it locally and run
   `arcticc run main.arcticc` with CLI 1.6. Use **Open ZIP** to restore
   the source tree, including empty folders. You can also import the
   Playground's `modular.zip` starter or use **Open folder** in browsers
   that support directory selection. Choose the folder containing
   `main.arcticc`. Keep your original license, README and project metadata
   separately. Only the ArcticC sources and their folders are exported.

The project is stored locally in this browser. Download a ZIP before
clearing site data or replacing the draft. If another tab has changed
the saved project, the editor warns and keeps your edits in the current
tab. Console input and output are never included in the draft or ZIP.

Project limits are 64 files and folders combined, 32,768 UTF-16 code units
per file, 262,144 per project and 1 MiB per imported archive. Use relative
paths up to 180 characters, with letters, digits, hyphens, underscores and
interior dots. Files use the lowercase `.arcticc` extension. Local imports
resolve relative to the importing file and stay inside the project. The
worker reads from memory. It never follows imports onto your computer or
the network. Review unfamiliar code before running it. Share, GitHub
publishing, app and WASM exports remain in the single-file editor.

## ArcticC 1.5.0

In the [Playground](https://zannx.github.io/ArcticC/), choose **Export app** to
open a numeric or website example in another tab. Press **Run** and then
**Preview page** for HTML. [Export a WASM module or a complete app ZIP](../docs/web-export.md).
Try sound in Frost Relay or open [Relay Cup](../docs/relay-cup.md) at
`cup.html?lang=sl`. Public entries and the external project gallery are
generated from reviewed files. No credentials or automatic submissions are involved.

## Public Playground

Open the [public Playground](https://zannx.github.io/ArcticC/) and choose
[Start in English](https://zannx.github.io/ArcticC/?lesson=signal&lang=en)
or [Začni v slovenščini](https://zannx.github.io/ArcticC/?lesson=signal&lang=sl)
for the first guided lesson. No installation is required.

For a single example, try the [temperature change](https://zannx.github.io/ArcticC/?example=temperature-change)
from [First steps](../docs/getting-started.md). In the example menu, choose
**Slovenščina** for Slovenian keywords or **Standard input**
to supply a city in the Input tab. Change the example and press **Run**
or **Ctrl / ⌘ + Enter**. Click a source diagnostic to select its location.

ArcticC 1.3 includes a bilingual project catalogue and a
[GitHub publishing guide](../docs/github.md). The editor hands a single
program to a local ArcticC CLI 1.3 process when the author pairs it.
The browser receives no GitHub credentials. A live upload requires GitHub
CLI, a new repository name and explicit confirmation in the terminal.
Use `--dry-run` for local tests. File download works even if a browser
blocks loopback connections.

[Play Frost Relay](https://zannx.github.io/ArcticC/frost-relay.html) in English or [Slovenian](https://zannx.github.io/ArcticC/frost-relay.html?lang=sl).
The game page starts a dedicated WebAssembly worker per tab. It runs the
[SDK simulation](../Examples/sdk/orbit/simulation.arcticc) embedded at build time.
The browser draws each frame and sends controls directly to the worker.
No CLI, local server or account is required to play.

## Run locally

Use the .NET 10 SDK and Python 3.10+ from the root of a checkout or an
extracted `source.zip`. The first build restores the .NET runtime and the
build-time Markdown renderer (Markdig) from NuGet.

~~~sh
python playground/build.py
python -m http.server 8000 --bind 127.0.0.1 --directory playground/dist
~~~

Open [the playground](http://127.0.0.1:8000/). Use HTTP or HTTPS so the
browser can load the module worker. The build tests the community packages,
stages the registry at `registry/` and creates the documentation and downloads.
`source.zip` contains the build inputs, licenses and .NET notices.
`community.zip` contains the community subtree to use with a checkout or
an installed CLI. Pass `--output PATH` for another destination. The builder
refuses to overwrite a modified output directory.

## Documentation and exercises

- [Docs](http://127.0.0.1:8000/docs.html) renders the guides in `docs/` as
  static HTML, with a heading index and editable examples. Add chapters to
  `playground/manual/Program.cs`. Markdig runs during the build only.
- [Course](http://127.0.0.1:8000/?lesson=signal&lang=en) and
  [Tečaj](http://127.0.0.1:8000/?lesson=signal&lang=sl) share the same
  [lesson data](site/course.js). Run uses the current input. Check runs
  each case with fresh I/O under the same four-second limit. Switching
  lessons or languages keeps drafts in memory. A reload clears drafts.
  Only completed exercise IDs are saved in local storage when available.
- [Projects](http://127.0.0.1:8000/projects.html) offers search in both languages
  and filters for apps and games. [Start a project](http://127.0.0.1:8000/publish.html)
  includes ZIPs with GitHub Actions for a game, a desktop application
  and a microcontroller simulation. Plain ZIPs remain available.
  See the [submission guide](../community/SHOWCASE.md) for directory reviews.

- [Academy](http://127.0.0.1:8000/academy.html?lang=sl) groups 32 exercises,
  links to three challenge editors and offers four downloadable projects in
  two languages. [The instructor pack](../docs/education.md) separates
  student files from solutions. The [contest kit](../docs/challenges.md)
  includes offline scoring for a 60-minute team session.
- [Authors and collaboration](http://127.0.0.1:8000/people.html?lang=sl)
  groups reviewed projects and libraries by owner. Search in either language,
  filter tasks and open a GitHub issue draft. The [directory guide](../docs/community.md)
  explains ownership checks. The build rejects orphaned profiles and tasks.
- [Community](http://127.0.0.1:8000/community.html) displays the
  [reviewed library catalog](../docs/registry.md), portable [SDK](../docs/sdk.md)
  and [project snapshot](../docs/ecosystem.md). To update the snapshot, run
  `python -B community/metrics.py --refresh`, review the diff and rebuild.

To test the CLI paths separately after a Release build, run

~~~sh
python -B community/challenges.py --arcticc ArcticC/bin/Release/net10.0/ArcticC.dll
python -B Examples/sdk/verify.py --arcticc ArcticC/bin/Release/net10.0/ArcticC.dll
python -B -m unittest discover -s community -p 'test_*.py'
~~~

## How programs run

- The project in `runtime/` links the same C# sources and standard library
  as the CLI. The .NET linker removes unused code. Compiler and OS template
  resources stay out of the browser runtime. `Playground.cs` uses the real
  lexer for highlighting, then parses and interprets each run with fresh I/O.
- A dedicated worker runs the program locally. Closing the single-file editor loses edits.
  Download `main.arcticc` to keep them. Share encodes the program in the URL
  fragment. Anyone with the link can read the code. Input is omitted.
  Only the built-in starter runs on page load. Review shared code before running.
- Each run has four seconds. Stop and timeouts discard the entire worker.
  Each source file and the input are limited to 32,768 UTF-16 code units. The output
  budget is 65,536 units including standard error. These limits cannot
  guarantee a memory bound. Keep very large workloads in the CLI.
- Supported imports are `std:math`, `std:string`, `std:collections`, `std:io`,
  `std:test`, `std:json`, `std:csv`, `std:diff`, `std:game`, `std:ui`, `std:board`
  and internal regex helpers. The [SDK](../docs/sdk.md) supports game logic,
  text charts, button simulation and sketch generation in the playground.
  Run the visual form host and `std:web` servers with the CLI.
  Browser checks cover dynamic calls to the standard library too. Use the
  CLI for local files, network APIs, workers and external packages.

## Check and deploy

For browser tests use Node.js 22+ after building the site. Build the Release
CLI for the Chromium-to-CLI dry run. The test makes no live GitHub writes.

~~~sh
dotnet build ArcticC/ArcticC.csproj -c Release
python -B playground/tests/check_downloads.py
cd playground/tests
npm ci --ignore-scripts
npx playwright install chromium --only-shell
npm test
~~~

The tests serve a loopback-only project page at a subpath, run all six
examples, verify error locations and test recovery from a runaway loop.
They also open every documentation chapter, search for Slovenian keywords,
exercise the course solutions and check the download links. For the CLI
checks run `node playground/tests/course.mjs` from the repository root
after a Release build of the CLI.
Set `PLAYGROUND_SCREENSHOTS` to a local directory to save four viewport captures.

Serve only `playground/dist` on a static HTTPS host. Keep `_framework/` and
file names unchanged. Serve WebAssembly with `application/wasm` and JavaScript
with a JavaScript MIME type. Public CLI installs require a registry without
authentication redirects.

The [public Playground](https://zannx.github.io/ArcticC/) and
[community registry](https://zannx.github.io/ArcticC/registry/catalog.json) share one GitHub Pages deployment.
After merging into `master`, manually run **Linguist and playground checks**
on `master` with **deploy** enabled. Normal pushes and pull requests only test
the code. After deployment, run **Read JSON** in the Playground and check the registry with
`arcticc pkg search --community --registry https://zannx.github.io/ArcticC/registry/`.
