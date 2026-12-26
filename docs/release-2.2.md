# ArcticC 2.2.1

[Download ArcticC 2.2.1](https://github.com/zannx/ArcticC/releases/tag/v2.2.1) for the [GitHub Pages Playground](https://zannx.github.io/ArcticC/). The CLI now searches and installs community libraries from GitHub Pages without a separate registry address.

~~~sh
arcticc pkg search meritve --community
arcticc pkg info sensor-units@1.0.0 --community
~~~

An explicit `--registry` still selects a mirror. Offline libraries remain available with `--bundled`. See the [registry guide](registry.md) for installation and locked dependencies.

To transfer a browser program to the CLI, follow the [pairing instructions](github.md). Browser exports work with both 2.2.0 and 2.2.1 kits.

## ArcticC 2.2.0

[Download ArcticC 2.2.0](https://github.com/zannx/ArcticC/releases/tag/v2.2.0) to build desktop applications, publish projects from the Windows IDE or teach ArcticC offline. Explore the [developer handbook](https://zannx.github.io/ArcticC/handbook/index.html).

## Create a desktop application

From a source checkout or full archive, use the 2.2 CLI to open the task list on Windows.

~~~sh
arcticc desktop Examples/desktop-tasks
~~~

[Desktop controls](desktop.md) covers the standard library, event handlers and automated event replay. Run desktop applications from trusted sources. The headless mode lets you check their behavior on Linux as well.

## Share your work

Use the IDE command palette or the project menu to preview a [GitHub publication](github.md). Review every selected file, the account and the visibility. The default is private. Add the [arcticc topic](https://github.com/topics/arcticc) to a public project if you want others to find it.

The [independent directory](https://zannx.github.io/ArcticC/projects.html?independent=1) separates reviewed contributions from examples. Contributors can prepare links to the source file, license and instructions at a single revision. The editor opens a draft for the contributor to review. A maintainer checks the project before listing it.

## Learn offline

Open `handbook/index.html` in the web build or unpack `handbook.zip` from the full archives. Press `/` to search titles, commands and examples. Use Enter to open the first result and Escape to clear the search. [Pametni rastlinjak](sola.md) includes six Slovenian classroom sessions, teacher solutions and 25 checks in `school-kit.zip`.

## Install and compare

The [distribution guide](distribution.md) explains how WinGet, Homebrew and NuGet.org packages are prepared and which publication steps remain. The [performance lab](benchmarks.md) includes repeatable comparisons with Python, C and Go and checks every output. Existing interpreter, compiler and [restricted execution](release-2.1.md) commands remain available.
