#!/usr/bin/env bash
# Run only against a fresh, disposable, full clone. No commit, push or PR.
set -euo pipefail

if [[ $# != 1 && $# != 2 ]]; then
    echo "Usage: bash verify-upstream.sh /path/to/clean-linguist [new-patch-file]" >&2
    exit 2
fi
kit=$(cd "$(dirname "$0")" && pwd -P)
patch=
if [[ $# == 2 ]]; then
    patch=$(realpath -m "$2")
    [[ ! -e "$patch" && ! -L "$patch" ]] || { echo "Patch already exists" >&2; exit 2; }
fi
cd "$1"
upstream=ebda35ed17a8c60935e25f0a9845507b1417e479
grammar=https://github.com/zannx/ArcticC-Grammar
revision=be953d9183b2bf49d582792acc7c0404438a9935
source_dir=vendor/grammars/ArcticC-Grammar
license=vendor/licenses/git_submodule/ArcticC-Grammar.dep.yml

[[ $(git rev-parse --show-toplevel) == "$(pwd -P)" &&
   $(git rev-parse HEAD) == "$upstream" &&
   $(git rev-parse --is-shallow-repository) == false &&
   -z $(git status --porcelain --untracked-files=all) ]] ||
   { echo "Expected a clean, full checkout at $upstream" >&2; exit 1; }
[[ $(git ls-remote "$grammar.git" HEAD | cut -f1) == "$revision" ]] ||
   { echo "Grammar changed. Review it and update the pin." >&2; exit 1; }
docker info >/dev/null
bundle check
bundle exec rake compile

# Both test fixtures are outside main in some clones.
git fetch --quiet --no-tags https://github.com/github-linguist/linguist.git 01d6b9c637a7a6581fe456c600725b68f355b295 72a89fc9dcd3585250056ab591f9d7e2411d5fa1
python3 -B "$kit/stage.py" . --apply
script/add-grammar "$grammar"
[[ $(git -C "$source_dir" rev-parse HEAD) == "$revision" ]]
grep -Fx "version: $revision" "$license"
grep -Fx 'license: mit' "$license"
grep -Fx -- '- source.arcticc' grammars.yml
bundle exec licensed status -c vendor/licenses/config.yml

# The upstream installer prunes cache files for uninitialized submodules.
# Only restore those tracked records from this initially pristine checkout.
git ls-files -d -z -- vendor/licenses/git_submodule |
    xargs -0 -r git restore --source=HEAD --worktree --
git submodule update --init --depth=1 vendor/CodeMirror
script/update-ids
script/update-ids --check
bundle exec rake samples
bundle exec ruby -Ilib -rlinguist -e '
  Dir["samples/ArcticC/*.arcticc"].each do |path|
    language = Linguist.detect(Linguist::FileBlob.new(path))
    abort path unless language&.name == "ArcticC" && language.tm_scope == "source.arcticc"
    puts [path, language.name, language.language_id, language.tm_scope].join(" ")
  end'

tmp=$(mktemp -d)
trap 'rm -f -- "$tmp/focused" "$tmp/expected" "$tmp/index" "$tmp/index.lock"; rmdir "$tmp"' EXIT
# Without --test the classifier can return success even when a file is wrong.
bundle exec script/cross-validation --all --extensions=.arcticc | LC_ALL=C sort > "$tmp/focused"
printf '%s GOOD\n' samples/ArcticC/*.arcticc | sed 's|^samples/||' | LC_ALL=C sort > "$tmp/expected"
diff -u "$tmp/expected" "$tmp/focused"
cat "$tmp/focused"
bundle exec rake test
bundle exec script/cross-validation --test

# Include the submodule and new samples without staging anything else.
export GIT_INDEX_FILE="$tmp/index"
git read-tree HEAD
git add -- .gitmodules grammars.yml lib/linguist/languages.yml test/test_blob.rb \
    vendor/README.md samples/ArcticC "$license"
git update-index --add --cacheinfo "160000,$revision,$source_dir"
git diff --cached --check HEAD
git diff --cached --stat HEAD
if [[ -n "$patch" ]]; then
    (set -C; git diff --cached --binary HEAD > "$patch")
    echo "Saved local review patch to $patch"
fi
