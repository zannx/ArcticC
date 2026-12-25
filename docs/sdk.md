# ArcticC application SDK

Build a maze, fly through an aurora, plot battery readings, serve a JSON API or
simulate a push button. Each example uses a reusable ArcticC module and runs on a computer.
[Play Frost Relay in your browser](https://arcticc-playground.clean-gecko-7746.chatgpt.site/frost-relay.html) without installing the SDK.
The CLI examples with a web interface listen on the local machine.

In this source tree, Frost Relay uses `Examples/sdk/orbit/assets.arcticc`
to load game resources and `simulation.arcticc` for gameplay. The weather
API keeps station readings and conversions in `Examples/sdk/api/stations.arcticc`.
Run `arcticc graph Examples/sdk/orbit` or `arcticc graph Examples/sdk/api`
to see which modules each entry point uses.

## Choose a CLI

- **With ArcticC 2.1** use the full Windows or Linux x64 package to compile
  the [weather API](#routed-applications-and-json-apis) or the
  [SQLite example](sqlite.md). You can also run the source with `arcticc run`.
- **With ArcticC 1.5.0** run the examples directly from the root of the
  extracted SDK, Windows or source archive. The CLI includes all six modules.
- **From this checkout** build with `dotnet build ArcticC/ArcticC.csproj -c Release`.
  Run commands below from the repository root, replacing `arcticc` with
  `dotnet ArcticC/bin/Release/net10.0/ArcticC.dll`. The build embeds
  `std:game`, `std:ui`, `std:web`, `std:board`, `std:page` and `std:sqlite`.
- **With older versions** the standalone SDK archive uses relative imports
  pointing at the supplied modules. Keep those paths intact. The persistent
  HTTP host and weather API require 1.4.0 or later. For SQLite, exports and
  the full verification suite, use the 1.5.0 CLI.

## Games

~~~sh
arcticc run Examples/sdk/game/main.arcticc
~~~

Find the star. Enter one of `w`, `a`, `s`, `d` for each step, `?` for a hint
or `q` to leave. The [maze](../Examples/sdk/game/main.arcticc) has a shortest
route of eight steps. Change the grid and the goal coordinate to design a level.

~~~arcticc
import "std:game" as game;
world = game.grid([[".", "#", "*"], [".", ".", "."]]);
player = [0, 0];
path = game.route(world, player, [2, 0]);
if (path != null) {
    for (key : path) {
        player = game.move(world, player, key);
    }
    print(game.render(world, player));
}
~~~

[Game API](../Lib/game.arcticc) uses rectangular, nonempty rows of strings.
The first row starts at `[0, 0]` and y increases downwards. Set the optional
second argument of `grid` to change the wall symbol from `#`.
`canEnter(world, x, y)` checks bounds and walls. `move` returns a new
coordinate pair for a valid step, or `null` for a blocked or unknown move.
`route` searches breadth first for a shortest list of steps. Expect an empty
list at the goal and `null` for invalid or disconnected endpoints.
`render(world, player, marker)` draws the player over the tiles, using `@`
by default.

## Real-time 2D games

[Play Frost Relay on the Playground](https://arcticc-playground.clean-gecko-7746.chatgpt.site/frost-relay.html). Select **Launch** to start.
Use A and D, the left and right arrows or the touch controls to steer.
Collect ten crystals and avoid the meteors. Press Space to pause or resume.
The browser runs the [ArcticC simulation](../Examples/sdk/orbit/simulation.arcticc)
in WebAssembly. Each tab has its own flight and needs no local server.

To host the game yourself with ArcticC 1.5.0, run this command from the SDK root.

~~~sh
arcticc run Examples/sdk/orbit/main.arcticc -- 8083
~~~

Open [the local game](http://127.0.0.1:8083/) in a single tab. The controls
are the same. Stop the local host with Ctrl+C. Each new flight resets the same course.

Run the command from the SDK root, or run `arcticc run main.arcticc` from
`Examples/sdk/orbit`. Keep the Frost Relay markers in index.html, player.js and sound.js.
The host checks these markers before serving anything to avoid accidentally
serving an unrelated page from the current folder.

The [simulation](../Examples/sdk/orbit/simulation.arcticc) runs in ArcticC.
The [browser client](../Examples/sdk/orbit/player.js) draws the scene and sends
elapsed time and button states over a local JSON connection. The host owns the
score and movement. All tabs share one flight. Change the initial velocity of
the falling objects in `scatter` to tune difficulty, or replace the drawing
function to change the artwork without editing the game rules.

~~~arcticc
import "std:game" as game;
world = game.scene(320, 180);
runner = game.spawn(world, "runner", 8, 24, 16, 16);
star = game.spawn(world, "star", 25, 24, 8, 8);
runner.vx = 100 * game.axis(false, true);
steps = game.ticks(world, 32);
for (i = 0; i < steps; i = i + 1) {
    game.advance(world, 0.016);
    game.contain(world, runner);
    if (game.overlaps(runner, star)) {
        game.despawn(world, star);
        break;
    }
}
print(len(world.sprites));
~~~

- `scene(width, height)` creates a world with a top-left origin and downward
  positive y. `spawn(world, kind, x, y, width, height, vx = 0, vy = 0)` returns
  the new mutable sprite. Speeds are pixels per second. `despawn(world, sprite)`
  removes by identity and returns whether the sprite was present.
- `axis(negative, positive)` combines two buttons into -1, 0 or 1.
  `ticks(world, elapsedMs, stepMs = 16)` accumulates time between frames,
  caps one contribution at 100 ms and returns the number of whole steps.
  Call `advance(world, stepMs / 1000)` once per step.
- `overlaps(a, b)` tests axis-aligned boxes. Touching edges alone do not count.
  Check after each step and use small enough steps for fast objects.
  `contain(world, sprite)` keeps a sprite that fits within the play area.
  `clamp(value, low, high)` limits any number to an inclusive interval.
- `accelerate(child, ax, ay, seconds)` changes velocity. Call it before
  `advance`, then use `bounce(world, child, restitution)` to contain a sprite,
  reflect its outward velocity and detect a wall hit. Restitution runs from
  0 (stop along that axis) to 1 (elastic). This is a fixed-step box model.
- `frameAt(frames, elapsedMs, frameMs, loop = true)` cycles through keyframes.
  Set loop to false to hold the last frame. Frost Relay animates the engine
  every 64 ms and uses gravity and half-speed rebounds for impact particles.
- `effect(startHz, endHz, durationMs, gain = 0.06)` describes a short sound.
  The example's sound.js turns cues into Web Audio effects after the
  user enables sound. The CLI itself produces data only. Frequencies range
  from 20 to 12,000 Hz, duration from 10 to 500 ms and gain from 0 to 0.2.
- `snapshot(world)` makes independent JSON-ready data with width, height
  and sprites in drawing order, each shaped as `[kind, x, y, width, height]`.

## Websites and persistent data

~~~sh
arcticc export html Examples/sdk/site/main.arcticc -o weather.html
arcticc run Examples/sdk/sqlite/main.arcticc -- weather.sqlite Bled 14
arcticc run Examples/sdk/sqlite/main.arcticc -- weather.sqlite Bled 16
arcticc export wasm Examples/sdk/wasm/measure.arcticc -o module.wasm
~~~

Open weather.html in a browser. The separate database example stores readings
with bound parameters. Starting with an empty file, the second run reports two
samples and a mean of 15. Use the hosted CLI with the system SQLite library.
See the [SQLite guide](sqlite.md) and [browser export guide](web-export.md).
The numerical module exposes energy and sumSquares to JavaScript.

## Graphical applications

Run `arcticc serve Examples/sdk/contact --port 8081` for the
[contact form](../Examples/sdk/contact/layout.arcticui). Fill in the three
fields, press **Preview**, then **Clear name**. The city and notes persist.
See [named fields in the designer](designer.md) for the event handlers.

~~~sh
arcticc serve Examples/sdk/desktop --port 8080
~~~

Open [the battery dashboard](http://127.0.0.1:8080/) and enter
`12, 38, 64, 82, 100`. **Plot readings** draws a sparkline and reports
the change in percentage points. **Latest charge** shows a ten-cell meter.
Stop the host with Ctrl+C. The [ArcticUI layout](../Examples/sdk/desktop/layout.arcticui)
binds both buttons to [ArcticC handlers](../Examples/sdk/desktop/main.arcticc).
Each handler takes the current input and returns display text.

~~~arcticc
import "std:ui" as ui;
values = ui.numbers("0, 50, 100", 0, 100);
if (values != null) {
    print(ui.sparkline(values, 0, 100));
    print(ui.progress(75, 100, 8));
}
~~~

[UI API](../Lib/ui.arcticc) produces text that works in a form or a terminal
with block characters. `numbers(input, low, high, limit)` accepts comma-separated
decimal numbers within inclusive bounds. One invalid or missing value rejects
the series with `null`. The default limit is 32. `sparkline(values, low, high)`
uses eight levels and requires `low < high`. `progress(value, total, width)`
uses whole filled cells, a positive total and a width of 1–80 (default 10).
Both chart functions clamp values to their display ranges.

## Local HTTP servers

~~~sh
arcticc run Examples/sdk/web/main.arcticc -- 8081 html
~~~

Open [the report](http://127.0.0.1:8081/) within 30 seconds. To try the
machine-readable version, restart with `8081 json` and reload. The
[example](../Examples/sdk/web/main.arcticc) logs the request method and exits.

~~~arcticc
import "std:web" as web;
status = dict();
status["ready"] = true;
request = web.serveJson(8081, status);
print(request.method);
~~~

[Web API](../Lib/web.arcticc) wraps `std:http.serveOnce`.
`serveJson(port, value, timeoutMs)` serializes a value.
`serveReport(port, title, fields, timeoutMs)` renders a dictionary as HTML.
Both return a request with `method` and `target`. They bind to
`127.0.0.1`, prepare the same response for every path and accept one
GET or HEAD. HEAD omits the body. The timeout defaults to 10,000 ms and
must be 1–60,000 ms. Timing out raises an error. For offline rendering,
`report(title, fields)` escapes the title, keys and values via
`escapeHtml`. Use that helper for HTML text only.

## Routed applications and JSON APIs

With the ArcticC 2.1 CLI on Windows or Linux x64, compile the
[weather API](../Examples/sdk/api/main.arcticc) into a local server.
The bundled compiler includes the routes and handlers in the executable.

~~~sh
arcticc compile Examples/sdk/api/main.arcticc -o weather-api
./weather-api 8082
~~~

On Windows, use `-o weather-api.exe` and start it with `.\weather-api.exe 8082`.
Routed servers need the bundled hosted compiler (`--backend self`). The
explicit `--backend gcc` option does not support them. You can also run the
same source directly, including with a CLI built without the hosted compiler.

~~~sh
arcticc run Examples/sdk/api/main.arcticc -- 8082
~~~

With one server running, write a station reading and fetch it in Fahrenheit
from another terminal.

~~~sh
curl -H 'Content-Type: application/json' -d '{"temperatureC":20}' http://127.0.0.1:8082/stations/Bled
curl 'http://127.0.0.1:8082/stations/Bled?unit=F'
~~~

Expect 68 °F. The [dashboard](http://127.0.0.1:8082/) lists the current
stations. Ctrl+C stops the process and discards the in-memory readings.

~~~arcticc
import "std:web" as web;
func Hello(request) {
    return web.plain("Hello " + request["params"]["name"]);
}
web.serve(8082, [web.route("GET", "/hello/:name", "Hello")]);
~~~

`serve(port, routes)` binds to IPv4 loopback and blocks. Declare each handler
as a top-level function with one argument before starting the host. A route
is a method, a case-sensitive path and the handler's name. Matching follows
declaration order, so put fixed paths before variable ones. A `:name` matches
one nonempty path segment. HEAD uses the GET handler and omits the body.
GET handlers should be read-only. Missing routes return 404, unsupported
methods return 405 and malformed JSON returns 400.

The request dictionary contains `method`, the raw `path` without the query,
decoded `params` and `query` dictionaries, and `body` (parsed JSON for POST,
otherwise null). Repeated query names are rejected. POST requires a content
length and `application/json` encoded as UTF-8. Use `web.kind(value)` to check
for `object`, `array`, `number`, `string`, `boolean` or `null` before using fields.
Other ArcticC values yield `other`.

Return `web.data(value)` for JSON, `web.plain(text)`, `web.html(page)` or
`web.problem(message)` for a JSON error. The optional second argument is
the HTTP status (200, 201, 400, 403, 404, 409 or 500). Defaults are 200
for success and 400 for problems. Use `web.script(source)` to serve a
trusted JavaScript file with status 200. Handler failures produce a generic
500 and log details locally. Handlers run serially against shared program state.
They cannot launch another persistent host or spawn, inspect or join
`std:async` workers. Join any required workers before starting the server.

This local development host has no authentication or TLS. It checks the Host
header and rejects mismatched browser origins. Local programs can still call
your handlers. Avoid sensitive data, long computations and untrusted code.
The host accepts up to eight connections at once. Each request can have
16 KiB of headers, a 2,048-byte target (path and query) and a 16 KiB body.
Responses are limited to 4 MiB. Each accepted connection has a 15-second
cooperative deadline, including time waiting for a handler. Loops, sleep
and standard network timeouts observe this deadline. Blocking operations
without cancellation support can delay other requests and server shutdown.

## Arduino Uno

~~~sh
arcticc run Examples/sdk/microcontroller/main.arcticc
~~~

The [button demo](../Examples/sdk/microcontroller/main.arcticc) simulates
a bouncing contact and toggles an LED on each stable press. Expect
`52 ms  ON` and `185 ms  OFF`. Change `debounceMs` or the time series
to explore false triggers.

~~~arcticc
import "std:board" as board;
button = board.button(25);
board.sample(button, 10, true);
if (board.sample(button, 35, true) == 1) {
    print("Pressed");
}
~~~

[Board API](../Lib/board.arcticc) uses an initially released
`button(debounceMs)` with a default interval of 25 ms (whole values 1–60,000).
Call `sample(button, now, pressed)` in chronological order with a logical
Boolean. It returns 1 for a stable press, −1 for a stable release and 0
otherwise. `elapsed(now, since)` handles unsigned 32-bit millisecond ticks
that cross zero, assuming elapsed time is less than one counter cycle.

`toggleSketch(pin, debounceMs)` produces Arduino C++ for a pull-up button
on Uno digital pins 2–12. The demo uses pin 2, reads LOW as pressed and
toggles `LED_BUILTIN`. To compile without uploading, use a fresh directory
and an Arduino CLI with the AVR platform installed. Use a POSIX shell or
PowerShell 7.

~~~sh
mkdir Toggle
arcticc run Examples/sdk/microcontroller/main.arcticc -- sketch > Toggle/Toggle.ino
arduino-cli compile --fqbn arduino:avr:uno Toggle
~~~

ArcticC runs on the host. A physical Uno and a button between pin 2 and
ground are needed to verify the electrical input and LED behavior.

## Verify the SDK

~~~sh
arcticc test Examples/sdk/tests
python -B Examples/sdk/verify.py --arcticc arcticc
~~~

The [verifier](../Examples/sdk/verify.py) accepts a CLI executable or DLL.
It checks names and imports, runs [module tests](../Examples/sdk/tests),
plays the maze with a hint, exercises both form handlers in a live local
host, checks JSON, HTML, GET, HEAD and POST over loopback, exercises route
errors and game input, and checks the simulated
trace and generated sketch. It uses Python 3's standard library. The
Arduino compile step above is separate. No test uploads firmware.
The verifier also checks SQLite persistence and HTML. Node.js enables
execution checks for WebAssembly. Supply `--runtime playground/dist/browser-kit.zip`
to verify a portable app ZIP if the kit cannot be found automatically.
