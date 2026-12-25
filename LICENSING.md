# ArcticC licensing

Copyright (c) 2020 Žan Luka Artič and respective copyright holders.

The ArcticC interpreter, compiler, IDE, tests, development tools and
freestanding operating-system and kernel code in this version are licensed
under the GNU General Public License, version 2 only (GPL-2.0-only).
The complete license is in [LICENSE](LICENSE). The following additional
permissions and component-specific terms apply.

The Windows and Linux release runtimes include [SQLite](docs/sqlite.md).
The SQLite authors [dedicate the SQLite source to the public domain](https://www.sqlite.org/copyright.html).

## Application runtime, standard library and SDK

The rights holders provide these components under the MIT license
([LICENSES/MIT.txt](LICENSES/MIT.txt)):

- The ArcticC standard library in `Lib/`.
- The standalone TextMate grammar and tests in [editors/grammar](editors/grammar/LICENSE).
  The VS Code client retains its GPL-2.0-only license.
- The source packages and example applications in [community](community/LICENSE).
- The language samples in [linguist/samples](linguist/samples).
- The native application runtime in `ArcticC/Compiler/`:
  - `NativeRuntime.c`
  - `NativeCollections.c`
  - `NativeFileSystem.c`
  - `NativeMemory.c`
  - `NativeWorkers.c`
  - `NativeStandard.c`
  - `NativeStandardDiff.c`
  - `NativeStandardPath.c`
  - `NativeStandardGlob.c`
  - `NativeStandardData.c`
  - `NativeStandardNetwork.c`
  - `NativeStandardTimeCrypto.c`
  - `NativeStandardSqlite.c`
  - `NativeHosted.c`
  - `NativeHostedWeb.c`
- The freestanding user-application SDK in `ArcticC/Compiler/`:
  - `FreestandingProcessAbi.s`
  - `FreestandingUserRuntime.s`
  - `FreestandingValues.s`
- Original application examples in `Examples/`, excluding the
  `freestanding-os/` system template and `freestanding-os-tests/`.

The copyright holders also offer under the same MIT terms their ordinary
application starter code and layouts copied from the editor, and the
compiler-generated application boilerplate emitted into independent hosted
executables or freestanding user-process packages (`.acapp`). This
permission covers the emitted fragments and templates only. Using the tools
does not impose a license on the user's own program. Include the MIT
copyright and license notice when redistributing an application containing
these runtime or template components.

A bootable freestanding kernel/system image contains the GPL-covered
kernel implementation. The application runtime permission does not apply to
that kernel, its implementation or the operating-system template under
`Examples/freestanding-os/`. Independent user-process applications that use
the documented process ABI and the MIT SDK can choose their own license.

Software distributed before this change under the MIT license remains
available under its original terms. This change governs new versions.

## Third-party components

- The generated Noto Sans Mono font coverage data
  (`ArcticC/Compiler/FreestandingFont.s`) remains OFL-1.1.
  Its terms and attribution are in `FreestandingFont.OFL.txt`.

The additional permission granted by the ArcticC copyright holders permits
GPL-covered ArcticC code to include or embed the independently licensed font
coverage data,
and to distribute the resulting combination, with the following conditions.
Each data component continues under its own license and its copyright,
license and attribution notices must be retained. This permission does not
relicense third-party material, including for purposes of adapting it, or
extend to other combinations of GPL-covered source code. The GPL remains
applicable to the ArcticC code itself and its derivatives.

Preserve the applicable notices when distributing any component or binary.
License texts and component notices are also packaged with tool builds.
