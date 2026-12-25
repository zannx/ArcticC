# Your first ArcticC program

Measure the change in temperature between two readings. Open the example
in the playground, press **Run**, then change the second reading to `5`.
The original program prints `7`. The new one should print `9`.

~~~arcticc
local morning = -4;
local afternoon = 3;
print(afternoon - morning);
~~~

## Use Slovenian keywords

Start the file with `#jezik sl` to enable Slovenian spelling. The editor,
interpreter and debugger use the same source file.

~~~arcticc
#jezik sl
jutro = -4;
popoldne = 3;
izpiši(popoldne - jutro);
~~~

## Learn with a weather station

[Start in English](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=signal&lang=en) or
[začni v slovenščini](https://arcticc-playground.clean-gecko-7746.chatgpt.site/?lesson=signal&lang=sl).
Use **Run** to experiment with your own input. **Check** tests your
program against the lesson's examples. If the result differs, compare the
first failed case with the expected output. Open **Hint** for a clue.

The first module of the [course](course.md) ends with a frost report. Continue with a trail planner, a rover and a sensor network. The interpreter runs
in your browser. Completion is stored locally for each language. Download
a copy of your code before closing the page.

## Move to VS Code

Install [ArcticC for VS Code](https://marketplace.visualstudio.com/items?itemName=arcticc.arcticc-language)
and open a trusted folder. Save one example as `weather.arcticc`. With
.NET 10 installed, set a breakpoint on the print statement with **F9**,
start the debugger with **F5**, then inspect the two readings in Variables.

The [released CLI](https://github.com/zannx/ArcticC/releases/tag/v1.3.0)
can also check and run that file from the terminal.

~~~sh
arcticc check --strict weather.arcticc
arcticc run weather.arcticc
~~~

## Start a project

[Install ArcticC 1.3.0](https://github.com/zannx/ArcticC/releases/tag/v1.3.0) and choose a directory that does not exist yet.

~~~sh
arcticc new game ice
arcticc test ice/tests
arcticc run ice/main.arcticc
~~~

See [project templates](templates.md) for a graphical temperature converter
and a programmable LED. With CLI 1.0.1 you can also use the example source
files directly.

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
