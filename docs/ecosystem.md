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

## Kako beremo podatke

Prikaz je posnetek pregledanih javnih repozitorijev na navedeni datum.
Štejemo datoteke, tudi teste in primere. Število neodvisnih razvijalcev
ocenimo po različnih osebnih računih avtorjev sprememb na pregledanih poteh
zunanjih projektov. Isti račun štejemo enkrat. Izpustimo račun vzdrževalca,
bote in spremembe brez povezanega računa. Shranimo le število avtorjev. Podrobnosti preveriš
s primerjavo zapisanih poti in revizij. Merila GitHub Linguist so ločena.
