# ArcticC starter projects

Use `arcticc new --list` to see the starters bundled with the CLI.
Choose a fresh project directory inside an existing folder. The command
leaves existing files and folders untouched. Each project includes its
source, tests, instructions, manifest and a copy of the MIT license for the
starter code. Keep the notice when sharing a project based on that code.

With a source checkout, use the .NET 10 SDK and replace `arcticc` in the
examples with `dotnet run --project ArcticC --` from the repository root.
The templates work offline once the CLI is built.

In the ArcticC 1.2 Windows IDE, choose **Ustvari projekt**.
Select **Igra** for the game, **Namizna aplikacija** for the converter or
**Mikrokrmilnik** for the LED simulator. These options use the same files
as the CLI and the project downloads on the documentation site.

## Split a project into modules

With CLI 1.6 run `arcticc new modular Trip` or choose **Modularni projekt**
in the Windows IDE. Run `arcticc run Trip` and `arcticc test Trip` from
the parent directory. Try the [project walkthrough](release-1.6.md) to
explore the import graph and edit the modules.

## Prepare a GitHub project

ArcticC CLI 1.3 accepts `--github` after the destination. The same starter
projects are available as ZIP files on [Start a project](https://arcticc-playground.clean-gecko-7746.chatgpt.site/publish.html).

~~~sh
arcticc new game IceRun --github
arcticc new desktop Converter --github
arcticc new microcontroller Pulse --github
arcticc new modular Trip --github
~~~

Each adds `.github/workflows/arcticc.yml` to the new directory. On pushes
and pull requests the workflow verifies the SHA-256 digest of the pinned
ArcticC 1.2.0 release, checks the program in strict mode and runs its tests.
Local creation works offline. To create a fresh reusable repository directly
from the built-in starter, follow [Publish to GitHub](github.md).

## Play Ice Run

~~~sh
arcticc new game IceRun
arcticc run IceRun/main.arcticc
arcticc test IceRun
~~~

Type a direction (`w`, `a`, `s` or `d`) and press Enter. Each move slides
across the ice until a rock or the edge stops you. Try to stop on the
beacon in five moves. Enter `r` to reset or `q` to quit.

Open [the board](../Examples/starters/game/logic.arcticc). Change a rock
and update [the winning route](../Examples/starters/game/tests/logic.test.arcticc).
Run the tests again to prove your level has a solution.

## Build a visual temperature converter

~~~sh
arcticc new desktop Thermometer
arcticc test Thermometer
arcticc serve Thermometer
~~~

Open the local address the server prints. Enter `21.5` and choose
**Celsius to Fahrenheit**. Expect `70.7 °F`. Stop with Ctrl+C.
Use `--port 8081` if port 8080 is busy.

The desktop starter uses ArcticC's visual project format. The local
host displays the window in a browser. Open `Thermometer/arcticc.json`
in the ArcticC IDE to edit the [layout](../Examples/starters/desktop/layout.arcticui)
visually. Each button's `Click` attribute names a function in
[`main.arcticc`](../Examples/starters/desktop/main.arcticc).
Each handler takes one string and returns feedback for the window.
The [conversion logic](../Examples/starters/desktop/logic.arcticc)
can be tested without starting the server.

## Simulate a light pattern and generate an Arduino sketch

~~~sh
arcticc new microcontroller Light
arcticc test Light
arcticc run Light/main.arcticc
arcticc run Light/main.arcticc -- sketch
~~~

The simulation prints the time of each LED transition and the period of
the pattern. Start by changing the first value in
[`timings`](../Examples/starters/microcontroller/main.arcticc) from 150
to 250 and check that the cycle grows from 1000 ms to 1100 ms.

The last command prints an Arduino sketch from the same timings.
ArcticC runs on your development computer. Use the
[board instructions](../Examples/starters/microcontroller/README.md)
to compile the generated C++ for an Arduino Uno. These commands do not
upload firmware. The [Arduino Blink example](https://docs.arduino.cc/built-in-examples/basics/Blink/)
explains how the built-in LED works.

## Check and share your changes

Run `arcticc check --strict IceRun/main.arcticc` for static checks, or
`arcticc test` from inside any starter to run its test files. Open
`main.arcticc` in [VS Code](../editors/vscode/README.md#debug-a-program)
and use **F9** and **F5** to step through a game or the LED simulator.
For a visual project, debug `tests/logic.test.arcticc` to exercise the
conversion functions without the browser.

Once you have created a project of your own, explain what it solves and
how to run it. See [sharing a project](../community/README.md).
