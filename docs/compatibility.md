# ArcticC 1.x compatibility

ArcticC 1.0.0 sets the source compatibility baseline. A program that uses
documented 1.0 behavior on a supported target should continue to build and
run on later 1.x releases for that target. Patch releases correct defects.
Minor releases can add syntax, library functions, commands and options.
Removing a supported feature or changing its documented meaning requires a
major release. Corrections to behavior that contradicted the reference,
including fixes for invalid input and unsafe behavior, may ship in 1.x.

## Moving from 0.5.0-beta.2

Existing unannotated programs need no type declarations, package registry
or migration command. Start with `arcticc check main.arcticc` and your
existing tests. Use `arcticc check --strict main.arcticc` for additional
diagnostics. Rebuild executables and kernel images from source.

- English and `#jezik sl` sources keep their keyword rules. Names such as
  `number`, `string` and `bool` remain available as variable names.
  [Type annotations](types.md) opt individual declarations into checking.
  A new typed parameter in an imported library can reject an existing
  call if its argument has a known, incompatible type.
- Existing `arcticc.json` files can keep local file paths under
  `dependencies`. Both file paths and `dep:` imports still work without a
  lock file. The new `packages` key is reserved for
  [versioned source libraries](packages.md). Move custom metadata using
  that key to a different name. Each dependency name must be unique
  across both sections.
- Keep an existing flat project with `main.arcticc` and
  `layout.arcticui` beside its manifest, or use `src/main.arcticc` and
  `ui/layout.arcticui`. A flat file takes precedence when both locations
  contain that file. Keep `"target": "freestanding"` for a kernel project.

## Supported behavior in the 1.x series

| Surface | Compatibility commitment |
| --- | --- |
| Hosted source | The [language reference](language-reference.md) defines expressions, scope, evaluation order, control flow and value semantics. Ordinary reassignment stays dynamic. Explicit locals retain lexical scope. |
| Functions and types | Positional and named calls, literal defaults, constructor field order and shared mutable references retain their meanings. Argument expressions run in source order. |
| Imports and libraries | Documented [standard library](standard-library.md) module names, exported functions and parameter names remain usable. File and manifest imports retain their visibility rules. Aliases of the same module share its state. |
| CLI | Existing documented command forms remain accepted. For `run`, `check` and `compile`, success is 0, a source-language diagnostic is 1 and usage, file or toolchain errors are 2. A plain check does not execute the program. |
| Freestanding | The documented x86 source subset, project inputs and Multiboot build options remain supported. A kernel still uses signed 32-bit integer arithmetic. |
| Visual projects | Existing supported `.arcticui` controls, handler bindings and manifest paths remain readable. A hosted greeting form still passes its input string to the handler. A freestanding counter still passes the previous count and uses the returned integer. |

## Boundaries

Compatibility applies to the same target with its required tools and
libraries. The hosted interpreter uses .NET `decimal`, hosted native code
uses C `long double`, and the x86 kernel uses signed integers. Decimal
rounding, numeric limits and formatting can differ. The freestanding
subset excludes hosted collections, JSON and dynamic string interpolation.
[ARM64 and RISC-V Linux builds](linux-targets.md) produce hosted programs.

Generated C and assembly, executable bytes, internal .NET types, optimization
choices, timing, diagnostic wording and formatter whitespace can change.
The IDE appearance, preview HTML, screen coordinates and debugger internals
can also change. The source guarantee does not cover mixing boot images,
process packages, guest storage formats or device drivers from different
versions. Follow the documented format and upgrade rules for those artifacts
and keep a backup before converting a disk image. Hardware previews have
their own device requirements.

## Building from a partial checkout

The CLI embeds the starter projects and the offline registry at build time.
Keep `Examples/starters/`, `LICENSES/MIT.txt`, `community/series/` and
`community/telemetry/` in any custom source archive alongside the existing
compiler inputs. When upgrading an ArcticC OS toolchain that stages selected
directories, include both community packages in its build fixture.

## Reproducing the compatibility checks

The [compatibility fixtures](../ArcticC.Tests/CompatibilityTests.cs) use
fixed expected results for four unannotated programs. They cover dynamic
reassignment, closures and shadowing, mutable values, named argument order,
shared module state, Slovenian keywords, JSON and collection iteration.
The visual checks load an existing form, invoke handlers and render the
result. A separate build inspects the counter project's Multiboot image.

```sh
dotnet test ArcticC.Tests -c Release --filter "FullyQualifiedName~Compatibility"
```

Set `ARCTICC_TEST_GCC` to a trusted GCC executable to include the native
programs and image build. Without it those two tests are skipped. The
counter preview test uses the interpreter. For an actual boot and pointer
test, also set `ARCTICC_TEST_QEMU` to `qemu-system-i386` and run the
[graphics tests](../ArcticC.Tests/FreestandingGraphicsTests.cs).

```sh
dotnet test ArcticC.Tests -c Release --filter "FullyQualifiedName~FreestandingGraphicsTests"
```
