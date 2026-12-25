# Preparing ArcticC for GitHub Linguist

These files support a future contribution to
[GitHub Linguist](https://github.com/github-linguist/linguist). They do not
register ArcticC on GitHub. The [PR draft](PR-draft.md) is deliberately open
until the public usage threshold is verified and the tests are repeated on current upstream. The
[standalone MIT grammar](https://github.com/zannx/ArcticC-Grammar) has its own tokenization tests.

## Check public usage first

The [upstream requirements](https://github.com/github-linguist/linguist/blob/main/CONTRIBUTING.md#language-extension-and-filename-usage-requirements)
apply the multi-file threshold to an extension such as `.arcticc`. Look for
at least **2,000 files indexed in the last year**, excluding forks, with a
reasonable spread across different owners and repositories. The
[PR template](https://github.com/github-linguist/linguist/blob/main/.github/PULL_REQUEST_TEMPLATE.md)
also asks about usage in hundreds of repositories. Meeting a number alone
does not ensure acceptance. Recheck both documents before submitting.

### Scheduled observations

[Public ArcticC usage](../.github/workflows/linguist-usage.yml) runs weekly
on the upstream `master` branch and on manual dispatch in the upstream repository. It uses the job's
read-only GitHub token. The monitor only fetches API data. It never runs
code from discovered projects or posts issues, commits or pull requests.
See the [usage guide](../docs/ecosystem.md#weekly-public-usage-report) for
local runs, artifact comparison and status labels.

Each dated artifact contains `summary.md`, `usage.json` and, if the
reviewed inventory succeeded, a reusable `ecosystem.json`. Changes are
measured against the checked-in snapshot unless a different baseline is
explicitly selected locally. The JSON includes aggregate counts by public
repository and owner for each of these REST queries.

~~~text
arcticc in:path extension:arcticc
arcticc in:path extension:arcticc -user:zannx
~~~

Both searches page independently, share the REST request allowance and
apply the public non-fork checks. The `unreviewed_candidates` list contains
outside matches absent from the current inventory, or `null` if either source
is unavailable. A timeout reported by GitHub, overlapping
pages, a changing total, missing items or the result cap mark a partial
sample. The workflow warns and keeps observed matches.

The scheduled job uses `--repository-fallback`. When the code search API
returns HTTP 401, 403, 429 or 503, that row stays unavailable. A separate
table reports a partial sample from up to 50 matching public repositories
per query. It looks for ArcticC in names, descriptions and README files,
then checks Git trees for regular `.arcticc` files. Projects without those
keywords may be missed. Do not compare this sample to code search totals.
The job fails when the reviewed inventory or both methods for either search
are unavailable. Local runs without the flag still require code search.
Raw responses, credentials and contributor identities are excluded.

The 2026-12-25 review of the public 1.3.0 release found 146 paths with
136 distinct contents in [two reviewed repositories](../community/ecosystem.json).
A partial REST sample showed 122 files in one repository. A separate
query excluding `zannx` returned no matches. Neither observation establishes
the number of files indexed in the last year. Independent adoption still
needs evidence.

### Repeat the review

1. Open the [web search](https://github.com/search?type=code&q=NOT+is%3Afork+path%3A*.arcticc)
   and the [same search without the primary owner](https://github.com/search?type=code&q=NOT+is%3Afork+path%3A*.arcticc+NOT+user%3Azannx).
   Use an account with public-only visibility for a public total. Record the
   date, query and count displayed by GitHub.
2. Review a random selection of matches from different owners. Confirm real
   ArcticC code, independent project history and public visibility. Identify
   duplicate mirrors, generated projects, vendored libraries and copies of
   tutorials or templates. Repeat the search without heavily represented
   owners. Record the exclusions and representative permanent links.
3. For an additional breakdown, run the command below with an authenticated
   GitHub API token in `GH_TOKEN` or `GITHUB_TOKEN`. Keep tokens out of files
   and command arguments. Prefer public read access only.

```sh
python3 -B linguist/adoption.py --live
```

The report groups observed public nonfork files by repository and owner,
then recalculates without `zannx`. Repeat `--exclude-owner NAME` to remove
additional owners from the second breakdown. File counts deduplicate
repository and path. Identical Git blob IDs contribute once to the
separate distinct-content count. A failed search exits with an error.
To replay previously saved REST responses locally, use
`--input pages.json` with one page or an array of pages. Raw responses can
contain private information. Keep them out of source control.

The [REST code search](https://docs.github.com/en/rest/search/search#search-code)
uses [legacy syntax](https://docs.github.com/en/search-github/searching-on-github/searching-code)
and a different index from the website. It requires a search term, so
the script uses `arcticc in:path extension:arcticc`. It checks repository
flags in each result. The API covers indexed default branches and files
under 384 KB, with at most 1,000 results per query. Timeouts, omitted
results and truncation can all reduce coverage. The report cannot verify
last-year indexing or distinguish independent development from copied code.
Use the web count and human review for the submission. Leave the proposal
pending if the evidence is insufficient. Never generate projects, split
repositories or duplicate sources to inflate usage.

## Check the kit

Run from the ArcticC repository root with Python 3.10+ and .NET 10.
The scripts use only Python's standard library. On Windows use `python`
if `python3` is unavailable.

```sh
dotnet build ArcticC/ArcticC.csproj -c Release
python3 -B -m unittest discover -s linguist -p 'test_*.py' -v
python3 -B linguist/stage.py --compiler ArcticC/bin/Release/net10.0/ArcticC.dll
```

An installed `arcticc` executable also works with `--compiler arcticc`.
This verifies metadata and the local grammar registration, then runs
`check --strict` and `run` on each [MIT sample](samples/LICENSE). The
[inventory report](samples/ArcticC/inventory.arcticc) prints two lines,
`B12 x 2` and `R07 x 3`. The [meter report](samples/ArcticC/poraba.arcticc)
prints `Poraba: 34 kWh`. Run the grammar's own tests separately with
`npm ci` and `npm test` in [editors/grammar](../editors/grammar).

## Preview a disposable upstream checkout

```sh
git clone --depth 1 https://github.com/github-linguist/linguist.git ../linguist-review
python3 -B linguist/stage.py ../linguist-review
python3 -B linguist/stage.py ../linguist-review --apply
git -C ../linguist-review status --short
```

The first invocation prints a unified diff without writing files. The
second edits `lib/linguist/languages.yml` and `test/test_blob.rb` and creates
six files in `samples/ArcticC/`. Run that step only in an unmodified
Linguist checkout. It stops if it encounters a conflict or unfamiliar
insertion points. Neither mode creates a commit, pushes, registers a
submodule or opens a PR. The [YAML fragment](languages.yml) deliberately
leaves ID generation to Linguist. The color comes from the
[counter project's button](../Examples/freestanding-visual-counter/layout.arcticui).

## Verify with upstream tools

Use a **new disposable full clone** on Linux with Git, Python 3.10+,
Docker, Ruby and the [Linguist build prerequisites](https://github.com/github-linguist/linguist/blob/ebda35ed17a8c60935e25f0a9845507b1417e479/CONTRIBUTING.md).
Keep the bundle outside the checkout. The following commands start in the
ArcticC root. Run the compiler checks above first.

~~~sh
git clone https://github.com/github-linguist/linguist.git ../linguist-full
(
  cd ../linguist-full
  git switch --detach ebda35ed17a8c60935e25f0a9845507b1417e479
  bundle config set --local path "$HOME/.cache/arcticc-linguist-bundle"
  bundle config set --local without debug
  bundle install
)
bash linguist/verify-upstream.sh ../linguist-full ../ArcticC.patch
~~~

The [runner](verify-upstream.sh) refuses an unexpected revision or dirty
checkout. It fetches the two historical Git fixtures used by the repository
tests, applies the samples and runs the official grammar installer. Docker
pulls the upstream grammar compiler. The public grammar revision must match
the pin before and after import. A license check covers the initialized
grammar. The script restores the untouched license records for uninitialized
upstream grammars after the installer's cache refresh. It does not audit
those unrelated grammars. The CodeMirror submodule is needed by upstream
tests.

The runner checks generated IDs, builds sample data, checks actual file
detection and compares each content-only classifier result against the set
of samples. The [default classifier test](https://github.com/github-linguist/linguist/blob/ebda35ed17a8c60935e25f0a9845507b1417e479/script/cross-validation#L74-L105)
skips unique extensions. The extra `--all --extensions=.arcticc` run lets
all languages compete and fails here on a missing or incorrect prediction.
Finally it runs the upstream Ruby tests and default classifier check. The
optional patch path must be new. No commit, push or PR is created.

### Local 1.4.0 results

With [Linguist ebda35e](https://github.com/github-linguist/linguist/tree/ebda35ed17a8c60935e25f0a9845507b1417e479)
and [grammar be953d9](https://github.com/zannx/ArcticC-Grammar/tree/be953d9183b2bf49d582792acc7c0404438a9935)
the generated language ID was `101358246`. All six files were detected as
ArcticC with scope `source.arcticc`. All six also passed content-only
classification. The Ruby suite passed 2,140 tests with 43,045 assertions.
The general classifier reported 14 errors in other languages, exactly the
upstream limit. This is a local integration result. GitHub recognition
requires a separate upstream review.

Before submission, check the latest upstream requirements and public
usage again. Review the current upstream tree for collisions, update
the pins deliberately and verify the imported grammar against
[editors/grammar](../editors/grammar). Run `npm ci --ignore-scripts` and
`npm test` in the grammar checkout. Regenerate the patch against a clean
checkout and complete the [draft](PR-draft.md) with permanent source links.
