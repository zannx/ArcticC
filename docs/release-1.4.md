# ArcticC 1.4.0

[Download the release](https://github.com/zannx/ArcticC/releases/tag/v1.4.0)
and verify the files against `SHA256SUMS`. The VS Code extension is unchanged
at 1.4.0 and has its own version cycle.

## Install on Windows x64

Extract `ArcticC-1.4.0-win-x64.zip` into a fresh folder. Install the .NET 10
Desktop Runtime for x64. Start `ArcticC.Ide.exe` or open PowerShell in the
folder containing the executables. To play Frost Relay, run

~~~powershell
.\ArcticC.exe --version
.\ArcticC.exe run Examples/sdk/orbit/main.arcticc -- 8083
~~~

Open [Frost Relay](http://127.0.0.1:8083/) on the same computer. Use the
arrow keys or A and D to steer and Space to pause. Stop the server with Ctrl+C.

## Install or update the CLI

With the .NET 10 SDK, download `ArcticC.1.4.0.nupkg` into an empty folder.
In that folder, install the CLI with the following command.

~~~sh
dotnet tool install --global ArcticC --version 1.4.0 --source .
~~~

For an existing global tool, use
`dotnet tool update --global ArcticC --version 1.4.0 --source .`.
Expect `arcticc --version` to print `ArcticC 1.4.0`.
The [VS Code extension](lsp.md) manages its own CLI installation.

## Try it locally

Build with .NET 10 from the repository root. On Windows, build the IDE as
well. In the examples below, replace `arcticc` with
`dotnet ArcticC/bin/Release/net10.0/ArcticC.dll` when using a source build.
Keep the working directory at the root of the checkout or Windows archive
when running the examples.

~~~sh
dotnet build ArcticC/ArcticC.csproj -c Release
dotnet ArcticC/bin/Release/net10.0/ArcticC.dll --version
~~~

~~~powershell
dotnet build ArcticC.Ide/ArcticC.Ide.csproj -c Release
.\ArcticC.Ide\bin\Release\net10.0-windows\ArcticC.Ide.exe
~~~

## 1. Discover, install and submit libraries

~~~sh
arcticc pkg search temperature --community
arcticc pkg info sensor-units@1.0.0 --community
arcticc install sensor-units@1.0.0 --community --project station
arcticc install --locked --community --project station
~~~

Use a new project directory. Verify the digest from an independent source
and use [SHA-256 pinning](packages.md) for a first install. For your own
library, run `arcticc pkg submit --help` and follow the
[registry walkthrough](registry.md#submit-a-library). The CLI can prepare and
check a local submission. Publication requires a reviewed pull request and
a site build.

## 2. Play Frost Relay

~~~sh
arcticc run Examples/sdk/orbit/main.arcticc -- 8083
~~~

Open [the game](http://127.0.0.1:8083/) while the interpreter is running.
The [game guide](sdk.md#real-time-2d-games) explains the fixed simulation
step, velocity, collision detection, controls and browser rendering. Keep
the HTML and JavaScript files beside the game. Stop with Ctrl+C.

## 3. Serve a weather API

~~~sh
arcticc run Examples/sdk/api/main.arcticc -- 8082
~~~

In another terminal, try a reading and query it in Fahrenheit.
These commands use a POSIX shell.

~~~sh
curl -H 'Content-Type: application/json' -d '{"temperatureC":20}' http://127.0.0.1:8082/stations/Bled
curl 'http://127.0.0.1:8082/stations/Bled?unit=F'
~~~

The [router](sdk.md#routed-applications-and-json-apis) and game host run on
the local interpreter at `127.0.0.1`. The browser Playground and native
compiler cannot host these servers. The example keeps readings in memory.
The request deadline is cooperative. Run trusted code only.

## 4. Design desktop applications

Create a converter with `arcticc new desktop Thermometer`. Open the project
in the Windows IDE, then Ctrl+click two sibling controls. Group them, align,
reorder or duplicate them and undo the edit. The
[Designer walkthrough](designer.md) covers responsive layout constraints,
saving and launching the form.

## 5. Find projects and collaborators

Visit [Authors](https://arcticc-playground.clean-gecko-7746.chatgpt.site/people.html?lang=en)
or [Avtorji](https://arcticc-playground.clean-gecko-7746.chatgpt.site/people.html?lang=sl)
in the Playground.
The [directory](community.md) groups approved projects and library releases
by GitHub owner. Filter tasks, browse the code and open a draft for
discussion. You decide whether to submit it on GitHub. No separate ArcticC
account is needed.

## 6. Check GitHub Linguist recognition

The [integration kit](../linguist/README.md) includes six runnable MIT
samples in two languages, a public grammar and an upstream test runner.
The runner can create a local patch for review. Recognition on GitHub
requires independent public usage and acceptance by the Linguist project.

## Regression checks

Run these commands from a checkout after building the CLI. They use local
fixtures and loopback HTTP. See the [Playground tests](../playground/README.md#check-and-deploy)
for Chromium setup and the [Linguist guide](../linguist/README.md) for the
separate upstream test run.

~~~sh
dotnet test ArcticC.sln -c Release
python -B -m unittest discover -s community -p "test_*.py"
python -B -m unittest discover -s linguist -p "test_*.py"
python -B linguist/stage.py --compiler ArcticC/bin/Release/net10.0/ArcticC.dll
python -B Examples/sdk/verify.py --arcticc ArcticC/bin/Release/net10.0/ArcticC.dll
~~~
