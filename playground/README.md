# ArcticC Playground

Run ArcticC 1.0 examples in the [public playground](https://arcticc-playground.clean-gecko-7746.chatgpt.site/) with a WebAssembly build of the
interpreter. Try **Slovenščina** for Slovenian keywords or **Standard input**
to supply a city in the Input tab. Change the example and press **Run**
or **Ctrl / ⌘ + Enter**. Click a source diagnostic to select its location.

## Run locally

Use the .NET 10 SDK and Python 3.10+ from the root of a checkout or an
extracted `source.zip`. The first build restores the .NET runtime from NuGet.

~~~sh
python playground/build.py
python -m http.server 8000 --bind 127.0.0.1 --directory playground/dist
~~~

Open [the playground](http://127.0.0.1:8000/). Use HTTP or HTTPS so the
browser can load the module worker. The build tests the community packages,
stages the registry at `registry/` and includes two downloads.
`source.zip` contains the build inputs, licenses and .NET notices.
`community.zip` contains the community subtree to use with a checkout or
an installed CLI. Pass `--output PATH` for another destination. The builder
refuses to overwrite a modified output directory.

## How programs run

- The project in `runtime/` links the same C# sources and standard library
  as the CLI. The .NET linker removes unused code. Compiler and OS template
  resources stay out of the browser runtime. `Playground.cs` uses the real
  lexer for highlighting, then parses and interprets each run with fresh I/O.
- A dedicated worker runs the program locally. Closing the page loses edits.
  Download `main.arcticc` to keep them. Share encodes the program in the URL
  fragment. Anyone with the link can read the code. Input is omitted.
  Only the built-in starter runs on page load. Review shared code before running.
- Each run has four seconds. Stop and timeouts discard the entire worker.
  Code and input are each limited to 32,768 UTF-16 code units. The output
  budget is 65,536 units including standard error. These limits cannot
  guarantee a memory bound. Keep very large workloads in the CLI.
- Supported imports are `std:math`, `std:string`, `std:collections`, `std:io`,
  `std:test`, `std:json`, `std:csv`, `std:diff` and internal regex helpers.
  Browser checks cover dynamic calls to the standard library too. Use the
  CLI for local files, network APIs, workers and external packages.

## Check and deploy

For browser tests use Node.js 22+ after building the site.

~~~sh
cd playground/tests
npm ci --ignore-scripts
npx playwright install chromium --only-shell
npm test
~~~

The tests serve a loopback-only project page at a subpath, run all six
examples, verify error locations and test recovery from a runaway loop.
Set `PLAYGROUND_SCREENSHOTS` to a local directory to save four viewport captures.

Serve only `playground/dist` on a static HTTPS host. Keep `_framework/` and
file names unchanged. Serve WebAssembly with `application/wasm` and JavaScript
with a JavaScript MIME type. Public CLI installs require a registry without
authentication redirects.

For GitHub Pages, first review the repository's existing site and confirm
that replacing it is intended. After merging into `master`, select GitHub
Actions as the Pages source. Manually run **Linguist and playground checks**
on `master` with **deploy** enabled. Normal pushes and pull requests only test
the code. After deployment, open the Pages URL, run **Read JSON** and test
`arcticc pkg search --registry <site-url>/registry/` against the public URL.
