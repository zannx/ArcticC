# ArcticC 1.3.0

[Download ArcticC 1.3.0](https://github.com/zannx/ArcticC/releases/tag/v1.3.0)
or try the [Playground](https://arcticc-playground.clean-gecko-7746.chatgpt.site/).
The CLI and Windows IDE are now at 1.3.0. The teaching projects and starter
tests still run with CLI 1.2.0. The GitHub commands require the 1.3 CLI.

## Build and share

- Add `--github` to [arcticc new](templates.md) for a game, desktop app or
  microcontroller simulator with strict checks and tests. The project ZIPs
  include the same workflow. The new `--template` option on `arcticc github`
  can create a reusable GitHub template under the author's account.
- [Publish one program](github.md) from the editor with a temporary local
  pairing code or from a file. The CLI shows the files and destination.
  The default is private. GitHub CLI handles authentication. Use
  `--dry-run` for a rehearsal without contacting GitHub.
- Search the [app and game catalogue](../community/SHOWCASE.md) in English
  or Slovenian. Try the maze and button simulator in the browser. The nine
  examples are labelled separately from reviewed outside submissions.

## Teach and compete

- [Classroom materials](education.md) cover a 45-minute school lesson, a
  90-minute university lab and a 60-minute solar relay project. Each has
  English and Slovenian handouts and separate instructor solutions.
- The [contest kit](challenges.md#team-contest) supplies three tasks and a
  reproducible round of 12 cases. Pairs run their own code. Organizers
  score anonymous answer files offline without executing submitted code.

## Track independent usage

[Weekly observations](ecosystem.md) compare reviewed repositories with
the saved inventory and search separately for public usage outside the
maintainer account. Results include missing-data flags. A maintainer
reviews candidates before adding them to the directory. No metric implies
automatic acceptance by GitHub Linguist.

## GitHub setup

For live uploads, install [GitHub CLI](https://cli.github.com/) and run
`gh auth login --hostname github.com`. Confirm the account, visibility and
files in your terminal. Use the file download option if your browser
blocks local pairing. The CLI creates new repositories only.

## Windows x64

Verify the downloaded ZIP against `SHA256SUMS`. Extract
`ArcticC-1.3.0-win-x64.zip` into a fresh folder and install the .NET 10
Desktop Runtime for x64. Open `ArcticC.Ide.exe` or run these PowerShell
commands from the folder containing the executables.

~~~powershell
.\ArcticC.exe --version
.\ArcticC.exe run Examples/sdk/game/main.arcticc
~~~

## CLI installation and updates

With the .NET 10 SDK, download `ArcticC.1.3.0.nupkg` into an empty folder.
Verify its SHA-256 digest and run the following there.

~~~sh
dotnet tool install --global ArcticC --version 1.3.0 --source .
arcticc --version
~~~

For an existing global tool, use
`dotnet tool update --global ArcticC --version 1.3.0 --source .`.
Expect `ArcticC 1.3.0`. The [VS Code extension](lsp.md) remains at 1.4.0.
Its **ArcticC: Install or Update CLI** command manages a separate installation.

## Verify the SDK

From the source archive or Windows folder with Python 3.10+ and the global CLI installed, run

~~~sh
python -B Examples/sdk/verify.py --arcticc arcticc
~~~

This runs the module tests, maze, dashboard, HTTP and simulated board examples.
The web example serves a single request on loopback. Check the [compatibility
guide](compatibility.md) before targeting a native or freestanding platform.
