# ArcticC project statistics

[View the public snapshot](https://arcticc-playground.clean-gecko-7746.chatgpt.site/community.html#statistics)
or inspect the [raw records](../community/ecosystem.json). The report is a dated
inventory of reviewed repositories. It does not measure total users, installations
or GitHub Linguist acceptance.

## Scope and reproducibility

- Start with ArcticC and ArcticC OS. Add each distinct public non-fork GitHub
  repository with a reviewed community [showcase entry](../community/SHOWCASE.md)
  once. A library submission alone does not create a project entry.
- Resolve each default branch to a commit and fetch its recursive Git tree.
  Count regular files ending in the exact suffix `.arcticc`. Tests, samples
  and vendored sources count here. Symlinks and submodules are excluded.
  The snapshot lists every counted path, the commit and the UTC check time.
- For each reviewed source path in outside repositories, page through the
  commit history up to that revision. Count distinct GitHub user IDs linked
  as authors, excluding the maintainer account and GitHub bot accounts.
  An author can contribute to multiple projects. Each row records how many
  previously unseen authors it added in this snapshot. No contributor IDs
  or names are saved. The JSON reports distinct personal owners separately.
  Unlinked commits, co-authors and history under earlier filenames may be
  missed. An account is a proxy for a developer. Review originality separately.
- No tracking script, student identity, private repository, contributor email
  or installation ID is collected. Public GitHub repository names are visible.

## Refresh the snapshot

Run these commands from a checkout. Only the refresh command contacts the
GitHub API. For higher rate limits an optional read-only `GH_TOKEN` can be
supplied through the environment. Never commit it.

~~~sh
python -B community/metrics.py --refresh
python -B community/metrics.py
git diff -- community/ecosystem.json
python -B playground/build.py
~~~

Each refresh checks repository status, complete trees and the presence of
reviewed source paths. An error leaves the previous snapshot intact. Review
the diff and include the JSON in a normal pull request before deploying.
A site build uses only the saved snapshot. Refresh after a project review
or release to include new default-branch files.

For broader discovery use the separate [adoption tools](../linguist/README.md)
and review search results individually. Indexing lag, forks and duplicated
examples make the two measurements different.

## Weekly public usage report

The [Public ArcticC usage workflow](https://github.com/zannx/ArcticC/actions/workflows/linguist-usage.yml)
runs on Mondays at 06:23 UTC once merged into `master`. A maintainer can
also select **Run workflow** on `master`. Open the run summary or download
the dated artifact. The job has read-only access to repository contents.
Publishing a new Playground snapshot still requires review.

- **Reviewed projects** compares current default branches against the last
  reviewed snapshot in the checkout. The report counts distinct file contents
  across repositories by Git blob ID. Changes in showcase membership can also
  change totals.
- **Code search** makes two separate GitHub API queries. One searches all
  owners and one excludes `zannx` before pagination. Both filter out private
  repositories and forks. The second query can find outside projects even
  when the first reaches its result cap. Open `unreviewed_candidates` in
  `usage.json` for outside matches missing from the reviewed inventory.
  Check their authorship and licenses before proposing a showcase entry.
- **Repository discovery** runs when GitHub denies code search or returns
  HTTP 429 or 503. It checks up to 50 public repositories per query with
  ArcticC in their name, description or README. Only regular `.arcticc`
  files in the default branch count. This partial sample appears separately
  from the unavailable code search. Use `--repository-fallback` for the
  same behavior locally.
- **Data gaps** are marked as partial or unavailable. A dash in the summary
  means unknown. An observed zero means this query found no qualifying hits.
  The sets overlap, so never add the counts or use them as a percentage of
  [Linguist eligibility](https://github.com/github-linguist/linguist/blob/main/CONTRIBUTING.md#language-extension-and-filename-usage-requirements).

For a local comparison, set `GH_TOKEN` to a read-only token through your
environment. Choose a new output directory each time. Omit `--baseline` to
compare against the checked-in snapshot, or supply `ecosystem.json` from a
previous report.

~~~sh
python -B linguist/monitor.py --output artifacts/week-one
python -B linguist/monitor.py --baseline artifacts/week-one/ecosystem.json --output artifacts/week-two
~~~

See the [reproduction notes](../linguist/README.md#scheduled-observations)
for the exact search queries, limitations and failure handling.

## Kako beremo podatke

Prikaz je posnetek pregledanih javnih repozitorijev na navedeni datum.
Štejemo datoteke, tudi teste in primere. Število neodvisnih razvijalcev
ocenimo po različnih osebnih računih avtorjev sprememb na pregledanih poteh
zunanjih projektov. Isti račun štejemo enkrat. Izpustimo račun vzdrževalca,
bote in spremembe brez povezanega računa. Shranimo le število avtorjev. Podrobnosti preveriš
s primerjavo zapisanih poti in revizij. Merila GitHub Linguist so ločena.

Vsak ponedeljek ob 06:23 UTC se v GitHub Actions pripravi
[tedensko poročilo](https://github.com/zannx/ArcticC/actions/workflows/linguist-usage.yml).
Spremembe primerja z zadnjim posnetkom v repozitoriju. Ločeno poišče tudi
javne projekte zunaj računa `zannx`. Rezultati se prekrivajo, zato jih ne
seštevaj. Če GitHub omeji iskanje po kodi, poročilo posebej prikaže
delni pregled datotek v največ 50 javnih repozitorijih na poizvedbo,
ki ArcticC omenjajo v imenu, opisu ali datoteki README.
Pomišljaj v povzetku pomeni, da podatek ni znan. Pred vključitvijo
projekta preveri avtorstvo, izvor kode in licenco.
