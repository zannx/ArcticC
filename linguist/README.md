# Preparing ArcticC for GitHub Linguist

These files support a future contribution to
[GitHub Linguist](https://github.com/github-linguist/linguist). They do not
register ArcticC on GitHub. The [PR draft](PR-draft.md) is deliberately open
until public usage and upstream tests are verified. The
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

On 2026-12-25 a local run against the public 1.2.0 release found 144 paths
with 134 distinct contents in [two reviewed repositories](../community/ecosystem.json).
REST returned 120 public files in [ArcticC](https://github.com/zannx/ArcticC/tree/9319a8214d6af095c07cdffc3ea59265676c69ad)
and zero results in the separate search excluding `zannx`. This illustrates
the difference between a tree inventory and a search index. Independent
adoption still needs evidence.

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
two files in `samples/ArcticC/`. Run that step only in an unmodified
Linguist checkout. It stops if it encounters a conflict or unfamiliar
insertion points. Neither mode creates a commit, pushes, registers a
submodule or opens a PR. The [YAML fragment](languages.yml) deliberately
leaves ID generation to Linguist. The color comes from the
[counter project's button](../Examples/freestanding-visual-counter/layout.arcticui).

## Verify with upstream tools

Follow [Linguist's setup guide](https://github.com/github-linguist/linguist/blob/main/CONTRIBUTING.md#setting-up-a-working-environment)
in the disposable checkout. A focused detection check can run before
a public grammar exists. After applying the patch, run these commands
from the Linguist root in its configured Ruby environment.

```sh
script/update-ids
script/update-ids --check
bundle exec rake samples
bundle exec ruby -Ilib -rlinguist -e '
  Dir["samples/ArcticC/*.arcticc"].each do |path|
    language = Linguist.detect(Linguist::FileBlob.new(path))
    abort path unless language&.name == "ArcticC" && language.tm_scope == "source.arcticc"
    puts [path, language.name, language.type, language.tm_scope].join(" ")
  end'
bundle exec script/cross-validation --all --extensions=.arcticc
```

Check that both ArcticC samples have a result and inspect each prediction.
The [classifier](https://github.com/github-linguist/linguist/blob/ebda35ed17a8c60935e25f0a9845507b1417e479/script/cross-validation#L74-L105)
normally skips unique extensions. The `--all` option includes those files
and lets every language compete on content alone. Without `--test` the
output includes both successes and errors. An exit code alone is insufficient.

Local verification used upstream
[`ebda35e`](https://github.com/github-linguist/linguist/tree/ebda35ed17a8c60935e25f0a9845507b1417e479)
in an isolated Ubuntu checkout. Ruby 3.2 and dependencies were extracted
into a temporary directory. The native tokenizer was compiled from
`ext/linguist/*.c`, and the sample cache was rebuilt with the
[`Linguist::Samples.data` operation used by Rake](https://github.com/github-linguist/linguist/blob/ebda35ed17a8c60935e25f0a9845507b1417e479/Rakefile#L44-L47).
Upstream's ID generator and its check succeeded. Both files were detected
as ArcticC, programming, `source.arcticc`. The earlier classifier run
omitted `--all`, so its zero errors give no evidence about the content of
these two samples. Grammar registration, syntax highlighting on GitHub
and the full upstream suite were outside this focused check.

## Complete the upstream contribution when eligible

Prepare a fresh checkout and follow the current
[language addition instructions](https://github.com/github-linguist/linguist/blob/main/CONTRIBUTING.md#adding-a-language).
Use the **public HTTPS repository root** of the standalone MIT grammar.
Linguist's grammar installer adds a Git submodule and checks its license.
A URL pointing at an ArcticC subdirectory cannot serve as that submodule.
The [grammar directory](../editors/grammar) contains a self-contained
repository tree. Maintain a standalone copy with that directory at the
repository root. Before publishing a revision, run `npm ci --ignore-scripts`
and `npm test` in the standalone checkout. Check that the output of
`git rev-parse HEAD^{tree}` there matches `git rev-parse HEAD:editors/grammar`
in ArcticC for an exact copy. Keep the VSIX in the main project.
Verify that the standalone repository contains the intended revision of
`syntaxes/arcticc.tmLanguage.json` and its own MIT license. The installer
requires Docker. Apply the preview, then in the Linguist checkout run

```sh
GRAMMAR_REPOSITORY_URL=https://github.com/zannx/ArcticC-Grammar
script/add-grammar "$GRAMMAR_REPOSITORY_URL"
script/update-ids
script/update-ids --check
bundle exec rake samples
bundle exec rake test
bundle exec script/cross-validation --test
git diff --check
git status --short
```

Inspect all generated changes, including the submodule, license cache and
scope registration. Revisit heuristics if another language has claimed
`.arcticc`. Populate the current upstream PR template with verified usage,
sample and license links, grammar revision and actual test results.
