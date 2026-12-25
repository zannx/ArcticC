# ArcticC 1.3.0 development preview

This branch prepares the next CLI, Windows IDE and Playground. Use a local
build to try the changes. The public 1.2.0 CLI can run the teaching projects
and starter tests. The new GitHub commands require the 1.3 CLI.

## Build and share

- Add `--github` to [arcticc new](templates.md) for a game, desktop app or
  microcontroller simulator with strict checks and tests. The project ZIPs
  include the same workflow. The new `--template` option on `arcticc github`
  can create a reusable GitHub template under the author's account.
- [Publish one program](github.md) from the editor with a temporary local
  pairing code or from a file. The CLI shows the files and destination.
  The default is private. GitHub CLI handles authentication. Use
  `--dry-run` for a rehearsal without contacting GitHub.
- Search the [app and game catalogue](../community/SHOWCASE.md) in English
  or Slovenian. Try the maze and button simulator in the browser. The nine
  examples are labelled separately from reviewed outside submissions.

## Teach and compete

- [Classroom materials](education.md) cover a 45-minute school lesson, a
  90-minute university lab and a 60-minute solar relay project. Each has
  English and Slovenian handouts and separate instructor solutions.
- The [contest kit](challenges.md#team-contest) supplies three tasks and a
  reproducible round of 12 cases. Pairs run their own code. Organizers
  score anonymous answer files offline without executing submitted code.

## Track independent usage

[Weekly observations](ecosystem.md) compare reviewed repositories with
the saved inventory and search separately for public usage outside the
maintainer account. Results include missing-data flags. A maintainer
reviews candidates before adding them to the directory. No metric implies
automatic acceptance by GitHub Linguist.

## Validation and rollout

1. Build the Release CLI and IDE with .NET 10. Run the managed suite, the
   community and Linguist tests and the [site checks](../playground/README.md#check-and-deploy).
2. Exercise an intentionally chosen new private repository with an authorized
   GitHub login before relying on live uploads. Verify access settings and
   the starter workflow. Local tests simulate GitHub writes.
3. After review and merge, publish the CLI and the matching static site.
   Test loopback access from the deployed site and confirm the file fallback.
   Inspect the first GitHub Actions usage report on the default branch.
4. Share the guides with interested educators and participants. Only list
   real projects submitted for review. The release creates no demonstration
   repositories and submits no Linguist proposal.
