# Websites and WebAssembly

Use ArcticC 1.5.0 or a local build of this branch. Existing output files are
preserved. Choose a new filename for each export.

## Make a static website

In the Playground, select **Export app → Open website example**. Press
**Run** and then **Preview page** to inspect the rendered output.

```arcticc
import "std:page" as page;
print(page.render("Trail report", [
    page.heading("First checkpoint"),
    page.card("Altitude", "1,040 m"),
    page.paragraph("Wind < 10 km/h"),
    page.table(["Hour", "Temperature"], [["08", 4], ["09", 6]])
], "en"));
```

```sh
arcticc export html Examples/sdk/site/main.arcticc -o index.html
```

Open the file directly. This command **runs the source** with the same access
as a normal local program, so only use trusted scripts. Output must begin with
`<!doctype html>`. The helper functions escape their text arguments. Pass a list of page sections to `page.render`. Use the link helper for HTTPS destinations. The example
calculates the average and minimum before rendering a responsive report.
For a live HTTP service use the [web SDK](sdk.md).

## Compile a numeric module

```sh
arcticc export wasm Examples/sdk/wasm/measure.arcticc -o module.wasm
```

```js
const bytes = await (await fetch("./module.wasm")).arrayBuffer();
const { instance } = await WebAssembly.instantiate(bytes);
console.log(instance.exports.energy(3, 10)); // 150
console.log(instance.exports.sumSquares(5)); // 55
```

This produces an independent WebAssembly binary with no imports. Declare
functions at the top level and mark the public ones with `export func`.
Arguments and the one return value are numbers. Required positional
parameters, local variables, numeric calls, +, -, *, /, comparisons as
conditions, if/else, while and for loops are supported. End each function
with a return statement. No strings, arrays, default arguments, imports or
console I/O. Numbers use WebAssembly f64, including its rounding, infinities
and NaN. Decimal results can differ from the interpreter. Only call trusted
modules on the main thread. A loop can run forever.

## Package an interactive app

In the [Playground](https://arcticc-playground.clean-gecko-7746.chatgpt.site/)
choose **Export app** to download a ZIP containing the editor source and the
browser runtime. The input field stays private. The alternative **WASM**
button compiles the numeric subset above. Both run locally in a worker.

For the CLI, download the matching
[browser kit](https://arcticc-playground.clean-gecko-7746.chatgpt.site/browser-kit.zip)
or build it with `python -B playground/build.py`. Use only trusted kits.
They contain the JavaScript your visitors will run. Run these commands from the repository root.

```sh
arcticc export browser Examples/sdk/site/main.arcticc -o app.zip --runtime playground/dist/browser-kit.zip
python -m zipfile -e app.zip app
python -m http.server 8000 --bind 127.0.0.1 --directory app
```

Open http://127.0.0.1:8000/ and press Run. Or deploy the extracted folder to
a static web host serving JavaScript and WebAssembly. Preserve filenames,
including the _framework directory. Opening the ZIP or index over file://
cannot load the worker. The CLI also looks for browser-kit.zip beside the
tool and in playground/dist when --runtime is omitted.

One script up to 32,768 characters can use the Playground's browser modules,
including std:page, std:json and std:game. Local modules, native libraries,
SQLite, sockets, desktop projects and server APIs are unavailable. Export
checks parsing and imports without running the script. Run it in the target
browser to check its behavior. This package runs the interpreter compiled to
WebAssembly and exposes your source in main.arcticc. Never include secrets.
HTML output is shown in a restricted static preview. Download the HTML
separately with the CLI for a standalone site. Keep source.zip and notices
with the runtime when redistributing it.
