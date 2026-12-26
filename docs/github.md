# Publish to GitHub

ArcticC can create a **new** repository under your GitHub account. The default visibility is private. Previewing a project in the IDE works offline.

## Publish a saved project from the Windows IDE

1. In ArcticC IDE 2.2, open the project containing `arcticc.json` and save changes with **Ctrl+Shift+S**. Right-click the project root in **Raziskovalec** and choose **Objavi projekt na GitHubu**. The command is also in the **Ctrl+Shift+P** palette.
2. Check the folder shown at the top. Click a file to read its saved contents. Tick its checkbox or press Space to include it. Select `arcticc.json`, your `.arcticc` entry file, modules, tests and any layouts you need. Check the list for missing dependencies and sensitive data. **Zapri** ends the offline preview without sending anything.
3. For a live upload, install [GitHub CLI](https://cli.github.com/) on PATH and sign in using `gh auth login --hostname github.com`. Choose a new name. Leave **Javni dostop za vse** unchecked for a private repository. For a public project, you may also select **Dodaj temo arcticc** to help others find your work. Both options are off by default.
4. Choose **Preveri račun** to check your active GitHub account. Verify the destination and visibility. Type the exact `account/name` shown and choose **Ustvari in objavi**. Changing the name, audience, topic or selection resets confirmation. The IDE verifies the account again and uploads exactly the selected snapshot. Copy the resulting URL from the confirmation field.

The optional [repository topic](https://docs.github.com/en/rest/repos/repos#replace-all-repository-topics) is added after the project commit. If the IDE cannot confirm the topic, use the displayed repository URL to check it. Your project is already published.

Reopen the dialog to pick up changes made on disk. Neither preview nor upload runs your code. The IDE reads saved UTF-8 `.arcticc` and `.arcticui` files, plus root `arcticc.json`, `arcticc.lock.json`, `README.md`, `LICENSE` and `LICENSING.md`. It omits linked and hidden entries, nested Git repositories, build and package directories, and other file types such as images, disk files and workflows. Add any required assets separately using Git. The preview supports up to 256 files, 512 KiB per file and 4 MiB total.

**Ignore rules.** Projects without a `.gitignore` need no Git installation for preview. If there are rules, install Git on PATH. The IDE runs [Git's ignore check](https://git-scm.com/docs/git-check-ignore) locally before reading project file contents. It applies `.gitignore` files from the project root and its subfolders, including negation patterns, even for files tracked by the original repository. Ignored files cannot be selected. The preview stops if the check fails. The original repository's configuration, history, hooks, index, parent folders and personal global exclusions are outside this check. The rules themselves are not uploaded.

**Review each selection.** The IDE excludes files matching some common private key headers and GitHub token formats. Other secrets such as passwords and connection strings may still be present. No license or workflow is automatically added.

## Try it locally

Install the [latest ArcticC CLI](https://github.com/zannx/ArcticC/releases/latest) or build this checkout with .NET 10 using `dotnet build ArcticC/ArcticC.csproj -c Release`. From the checkout, you can replace `arcticc` in the examples with `dotnet ArcticC/bin/Release/net10.0/ArcticC.dll`. Dry runs work without GitHub or a login.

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

Enter the pairing code only at the [official Playground](https://zannx.github.io/ArcticC/) or in your own local build. The CLI accepts the exact origin `https://zannx.github.io` and loopback HTTP origins with an explicit port. All project pages on that account share the same origin, so check the `/ArcticC/` path before pasting the code.

The published 2.2.0 CLI predates the move to GitHub Pages. With that version, or if your browser blocks local connections, download `main.arcticc` and run the following command from its directory.

```sh
arcticc github my-program --file main.arcticc
```

Single-file publishing adds no license, dependencies or CI. For local imports, open a project in the IDE and include those modules or use Git.

## Share a starter

On the Projects page choose **Start a project**. Pick a game, desktop app or microcontroller simulator. You can download a ZIP, create a local folder or publish a fresh copy from the CLI. The ZIP includes the hidden `.github` directory. Extract it before working on it.

```sh
arcticc new desktop my-converter --github
arcticc github my-led --starter microcontroller --template
arcticc github my-ice --starter game --template --public
```

The first command creates local files only. The other two publish the built-in starter from the installed CLI after confirmation. The `--template` flag lets others with access reuse it through **Use this template** on GitHub. To share edits to an existing folder, inspect and commit the files using Git. See [Project templates](templates.md).

## If creation stops

The IDE and CLI ask GitHub to create a repository with an initial README. They check the new repository and the initial commit, then upload all selected files in one commit tied to that revision. An existing repository is never selected for updates. If the second step fails, the new repository may contain just the initial README. Check the reported URL before retrying. Nothing is deleted automatically.

Publish projects you actually maintain. For a useful independent project, add documentation, real tests and a suitable license before submitting it for catalogue review. A generated template alone does not demonstrate adoption.
