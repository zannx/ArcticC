# ArcticC library packages

Use `arcticc pkg` to publish ArcticC source libraries, share a registry and
restore a project from its lock file. The interpreter, checker and compiler
resolve installed libraries through ordinary `dep:` imports. With a checkout,
replace `arcticc` in the commands below with `dotnet run --project ArcticC --`.

## Install a library

With ArcticC 1.4, look up a reviewed community release and inspect its GitHub
source, license, archive digest, dependencies and module list before installing.
These commands use the same public registry.

~~~sh
arcticc pkg search temperature --community
arcticc pkg info sensor-units@1.0.0 --community
arcticc install sensor-units@1.0.0 --community --project station --sha256 51da93f855f24cf5a941b7ad0877fef7a5ead66c2a0e9e2e9e0e8d4a1efbb48f
arcticc install --locked --community --project station
~~~

The optional `--sha256` binds an exact `name@version` to an expected
lowercase digest, such as the one recorded in the reviewed
[Sensor Units release](../community/registry/sensor-units/1.0.0/metadata.json).
Obtain it from a trusted source. Pinning the first download protects against
changes since review. The lock file stores hashes for the whole graph for
future restores. Neither installing nor inspecting a package executes its code.

Use `arcticc install <name>` to install and pin the latest numeric version.
Use `name@x.y.z` to select an exact version. With no name, the command
restores the project's dependencies. It uses the same package resolver,
integrity checks and file formats as `arcticc pkg install`.

ArcticC 1.2 includes two libraries for offline use. Try them in
a fresh directory, even if you have no registry or network connection.

~~~sh
arcticc pkg search --bundled
arcticc install telemetry --bundled --project station
arcticc pkg list --project station
arcticc install --locked --bundled --project station
~~~

This installs `telemetry@1.0.0` and its dependency `series@1.0.0`.
Use `arcticc install series --bundled --project station` to import
`dep:series` directly. Both libraries have the same hashes as the
[community registry](../community/README.md). Use `--locked` only for
restoring an existing lock file without changing it.

The [community registry guide](registry.md) covers the additional
`sensor-units` package and the review process for independent maintainers.
Use `--community` for the [public catalog](https://arcticc-playground.clean-gecko-7746.chatgpt.site/registry/catalog.json).
Combine it with `--registry <path-or-url>` to choose a community mirror.
Community mode ignores `ARCTICC_REGISTRY` and requires both the catalog
and index, including matching hashes, on the selected source.

Select one source for the entire dependency graph. An explicit `--registry`
or `--bundled` takes precedence over `ARCTICC_REGISTRY`. Without any of
these settings the CLI reads the local registry in `~/.arcticc/registry`
if that directory exists, and the bundled libraries otherwise. A first
local publication creates the directory. To keep restores independent of
local publications, use `--bundled` each time. For a project combining
third-party and bundled libraries, publish all of them to the same registry.

On CLI 1.0.1 use `arcticc pkg install` and supply a registry as shown below.

## Upgrade dependencies

ArcticC 1.5 compares direct dependencies with the selected registry. Starting
with the `station` project above, preview the change before applying it.
For an unpublished checkout, use the [local mirror](registry.md#install-from-a-local-build)
and append `--registry artifacts/library-preview` to each command.

~~~sh
arcticc pkg outdated --community --project station
arcticc pkg upgrade sensor-units@1.1.0 --community --project station --dry-run
arcticc pkg upgrade sensor-units@1.1.0 --community --project station --sha256 59820290495262596b3868d72d28cf794860d64e9954b209f5cdb03373d4c728
arcticc install --locked --community --project station
~~~

Check the digest against the [reviewed metadata](../community/registry/sensor-units/1.1.0/metadata.json).
The preview downloads and validates the current and proposed graphs without
writing files. It lists changed direct pins, new transitive pins and entries
leaving the lock. A real upgrade repeats those checks before writing. Both
require an existing matching lock and the old releases on the selected
registry. Unused sources stay in the cache. Run your own tests after upgrading.

Omit the name to update all direct dependencies. By default, `pkg upgrade`
keeps the same major version, and for 0.x also keeps the same minor version.
`--patch` keeps the major and minor, `--minor` keeps the major even on 0.x,
and `--latest` allows major changes. These are numeric rules and cannot
guarantee API compatibility. Choose one rule or an exact version. Use
`pkg add name@version` for a deliberate downgrade. Only exact targets accept
`--sha256`.

`pkg outdated [name] --json` returns an array with `name`, `current`, `patch`,
`minor`, `latest`, `recommended` and `recommendedSha256`. It reads the index
without downloading archives. Compare `current` with `latest` to find available
updates. Current packages are included. `pkg search [term] --json` returns
`name`, `version`, `sha256` and `metadata` (null outside community mode).

## Run the example

From the repository root, choose a fresh writable directory for the registry.
The [report](../Examples/library-packages/report/main.arcticc) uses
[forecast](../Examples/library-packages/forecast/src/lib.arcticc), which imports
[units](../Examples/library-packages/units/src/lib.arcticc). The example includes
both lock files. These commands use PowerShell.

```powershell
$registry = Join-Path ([System.IO.Path]::GetTempPath()) ([guid]::NewGuid().ToString())
$demo = 'Examples/library-packages'
arcticc pkg publish --project "$demo/units" --registry $registry
arcticc pkg restore --locked --project "$demo/forecast" --registry $registry
arcticc pkg publish --project "$demo/forecast" --registry $registry
arcticc pkg search --registry $registry
arcticc pkg restore --locked --project "$demo/report" --registry $registry
arcticc pkg list --project "$demo/report"
arcticc check --strict "$demo/report/main.arcticc"
arcticc run "$demo/report/main.arcticc"
```

The list shows `forecast@1.0.0` as direct and `units@1.0.0` as transitive.
Running the program prints `20 C / 68 F`.

## Create and use a library

The default registry is `~/.arcticc/registry`. The following commands create a
starter library with an exported `add` function and install it in a second project.

```sh
arcticc pkg init sums --project sums --version 1.0.0
arcticc pkg publish --project sums
arcticc pkg add sums@1.0.0 --project app
```

Save the following as `app/main.arcticc` and run `arcticc run app/main.arcticc`.

```arcticc
import "dep:sums" as sums;
izpisi(sums.add(40, 2));
```

`init` adds `package.name` and `package.version` to `arcticc.json`. It keeps
existing `src/lib.arcticc` content. Edit this file to define your API. Publish
a new version by changing `package.version` and running `publish` again. Each
name and version pair is immutable in the registry.

Use lowercase ASCII package names starting with a letter, followed by letters,
digits, hyphens or underscores, up to 64 characters. Use three decimal version
components such as `1.2.3`, without leading zeros, ranges or prerelease suffixes.

| Command | Effect |
| --- | --- |
| `pkg init <name> [--version <x.y.z>] [--mit-holder <name>]` | Create package metadata. The default version is `0.1.0`. Optionally create a new MIT license. |
| `pkg publish` | Publish the current package to a directory. |
| `pkg submit --help` | Show how to prepare a local folder for community review. |
| `pkg search [term] [--json]` | List matching versions, newest first within each name. With `--community`, also search authors and English and Slovenian summaries. |
| `pkg outdated [name] [--json]` | Compare direct dependencies to available releases. |
| `pkg upgrade [name[@version]] [--dry-run]` | Preview or apply verified updates. |
| `pkg info <name>[@<version>]` | Inspect an archive without creating a project. With `--community`, also show the reviewed metadata. |
| `pkg add <name>[@<version>]` | Install the specified version or select the highest numeric version and pin it. Use again to upgrade or downgrade. |
| `pkg restore [--locked]` | Fetch and verify all direct and transitive dependencies. Locked mode requires an existing matching lock file. |
| `pkg install [<name>[@<version>]]` | Alias for `add` with a name, or `restore` without one. |
| `pkg list` | Show direct dependencies from the manifest and transitive versions from the lock file. |
| `pkg remove <name>` | Remove a direct dependency and prune unreachable lock entries. Leave cached sources intact. |

Use `--project <directory>` to target a specific directory. By default `init`
uses the current directory and project commands look for the nearest
`arcticc.json` in the current directory or its parents. `add` can create a
manifest for a new application.

## Imports and reproducibility

A project can mix local paths and registry packages. Each import name must
appear only once.

```json
{
  "dependencies": { "scores": "lib/scores.arcticc" },
  "packages": { "sums": "1.0.0" }
}
```

Use `import "dep:scores" as scores;` and `import "dep:sums" as sums;`.
Each installed package has its own dependency mappings, so two libraries
can use different versions of the same dependency. Circular dependencies
are rejected.

Publication starts at `src/lib.arcticc` and includes only reachable
`.arcticc` modules under `src/`. Use relative imports with forward slashes and
portable names made of ASCII letters, digits, dots, hyphens and underscores.
Use `std:` for bundled modules and declare every `dep:` import of a published
library under `packages`. A local file dependency can be moved into `src/` and
imported by relative path. The archive is limited to 4 MiB and 256 sources.
A dependency graph may contain up to 256 packages, 64 levels and 64 MiB in total.

Commit `arcticc.json` and `arcticc.lock.json`. Ignore `.arcticc/packages/`,
where restored modules and their generated manifests live. Run
`arcticc pkg restore --locked` in CI before checking, compiling or running.
Restore verifies each archive against its recorded SHA-256 digest and checks
installed files before writing missing ones. On a modified installed file,
move your edits aside before restoring. Investigate changed registry content
before trusting it. A first installation relies on the selected registry.
Package commands never run installation scripts. When you run an application,
imported modules execute with the application's permissions.

## Share a registry

Set `ARCTICC_REGISTRY` or pass `--registry` (which takes precedence).
Use a writable directory or a mounted network share for publication.
A static HTTPS server can serve that directory read-only. Clients read
`index.json` for searches and latest-version selection, and
`<name>/<version>.json` for exact versions. Preserve the archive bytes,
including line endings. URLs with credentials, query strings, fragments
or redirects are rejected. Plain HTTP is supported only on loopback.
Restore needs access to a registry, even when the installed sources are present.
A copy of the registry directory works offline.
