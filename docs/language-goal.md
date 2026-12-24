# ArcticC language development goal

Write a score-processing program that reads JSON, handles invalid input,
iterates without leaking a loop counter and prints a readable summary.
Catch misspelled names, bad calls and missing enum cases before execution.
Use the same selection logic for hosted programs and ArcticC OS.

## Acceptance criteria

| Done | Capability | Evidence |
| --- | --- | --- |
| ✓ | Iterate over an array or list with `for (item : items)` or `za (tocka : tocke)`. Evaluate the source once and preserve `break` and `continue`. | [Loop and scope tests](../ArcticC.Tests/LanguageFeatureTests.cs) |
| ✓ | Use `local` or `lokalno` to protect outer variables while retaining ordinary assignment behavior. | [Score library](../Examples/project-tools/lib/scores.arcticc) |
| ✓ | Check names, call signatures and fields of known types in the IDE and with `check --strict`. Keep ordinary `check` compatible. | [Semantic checks](../ArcticC.Tests/SemanticCheckTests.cs) |
| ✓ | Distinguish valid JSON `null` from malformed input through `json.tryParse`. Keep `json.parse` strict. | [JSON tests](../ArcticC.Tests/JsonTryParseTests.cs) |
| ✓ | Interpolate expressions in strings, escape literal braces and keep original source positions. | [Hosted tests](../ArcticC.Tests/LanguageFeatureTests.cs) |
| ✓ | Bind named arguments and trailing literal defaults. Evaluate caller expressions in source order. | [Hosted tests](../ArcticC.Tests/LanguageFeatureTests.cs) and [OS tests](../ArcticC.Tests/FreestandingSwitchTests.cs) |
| ✓ | Resolve file-local enum members and report missing switch cases unless a default arm covers them. | [Language tour](../Examples/language-tour.arcticc) and [diagnostic tests](../ArcticC.Tests/LanguageFeatureTests.cs) |
| ✓ | Compile `switch`, `fallthrough` and nested loop control for the kernel and user processes. | [Diskless QEMU and package tests](../ArcticC.Tests/FreestandingSwitchTests.cs) |

## Reproduce the checks

Run these commands in the repository root with .NET 10.

~~~console
dotnet build ArcticC.sln -c Release
dotnet run --project ArcticC -c Release --no-build -- check --strict Examples/language-tour.arcticc
dotnet run --project ArcticC -c Release --no-build -- run Examples/language-tour.arcticc
dotnet test ArcticC.Tests -c Release --no-build --filter "FullyQualifiedName~LanguageFeature|FullyQualifiedName~JsonTryParse|FullyQualifiedName~SemanticCheck|FullyQualifiedName~FreestandingSwitch|FullyQualifiedName~LocalCompletion|FullyQualifiedName~ModuleCompletion"
~~~

The example prints `Vsota 13, dvojno 26`. For native and diskless boot tests,
set `ARCTICC_TEST_GCC` and `ARCTICC_TEST_QEMU` to the paths of GCC and
`qemu-system-i386` before running the tests. On Windows build the editor with
`dotnet build ArcticC.Ide -c Release`.

## Boundaries

The interpreter and hosted GCC target support the full example. The x86
kernel and process profile support locals, numeric enums, switch selection,
named arguments and defaults for user functions. Collections, JSON and
dynamic string interpolation use the hosted runtime. Static checking uses
fields of identifiable constructors and conservative name resolution. It
does not prove that every conditional assignment runs.

See the [language reference](language-reference.md) and
[standard library](standard-library.md) for detailed behavior.
