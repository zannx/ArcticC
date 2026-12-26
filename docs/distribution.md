# Install ArcticC

To try the language without installing anything, open the
[Playground](https://zannx.github.io/ArcticC/). For local development,
choose one installation method so that `arcticc` always runs the intended version.

## Download a ready-to-run archive

Open the [latest GitHub release](https://github.com/zannx/ArcticC/releases/latest).
Choose the archive for your system and verify its SHA-256 against `SHA256SUMS`.
Install the appropriate [.NET 10 runtime](https://dotnet.microsoft.com/download/dotnet/10.0)
and extract the archive to a new folder. From that folder, check the version.

| System | Archive ending | Runtime | Command |
| --- | --- | --- | --- |
| Windows x64 | `win-x64.zip` | .NET 10 Desktop Runtime | `.\arcticc.exe --version` in PowerShell |
| Linux x64 | `linux-x64.tar.gz` | .NET 10 Runtime | `./arcticc --version` |

Add the folder containing the executable to your `PATH` to use `arcticc`
from any project. Open a new terminal and try the [first program](getting-started.md).
On macOS, use the Homebrew tap below.

## Package managers

The commands below become available as each channel publishes. A GitHub release
alone does not register a package with any of the three services. If your
channel does not yet list the version you need, use a GitHub archive or the
[local .NET tool package](#use-the-github-package-while-channels-are-pending).

| Channel | After publication | Includes |
| --- | --- | --- |
| [WinGet](https://github.com/microsoft/winget-pkgs/tree/master/manifests/z) | `winget install --id zannx.ArcticC --exact --source winget` | Windows x64 CLI and IDE, with the .NET 10 Desktop Runtime dependency |
| [Homebrew tap](https://github.com/zannx/homebrew-arcticc) | `brew install zannx/arcticc/arcticc` | CLI with Homebrew's `dotnet@10` |
| [NuGet.org](https://www.nuget.org/packages/ArcticC) | `dotnet tool install --global ArcticC --version 2.2.1` | CLI for the .NET 10 SDK |

After installation, run `arcticc --version`. WinGet also creates the
`arcticc-ide` command. Homebrew can ask you to review and trust a custom
formula. On macOS, use the managed interpreter and project commands.
Bundled native compilation and `run --safe` target supported Linux and Windows
x64 environments. Check the [execution limits](release-2.1.md) before running unfamiliar code.

To update an existing install, use `winget upgrade --id zannx.ArcticC --exact`,
`brew upgrade zannx/arcticc/arcticc` or
`dotnet tool update --global ArcticC --version 2.2.1` for the channel you chose.

## Use the GitHub package while channels are pending

Download `ArcticC.2.2.1.nupkg` from the
[2.2.1 release](https://github.com/zannx/ArcticC/releases/tag/v2.2.1). Verify the SHA-256 against the release's `SHA256SUMS`.
With the .NET 10 SDK, open its containing directory and run
`dotnet tool install --global ArcticC --version 2.2.1 --source .`.
Use `update` in place of `install` for an existing .NET tool. From a development
checkout, use `dotnet run --project ArcticC -- --version` without changing
the installed CLI.

## Prepare and test a release

The release script runs [prepare.py](../distribution/prepare.py) after
creating the final archives and checksums. To reproduce the output independently
with Python 3.10+ and the .NET 10 SDK, from the repository root run

```sh
python -B -m unittest discover -s distribution -p 'test_*.py'
python -B distribution/prepare.py --assets artifacts/release/assets --out artifacts/submissions
python -B distribution/verify_tool.py --package artifacts/release/assets/ArcticC.2.2.1.nupkg --native
```

Choose the actual release directory and a fresh output directory. Both scripts
default to the version in the CLI project. To replay a previous release,
supply `--version 2.1.0` to both and adjust the package filename.
`prepare.py` compares the Windows ZIP and .NET package with the supplied
checksums, validates archive entries and tool metadata, then writes WinGet
manifests, a Homebrew formula and `distribution.json` for the same release.
Obtain the checksums from a trusted source. They verify the bytes and do
not establish the publisher's identity.

`verify_tool.py` executes the supplied package. Use only a trusted build.
It installs in a temporary tool directory from a private local feed, tests the
version and a program that prints 42, then removes the directory. Include
`--native` to check the embedded compiler on Windows or Linux x64. Omit
that flag for a managed-only installation.

## Submit to WinGet

From PowerShell on Windows run

```powershell
winget validate --manifest artifacts/submissions/winget-pkgs/manifests/z/zannx/ArcticC/2.2.1
```

Check the [Desktop Runtime package](https://github.com/microsoft/winget-pkgs/tree/master/manifests/m/Microsoft/DotNet/DesktopRuntime/10)
separately. After the stable GitHub release is public, test the manifest
on a disposable Windows x64 machine with local manifest support. Check both
commands and uninstall the package. Submit the generated `manifests/` tree
in a pull request against [microsoft/winget-pkgs](https://learn.microsoft.com/windows/package-manager/package/winget-validation).
The WinGet maintainers validate and accept the submission.

## Publish the Homebrew tap

The formula uses the exact GitHub release tool package and SHA-256.
It uses `unzip` at install time to extract the .NET tool files from the
`.nupkg` archive. The installed wrapper calls the `dotnet@10` executable
under its own `libexec` directory and forwards the user's arguments.
Create a [public tap](https://docs.brew.sh/How-to-Create-and-Maintain-a-Tap)
named `zannx/homebrew-arcticc` on first publication. Review and copy
`homebrew-arcticc/Formula/arcticc.rb` from the submissions into the tap's
`Formula/` directory. After publication test with `brew install zannx/arcticc/arcticc`
and `brew test zannx/arcticc/arcticc`. Keep the old formula commit available
for rollback. No Homebrew core submission is required for a project tap.

## Publish to NuGet.org

The [distribution workflow](../.github/workflows/distribution.yml) runs only
on manual dispatch from `zannx/ArcticC` on `master`. Run it directly after
publishing the matching stable GitHub release. The tag must still point to
that commit. Leave **Publish this checked GitHub release to NuGet.org**
unchecked for a rehearsal. The workflow verifies the downloaded release,
tests the tool on Linux x64, uploads a GitHub Actions artifact called
`distribution` and tests the generated formula on macOS using a local tap.

For an actual NuGet submission, first confirm the package ID is available
or owned by the intended publisher. An empty public search cannot reserve
the name. See [NuGet package publication](https://learn.microsoft.com/nuget/nuget-org/publish-a-package)
and [trusted publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing).

1. Configure a GitHub environment named `nuget` with release reviewers
   and a deployment branch rule for `master`. Set its `NUGET_USER` variable
   to the NuGet.org username of the publisher.
2. On NuGet.org, configure a GitHub trusted publishing policy for owner
   `zannx`, repository `ArcticC`, workflow `distribution.yml` and environment
   `nuget`. Scope it to the `ArcticC` package ID. Permit new packages for the
   first publication and new versions for updates.
3. Review the release, dispatch with publication selected and approve the
   environment deployment. The publish job downloads only the checked package,
   verifies its digest again and uses a short-lived credential from
   [NuGet/login](https://github.com/NuGet/login). The final step supplies the
   temporary API key to the .NET SDK. No persistent API key is required.
4. Verify the package owner, README, license and version on NuGet.org after
   indexing, then test the user install command in a clean environment.
   NuGet package versions cannot be overwritten. Use a new version for fixes.
