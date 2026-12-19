#!/usr/bin/env bash
set -euo pipefail

# A delayed run or a retry must never roll the mirror back.
source_commit=$(git rev-parse HEAD)
latest=$(git ls-remote --exit-code origin refs/heads/dev | cut -f1)
if [[ "$source_commit" != "$latest" ]]; then
    echo "Skipping superseded YARG commit $source_commit"
    exit 0
fi

tree=$(git rev-parse HEAD:YARG.Core)
[[ $(git cat-file -t "$tree") == tree ]]
cd mirror
parent=$(git rev-parse HEAD)
if [[ $(git rev-parse HEAD^{tree}) == "$tree" ]]; then
    echo "YARG.Core is up to date"
    exit 0
fi

# Only extend the original submodule pin or one of our own exports.
if [[ "$parent" != 143cf57c6fb639fd527365c7440d9d27d3cbda94 ]] &&
    ! git log -1 --format=%s | grep -Eq '^Mirror YARC-Official/YARG@[0-9a-f]{40}$'; then
    echo "Unexpected YARG.Core master commit $parent. Reconcile it in YARG first." >&2
    exit 1
fi

# Copy only the committed Core tree. This excludes generated files, checkout
# filters and the parent repository's history.
git -C .. pack-objects --stdout --revs <<< "$tree" | git unpack-objects -q
git config user.name 'github-actions[bot]'
git config user.email '41898282+github-actions[bot]@users.noreply.github.com'
commit=$(git commit-tree "$tree" -p "$parent" -m "Mirror YARC-Official/YARG@$source_commit")
git push origin "$commit:refs/heads/master"
