# ArcticC licensing

Copyright (c) 2020 Žan Luka Artič and respective copyright holders.

The ArcticC interpreter, compiler, IDE, tests, development tools and
freestanding operating-system and kernel code in this version are licensed
under the GNU General Public License, version 2 only (GPL-2.0-only).
The complete license is in [LICENSE](LICENSE). The following additional
permissions and component-specific terms apply.

## Application runtime, standard library and SDK

The rights holders provide these components under the MIT license
([LICENSES/MIT.txt](LICENSES/MIT.txt)):

- The ArcticC standard library in `Lib/`.
- The native application runtime in `ArcticC/Compiler/`:
  - `NativeRuntime.c`
  - `NativeCollections.c`
  - `NativeFileSystem.c`
  - `NativeMemory.c`
  - `NativeStandard.c`
  - `NativeStandardDiff.c`
  - `NativeStandardPath.c`
  - `NativeStandardGlob.c`
  - `NativeStandardData.c`
  - `NativeStandardNetwork.c`
  - `NativeStandardTimeCrypto.c`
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
- The Slovenian word table (`ArcticC/Compiler/SlovenianWords.lex`) remains
  CC BY-SA 4.0, with its source and attribution in `SlovenianWords.LICENSE.txt`.
  The table is independent data used by the spelling checker.
- The imported BearSSL source files under
  `ArcticC/Compiler/ThirdParty/BearSSL/inc/` and `src/` retain their
  MIT terms and Thomas Pornin's notice in `BearSSL/LICENSE.txt`.
- `ArcticC/Compiler/ThirdParty/stb_image.h` retains its upstream
  MIT or public-domain (Unlicense) options, reproduced in `stb-LICENSE.txt`.
- `ArcticC/Compiler/ThirdParty/BearSSL/ArcticPublicTrustAnchors.h` remains
  MPL-2.0. The source notice identifies Mozilla's certificate data and
  its regeneration instructions. See `LICENSES/MPL-2.0.txt`.
- The portions adapted from Atheros drivers and BearSSL cryptographic
  code retain their ISC and MIT notices respectively, in their source
  headers and `LICENSES/THIRD-PARTY-NOTICES.txt`.

The additional permission granted by the ArcticC copyright holders permits
GPL-covered ArcticC code to include or embed the independently licensed font
coverage data, Slovenian word table, and certificate trust-anchor data,
and to distribute the resulting combination, with the following conditions.
Each data component continues under its own license and its copyright,
license and attribution notices must be retained. This permission does not
relicense third-party material, including for purposes of adapting it, or
extend to other combinations of GPL-covered source code. The GPL remains
applicable to the ArcticC code itself and its derivatives.

Preserve the applicable notices when distributing any component or binary.
License texts and component notices are also packaged with tool builds.
