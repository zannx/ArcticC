# Your first ArcticC program

[Open the temperature example in the Playground](https://zannx.github.io/ArcticC/?example=temperature-change).
It runs in your browser without installing anything. The morning temperature
is -4 °C and the afternoon temperature is 3 °C. The program prints `7`,
the increase in degrees.

~~~arcticc
local morning = -4;
local afternoon = 3;
print(afternoon - morning);
~~~

Change `local afternoon = 3;` to `local afternoon = 5;` and press **Run**.
The output should change to `9`. To start again, reopen the link above.

## Use Slovenian keywords

Replace the editor contents with this Slovenian version and press **Run**.
It prints `7` too. Keep `#jezik sl` on the first line.

~~~arcticc
#jezik sl
lokalno jutro = -4;
lokalno popoldne = 3;
izpiši(popoldne - jutro);
~~~

## Learn with a weather station

[Start in English](https://zannx.github.io/ArcticC/?lesson=signal&lang=en) or
[začni v slovenščini](https://zannx.github.io/ArcticC/?lesson=signal&lang=sl).
In the first lesson, replace the `?` inside the quotes with `OK`. Press
**Check** (**Preveri**) to test the program against the lesson's examples.
**Run** (**Zaženi**) lets you try your own input. If a test fails,
compare your output with the expected result or open **Hint** (**Namig**).

The first module of the [course](course.md) ends with a frost report. Continue with a trail planner, a rover and a sensor network. The interpreter runs
in your browser. Completion is stored locally for each language. Download
a copy of your code before closing the page.

## Move to VS Code

Install [ArcticC for VS Code](https://marketplace.visualstudio.com/items?itemName=arcticc.arcticc-language)
and open a trusted folder. Save one example as `weather.arcticc`. With
.NET 10 installed, set a breakpoint on the print statement with **F9**,
start the debugger with **F5**, then inspect the two readings in Variables.

## Run from the terminal

[Install the ArcticC CLI](distribution.md) from the
[latest release](https://github.com/zannx/ArcticC/releases/latest).
Save either temperature example as `weather.arcticc`. Open a terminal
in that folder and check that `arcticc` is on your PATH.

~~~sh
arcticc --version
arcticc check --strict weather.arcticc
arcticc run weather.arcticc
~~~

## Start a project

With the CLI installed, start in a folder that does not yet contain a
directory named `ice`. The first command creates it.

~~~sh
arcticc new game ice
arcticc test ice/tests
arcticc run ice/main.arcticc
~~~

See [project templates](templates.md) for a graphical temperature converter
and a programmable LED.

## Add a library

Install the bundled `series` library into a new
project without contacting a server.

~~~sh
arcticc install series --bundled --project readings
~~~

Save these two lines as `readings/main.arcticc`.

~~~arcticc
import "dep:series" as series;
print(series.summarize([-1, 3, 7]).mean);
~~~

Run `arcticc run readings/main.arcticc` to see
`3`. Keep the manifest and lock file with your source. The
[package guide](packages.md) explains how to restore a project or publish
your own library.
