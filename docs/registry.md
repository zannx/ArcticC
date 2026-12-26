# ArcticC community registry

The registry publishes reviewed, versioned ArcticC source libraries. Start with
[Series, Telemetry and Sensor Units](../community/README.md). Series and
Telemetry also ship with the CLI. Sensor Units exercises the same intake
and installation path as a contributed library.

## Use the public registry

Starting with ArcticC 2.2.1, `--community` uses the GitHub Pages registry by default.
Search in either language from an empty directory. Inspect the release and its source before use.

~~~sh
arcticc pkg search meritve --community
arcticc pkg info sensor-units@1.0.0 --community
arcticc install sensor-units@1.0.0 --community --project station
arcticc install --locked --community --project station
~~~

The published 2.2.0 CLI uses the previous registry by default. To use GitHub Pages with that release, add `--registry https://zannx.github.io/ArcticC/registry/` to each `--community` command.

The CLI checks [catalog.json](https://zannx.github.io/ArcticC/registry/catalog.json)
against the registry index and verifies every downloaded archive and its direct
dependencies. The `info` command displays the source link without following it.
Use [an explicit SHA-256 pin](packages.md) to verify a first download against
a digest from a trusted channel. Review the dependency code as well.

With CLI 1.5, try `arcticc pkg search "@zannx odcitke" --community --json`.
Search matches all words across names, versions, authors, licenses and both
summaries, ignoring case and accents. The [registry page](https://zannx.github.io/ArcticC/community.html#libraries-list)
groups matching versions by library. Pick a version to see its source,
installation command, digest and links to dependencies and consumers.

The [upgrade guide](packages.md#upgrade-dependencies) takes the station
from Sensor Units 1.0.0 to 1.1.0. After upgrading, try these readings in
`station/main.arcticc`. They represent 1.1 volts, 1013.25 hPa and 50.8 mm.

~~~arcticc
import "dep:sensor-units" as units;
print(units.adcVoltage(341, 1023, 3.3), units.toHpa(101325), units.toMillimeters(2));
~~~

`adcVoltage` expects an integer reading from zero through the full-scale
code and a positive reference voltage. Invalid readings return `null`.
`toPa` and `toInches` provide the reverse pressure and rainfall conversions.

## Install from a local build

From an ArcticC checkout, use Python 3.10+ and the .NET 10 SDK. If you already
have the CLI, append `--arcticc /path/to/arcticc` to the build command.

~~~sh
python community/build_registry.py --output artifacts/library-preview
arcticc pkg search --registry artifacts/library-preview
arcticc install sensor-units@1.0.0 --project station --registry artifacts/library-preview
arcticc install --locked --project station --registry artifacts/library-preview
~~~

Save this as `station/main.arcticc`, then run `arcticc run station/main.arcticc`.
The output is `20,30`.

~~~arcticc
import "dep:sensor-units" as units;
print(units.toCelsius(68), units.calibrate(50, 0, 20, 100, 40));
~~~

Add `--community` to the local commands to exercise the same catalog checks
against this mirror. Commit your lock file. Inspect new dependencies
before running any code. Imported modules share your application's permissions.

## Submit a library

ArcticC 1.4 can prepare a review folder from the CLI. This route needs no
Python installation. For a new MIT library you can start with
`arcticc pkg init my-library --project my-library --version 1.0.0 --mit-holder "Your Name"`.
Only specify `--mit-holder` if you intend to use MIT and have permission to
do so. The option creates a new LICENSE and refuses to replace an existing one.

1. Publish your own public GitHub repository. Its root should contain
   `arcticc.json`, `LICENSE` and `src/lib.arcticc`. Keep tests and examples
   outside `src/`. Include usage instructions and expected results upstream.
2. Declare only `package` and optional `packages` in the manifest. Pin every
   dependency to a published version in this registry. Use relative imports
   under `src/` for additional modules. Remove unused files and links.
3. For this channel use the [MIT notice](../community/LICENSE) with your own
   year and copyright holder. Keep existing attribution. Only submit material
   you have permission to publish under those terms. Use UTF-8 and LF.
4. Test the library locally. Commit the reviewed sources and obtain the full
   40-character commit ID with `git rev-parse HEAD` in the library checkout.
5. From a checkout of your ArcticC fork, preview the exact file list and
   distribution digest. Replace the library directory, owner, repository,
   revision and descriptions. Use the same options for the second command,
   replacing `--dry-run` with `--output community/registry`.

~~~sh
arcticc pkg submit --project ../my-library --repository https://github.com/owner/my-library --revision FULL_COMMIT_ID --summary "Describe the operation and its result." --summary-sl "Kratek opis knjižnice." --dry-run
arcticc pkg submit --project ../my-library --repository https://github.com/owner/my-library --revision FULL_COMMIT_ID --summary "Describe the operation and its result." --summary-sl "Kratek opis knjižnice." --output community/registry
~~~

Both commands read the public catalog and any listed dependencies. Add
`--registry artifacts/library-preview` to work against a local mirror.
The CLI validates the proposed package with its exact published dependencies,
embeds the MIT notice in each distributed module and checks a consumer import
in strict mode. It never runs the library. It leaves out files outside
`src/` except the package manifest and LICENSE. Unused sources, links,
extra manifest fields, changed package ownership and duplicate releases
fail validation. Summaries are single lines of at most 180 characters.
The Slovenian summary is optional.

The output is a new `community/registry/<name>/<version>/` folder for
review. No files are uploaded or committed. The maintainer still needs to
verify that the repository and revision you supplied contain these sources.

For older clients, run this Python preparation command instead.

~~~sh
python community/registry.py prepare ../my-library --repository https://github.com/owner/my-library --revision FULL_COMMIT_ID --summary "Describe the operation and its result."
~~~

Use `--summary-sl` for an optional Slovenian translation and `--arcticc` for
a specific executable. The tool reads local files. It writes the proposed
release under `community/registry/<name>/<version>/` only after a successful
build and locked install. Review that folder before sharing it. Its contents
are public, including the license holder.

6. Open a pull request containing just that new folder. Link your upstream
   commit, documentation, tests and expected output. Explain who maintains
   the repository and disclose any file, network, device or process access.
   If you need help, open a [library proposal](https://github.com/zannx/ArcticC/issues/new?template=library.yml).
   An issue starts a review and cannot publish a package by itself.

## Oddaja knjižnice

V svojem javnem repozitoriju pripravi `arcticc.json`, licenco MIT in
`src/lib.arcticc`. Dodaj navodila, primer in preizkus. V korenu svoje kopije
ArcticC zaženi `arcticc pkg submit` z zgornjimi možnostmi in `--dry-run`.
Ukaz prebere register, preveri uvoz knjižnice in prikaže datoteke za pregled.
Ko si zadovoljen, zamenjaj `--dry-run` z `--output community/registry`.
Ukaz pripravi lokalno mapo za oddajo. Uporabi pot do knjižnice, javni naslov
in celoten identifikator revizije. Slovenski opis dodaj z `--summary-sl`.
Preglej ustvarjeno mapo in jo pošlji v pregled s predlogom spremembe na
GitHubu. Za popravke povečaj številko različice. Vprašanja lahko oddaš prek
[obrazca za knjižnice](https://github.com/zannx/ArcticC/issues/new?template=library.yml).

## Review and publish

- Verify the submitter's authority and confirm the upstream commit is public.
  Compare each proposed module, manifest and copyright notice against that
  commit. The builder normalizes line endings, formats JSON and embeds the
  MIT notice into each distributed module. Check transitive dependencies,
  module initialization, attribution and examples. A hash binds bytes and
  cannot establish authorship.
- Check the diff against the target branch. Existing release folders are
  immutable. Run `python community/registry.py check-history BASE_COMMIT_ID`
  against the proposed merge commit. Reject attempts to change an existing
  name's repository, override a bundled library or alter release tooling in
  a submission. Never execute submitted code in a privileged workflow.
- Run `python -B -m unittest discover -s community -p "test_registry*.py"`
  and rebuild to a fresh directory. Set `ARCTICC_CLI` to a trusted executable
  or Release DLL for integration tests. Each proposed package is parsed by
  `pkg publish`, installed in a fresh consumer, restored with `--locked` and
  imported under `check --strict`. Review checks use local sources only.
  The builder runs the bundled examples before introducing contributed code.
- After review and merge, deploy the tested static playground from master.
  Serve its complete `registry/` directory, preserving older versions and
  exact archive bytes. Check the deployed search, pinned install and locked
  restore in a fresh project before announcing a release.

The CLI reads `index.json` and `<name>/<version>.json`. A separate
`catalog.json` array contains a row per release with its package name,
version, summaries, GitHub owner, repository, revision, source link,
license, SHA-256, direct dependency map and bundled status. Repository
ownership is a claim for manual review. In-tree registry examples use a
null revision and point to their versioned source directory on master.
External releases require a full upstream commit. The archive digest in
each metadata file pins the exact distributed contents.

See [package management](packages.md) for registry selection and limits.
