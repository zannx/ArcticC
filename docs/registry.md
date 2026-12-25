# ArcticC community registry

The registry publishes reviewed, versioned ArcticC source libraries. Start with
[Series, Telemetry and Sensor Units](../community/README.md). Series and
Telemetry also ship with the CLI. Sensor Units exercises the same intake
and installation path as a contributed library.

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

Once deployed, replace the local path in each CLI command with the registry
URL shown in the playground. Commit your lock file. Inspect new dependencies
before running any code. Imported modules share your application's permissions.

## Submit a library

1. Publish your own public GitHub repository. Its root should contain
   `arcticc.json`, `LICENSE` and `src/lib.arcticc`. Keep tests and examples
   outside `src/`. Include usage instructions and expected results upstream.
2. Use `arcticc pkg init my-library --version 1.0.0` for a new library.
   Declare only `package` and optional `packages` in the manifest. Pin every
   dependency to a published version in this registry. Use relative imports
   under `src/` for additional modules. Remove unused files and links.
3. For this channel use the [MIT notice](../community/LICENSE) with your own
   year and copyright holder. Keep existing attribution. Only submit material
   you have permission to publish under those terms. Use UTF-8 and LF.
4. Test the library locally. Commit the reviewed sources and obtain the full
   40-character commit ID with `git rev-parse HEAD` in the library checkout.
5. In your fork of ArcticC run the preparation command, substituting your
   library directory, owner, repository, commit and summary.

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
ArcticC zaženi zgornji ukaz `prepare`. Uporabi pot do knjižnice, javni naslov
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
