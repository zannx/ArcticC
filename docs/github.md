# Publish to GitHub

ArcticC CLI 1.3 adds a guided way to create a **new** repository under your own GitHub account. Start with a single program or a tested project. No repository is created on page load. A private repository is the default.

## Try it locally

Install [ArcticC CLI 1.4.0](https://github.com/zannx/ArcticC/releases/tag/v1.4.0) or build this checkout with .NET 10 using `dotnet build ArcticC/ArcticC.csproj -c Release`. From the checkout, you can replace `arcticc` in the examples with `dotnet ArcticC/bin/Release/net10.0/ArcticC.dll`. Dry runs work without GitHub or a login.

```sh
arcticc github my-puzzle --starter game --template --dry-run
arcticc github my-program --file main.arcticc --dry-run
```

For a real upload, install [GitHub CLI](https://cli.github.com/) as `gh` on your PATH, then run `gh auth login --hostname github.com`. Use an account that can create repositories. Starters include an Actions workflow. If your login lacks workflow access, review and grant it with `gh auth refresh --hostname github.com --scopes workflow` before creating the repository.

With CLI 1.6, use `arcticc github my-trip --starter modular --dry-run` to
preview a new multi-file starter and its workflow. To transfer an edited
Playground project, download the source ZIP and review it locally. The
Playground pairing dialog transfers one program at a time.

## Send one Playground program

1. Run your own program in the editor. Choose **Publish to GitHub** and review the snapshot of `main.arcticc`. Remove private data, keys and code you cannot share. Only the editor text is included. Standard input, output, lesson progress and other files stay in the browser.
2. Choose a new name of 1–80 ASCII letters, digits, underscores or hyphens, beginning with a letter or digit. Leave **Make public** unchecked unless everyone should be able to read it.
3. Copy the generated command and run it on the same computer. To rehearse, append `--dry-run` before running it.

```sh
arcticc github my-program --playground
```

4. Paste the temporary pairing code from that terminal into the dialog and choose **Send to local CLI**. Keep the code private. Never enter your GitHub credentials in the Playground.
5. Check the account, visibility and program in the terminal. Type the exact `owner/name` shown to create the repository. Press Enter to cancel. A successful transfer to the CLI still requires this final confirmation for a live upload.

The listener runs on IPv4 loopback for up to three minutes and accepts one UTF-8 program of up to 32768 UTF-16 code units. The code is tied to the repository name and visibility. After changing either, run the new command. The source is never executed by the publishing command. Terminal control characters are displayed as escapes.

Only the [official Playground](https://arcticc-playground.clean-gecko-7746.chatgpt.site/) and development pages served on the loopback host with an explicit HTTP port can pair. Some browsers or site policies block local connections. Download `main.arcticc` and run the following command from its directory instead.

```sh
arcticc github my-program --file main.arcticc
```

Single-file publishing adds no license, dependencies or CI. If your program imports local modules, use a project with Git and include the modules yourself.

## Share a starter

On the Projects page choose **Start a project**. Pick a game, desktop app or microcontroller simulator. You can download a ZIP, create a local folder or publish a fresh copy from the CLI. The ZIP includes the hidden `.github` directory. Extract it before working on it.

```sh
arcticc new desktop my-converter --github
arcticc github my-led --starter microcontroller --template
arcticc github my-ice --starter game --template --public
```

The first command creates local files only. The other two publish the built-in starter from the installed CLI after confirmation. The `--template` flag lets others with access reuse it through **Use this template** on GitHub. To share edits to an existing folder, inspect and commit the files using Git. See [Project templates](templates.md).

## If creation stops

The CLI asks GitHub to create a repository with an initial README. It checks the new repository and the initial commit, then uploads all selected files in one commit tied to that revision. An existing repository is never selected for updates. If the second step fails, the new repository may contain just the initial README. Check the reported URL before retrying. Nothing is deleted automatically.

Publish projects you actually maintain. For a useful independent project, add documentation, real tests and a suitable license before submitting it for catalogue review. A generated template alone does not demonstrate adoption.
