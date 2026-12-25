# ArcticC application SDK

Build a maze, plot battery readings, serve a weather report or simulate a push
button. Each example uses a reusable ArcticC module and runs on a computer.
The browser examples listen on the local machine. They need no external API,
package downloads or cloud account.

## Choose a CLI

- **With [ArcticC 1.2.0](https://github.com/zannx/ArcticC/releases/tag/v1.2.0)** run the examples directly from the extracted Windows or source archive. The CLI includes all four modules.
- **From this checkout** build with `dotnet build ArcticC/ArcticC.csproj -c Release`.
  Run commands below from the repository root, replacing `arcticc` with
  `dotnet ArcticC/bin/Release/net10.0/ArcticC.dll`. The build embeds
  `std:game`, `std:ui`, `std:web` and `std:board`.
- **With ArcticC 1.1.0** use the standalone SDK archive. Extract the entire
  archive and run from its root. The examples there use relative imports
  pointing at the supplied modules. Keep those paths intact. Version 1.1.0
  predates the four new `std:` imports in this guide.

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

## Graphical applications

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
`escapeHtml`. Use that helper for HTML text only. Production hosting,
request routing and authentication are outside this module's scope.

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
host, checks JSON, HTML and HEAD over loopback, and checks the simulated
trace and generated sketch. It uses Python 3's standard library. The
Arduino compile step above is separate. No test uploads firmware.
