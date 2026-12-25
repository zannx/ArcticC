# ArcticC project directory

Find an example, try it with your own input, then share what you build.
The [directory](projects.json) links to a reviewed revision of each project.
The [benchmark](README.md#compare-repeated-timings) and
[sensor](README.md#inspect-sensor-logs) reports are examples maintained in
this repository. Their entries are separate from community submissions.

## Start a project

1. Install the [ArcticC 1.0.1 CLI](https://github.com/zannx/ArcticC/releases/tag/v1.0.1)
   and .NET 10. Run `arcticc --version` to check your setup.
2. Extract `arcticc-starter.zip` from the playground build, or copy
   [starter/](starter/) from this checkout, including its hidden
   `.github` folder. Open the directory containing `main.arcticc`.
3. Run the following in that directory.

```sh
arcticc check --strict main.arcticc
arcticc test tests
arcticc run main.arcticc -- 52 6
```

The [table planner](starter/README.md) should report
`Tables 9, empty seats 2`. Open the test file and try changing the expected
table count to 8. Run the tests again, read the failure, then restore 9.

To reuse the [workflow](starter/.github/workflows/arcticc.yml), put it
under `.github/workflows/` **at your project root**. Keep the
[MIT notice](starter/LICENSE) with copied code. Adjust the main and test
paths if you reorganize the project. The workflow downloads the pinned
CLI and checks its SHA-256 against the [release checksums](https://github.com/zannx/ArcticC/releases/download/v1.0.1/SHA256SUMS).
Projects using packages should restore their committed lock file with
`arcticc pkg restore --locked --registry <registry-url>` before checking.
See [package management](../docs/packages.md).

## Choose a first task

| Interest | Change to try | How to tell it works |
| --- | --- | --- |
| Beginner | Add a reserved seat per table to your own planner. | For 52 guests and six seats per table, you need 11 tables. Cover a one-seat table and zero guests. |
| Data analysis | Compare timings of two versions of an application you use. | Include a new fixture with equal times and confirm a zero percent change. |
| Devices | Feed a gap in your sensor log to the telemetry library. | Test that a gap longer than the configured maximum adds no observed time. |
| Slovenian | Improve a lesson hint that confused you. | Include the lesson, the input you tried and the result you expected. |

For changes to ArcticC itself, follow [the contribution guide](../CONTRIBUTING.md).
For your own application, publish when it solves a real problem. A useful
README includes the CLI version, a small public input, the command and its
expected output. You can add the [arcticc topic](https://github.com/topics/arcticc).

## Share your project

Open [Project showcase](https://github.com/zannx/ArcticC/issues/new?template=project-showcase.yml)
in English or Slovenian. You can ask for feedback alone. To request a
directory entry, select **Directory / Imenik** and link the ArcticC source,
instructions and license at the same commit. On GitHub, press **Y** while
viewing each file to copy a permanent link from the address bar. Describe
what you added if you started from an existing example.

V [obrazcu za predstavitev](https://github.com/zannx/ArcticC/issues/new?template=project-showcase.yml)
opiši, komu projekt pomaga. Dodaj primer vhoda in pričakovani rezultat.
Za vpis v imenik označi **Directory / Imenik** in priloži trajne povezave do
izvorne kode, navodil in licence. Osebne podatke in gesla izpusti.

## Review a submission

1. Check that the author requested inclusion and that the GitHub repository
   is public. Read the actual ArcticC code, history and license. Look for an
   original application with a working example or test. Decline unchanged
   starters, mirrors, generated copies and duplicate submissions.
2. Confirm the instructions and results at the linked revision. Review
   unfamiliar code before running it in an isolated environment without
   credentials. The directory build never downloads or executes submitted code.
3. Add a record to [projects.json](projects.json) in a reviewed change.
   Copy the shape of an example, use a unique lowercase hyphenated `id`,
   and set `kind` to `community` for projects outside the `zannx` account.
   Use the GitHub repository root, a full lowercase commit SHA and paths
   relative to that root for `source`, `guide` and `license_url`. The guide
   may include a heading fragment. Use the applicable SPDX identifier in
   `license`. Keep both `summary` and `summary_sl` short and in plain text.
4. Run the checks below and review the generated links. Keep the submission
   issue linked from the change. To update a revision, repeat the review.
   If a link becomes private or a maintainer requests removal, remove the
   entry in a follow-up change.

Directory entries indicate what readers can try. They do not measure
independent adoption for [GitHub Linguist](../linguist/README.md).

## Local checks

From the repository root with Python 3.10+ and an installed CLI, run

```sh
python -B -m unittest discover -s community -p "test_*.py"
python -B community/showcase.py --arcticc arcticc
```

You can pass the path to a built `ArcticC.dll` instead. For offline
metadata validation alone omit `--arcticc`. Add `--zip arcticc-starter.zip`
to write a new starter archive. The validator checks structure and builds
permanent links. Reviewers verify public access, the license and originality.
