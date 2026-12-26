# ArcticC 2.2.0

This development version focuses on building desktop software, sharing projects and teaching with ArcticC. Check the [release list](https://github.com/zannx/ArcticC/releases) for published versions. The web links below refer to the 2.2 site build.

## Create a desktop application

From a source checkout or full archive, use the 2.2 CLI to open the task list on Windows.

~~~sh
arcticc desktop Examples/desktop-tasks
~~~

[Desktop controls](desktop.md) covers the standard library, event handlers and automated event replay. Run desktop applications from trusted sources. The headless mode lets you check their behavior on Linux as well.

## Share your work

Use the IDE command palette or the project menu to preview a [GitHub publication](github.md). Review every selected file, the account and the visibility. The default is private. Add the [arcticc topic](https://github.com/topics/arcticc) to a public project if you want others to find it.

The [independent directory](https://arcticc-playground.clean-gecko-7746.chatgpt.site/projects.html?independent=1) separates reviewed contributions from examples. Contributors can prepare links to the source file, license and instructions at a single revision. The editor opens a draft for the contributor to review. A maintainer checks the project before listing it.

## Learn offline

Open `handbook/index.html` in the web build or unpack `handbook.zip` from the full archives. Press `/` to search titles, commands and examples. Use Enter to open the first result and Escape to clear the search. [Pametni rastlinjak](sola.md) includes six Slovenian classroom sessions, teacher solutions and 25 checks in `school-kit.zip`.

## Install and compare

The [distribution guide](distribution.md) explains how WinGet, Homebrew and NuGet.org packages are prepared and which publication steps remain. The [performance lab](benchmarks.md) includes repeatable comparisons with Python, C and Go and checks every output. Existing interpreter, compiler and [restricted execution](release-2.1.md) commands remain available.
