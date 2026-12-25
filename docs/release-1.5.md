# ArcticC 1.5.0

[Download ArcticC 1.5.0](https://github.com/zannx/ArcticC/releases/tag/v1.5.0)
or try the [Playground](https://arcticc-playground.clean-gecko-7746.chatgpt.site/) in your browser.
Verify downloads against `SHA256SUMS`.

## Install

On Windows x64, extract `ArcticC-1.5.0-win-x64.zip` to a new folder.
Install the .NET 10 Desktop Runtime for x64. Launch `ArcticC.Ide.exe` or
run `.\ArcticC.exe --version` in PowerShell. The Windows archive includes
the browser kit, example projects, documentation and source.

For the .NET CLI, download `ArcticC.1.5.0.nupkg` into an empty folder.
Run one command in that folder with the .NET 10 SDK.

~~~sh
dotnet tool install --global ArcticC --version 1.5.0 --source .
dotnet tool update --global ArcticC --version 1.5.0 --source .
~~~

Use the first command for a new installation and the second for an upgrade.
Run `arcticc --version` and expect `ArcticC 1.5.0`.
Use the matching `browser-kit.zip` with `export browser --runtime`.
The VS Code extension remains at 1.4.0 and manages its CLI separately.

## Build from source

From the repository root with .NET 10, Python 3.10+ and Node.js available,
build the compiler and start the static site.

~~~sh
dotnet build ArcticC/ArcticC.csproj -c Release
python -B playground/build.py
python -m http.server 8000 --bind 127.0.0.1 --directory playground/dist
~~~

Open [the local Playground](http://127.0.0.1:8000/?lang=sl).
In a second terminal replace `arcticc` below with
`dotnet ArcticC/bin/Release/net10.0/ArcticC.dll` if using the local build.
Choose empty output paths for exports.

## Seven things to try

1. **2D games** — Launch [Frost Relay](https://arcticc-playground.clean-gecko-7746.chatgpt.site/frost-relay.html)
   and switch sound on. Collect a crystal and watch the particles rebound.
   [The simulation](../Examples/sdk/orbit/simulation.arcticc) uses keyframes,
   acceleration, wall collisions and sound cues. Playback requires a Web Audio
   host. Collision handling is limited to axis-aligned boxes and arena walls.
2. **Websites** — In the editor, choose **Export app → Open website example**.
   Run it and preview the page. For a permanent HTML file, use
   `arcticc export html Examples/sdk/site/main.arcticc -o weather.html`.
   [The page library](web-export.md) generates static HTML and CSS.
   The preview disables navigation, scripts and external resources.
3. **Visual forms** — On Windows run
   `dotnet run --project ArcticC.Ide -c Release`. Open the
   [contact form](../Examples/sdk/contact/layout.arcticui) and edit its
   [named fields](designer.md).
   A handler receives the primary value plus a dictionary. Duplicating
   controls assigns unique keys. Update handler lookups when renaming fields.
   These named fields currently target hosted forms.
4. **SQLite** — Run
   `arcticc run Examples/sdk/sqlite/main.arcticc -- weather.sqlite` twice.
   The sample count increments after reopening the file. See
   [bound values and transactions](sqlite.md). This requires system SQLite
   and the hosted CLI. macOS still needs a device test.
5. **Packages** — [Create a local registry and station project](registry.md#install-from-a-local-build).
   Compare available versions with `arcticc pkg outdated --project station --registry artifacts/library-preview --json`.
   Use `arcticc pkg upgrade --project station --registry artifacts/library-preview --dry-run` to
   preview sensor-units 1.0.0 → 1.1.0. Exact pins and the lock file stay
   unchanged during a preview. The [catalog](https://arcticc-playground.clean-gecko-7746.chatgpt.site/community.html)
   supports version selection and dependency navigation.
6. **WebAssembly** — Compile
   `arcticc export wasm Examples/sdk/wasm/measure.arcticc -o module.wasm`.
   Call `sumSquares(5)` from JavaScript and expect 55. For console or page
   programs choose **Download app · ZIP**. See [the two formats](web-export.md)
   for the numeric subset, browser limits, deployment and source files.
7. **Relay Cup and gallery** — Open [round 150](https://arcticc-playground.clean-gecko-7746.chatgpt.site/cup.html).
   Each of three tasks has four cases. Save answers locally or prepare a
   GitHub issue. Reviewers rescore the answers without executing submissions.
   The [standings](relay-cup.md) and gallery change after reviewed data is
   merged and the site rebuilt. No entries are generated to fill empty lists.

## Verify

~~~sh
dotnet test ArcticC.Tests/ArcticC.Tests.csproj -c Release
python -B Examples/sdk/verify.py --arcticc ArcticC/bin/Release/net10.0/ArcticC.dll --runtime playground/dist/browser-kit.zip
python -B -m unittest discover -s community -p "test_*.py"
python -B playground/tests/check_downloads.py
cd playground/tests
npm ci --ignore-scripts
npx playwright install chromium --only-shell
npm test
~~~

The browser tests instantiate the downloaded numeric binary, open the
exported application on another origin, run both languages of the contest
and exercise Frost Relay with the network offline after loading.
