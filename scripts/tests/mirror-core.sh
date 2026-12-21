#!/usr/bin/env bash
set -euo pipefail

script=$(cd "$(dirname "$0")/.." && pwd)/mirror-core.sh
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
export GIT_CONFIG_GLOBAL=/dev/null GIT_CONFIG_NOSYSTEM=1
export GIT_AUTHOR_NAME=Test GIT_AUTHOR_EMAIL=test@example.org
export GIT_COMMITTER_NAME=Test GIT_COMMITTER_EMAIL=test@example.org

git init -q -b dev "$tmp/game"
cd "$tmp/game"
git remote add origin .
mkdir YARG.Core
echo original > YARG.Core/file
echo game > game.txt
git add .
git commit -qm initial

# Seed a standalone mirror with an earlier export and unrelated history.
git init -q --bare -b master "$tmp/remote"
git clone -q "$tmp/remote" mirror
git -C mirror commit -q --allow-empty -m "Mirror YARC-Official/YARG@$(git rev-parse HEAD)"
git -C mirror push -q origin HEAD:master

destination() { git --git-dir="$tmp/remote" "$@"; }
publish() {
    local parent
    parent=$(destination rev-parse master)
    bash "$script"
    test "$(destination rev-parse master^)" = "$parent"
    test "$(destination rev-parse master^{tree})" = "$(git rev-parse HEAD:YARG.Core)"
    test "$(destination log -1 --format=%s)" = "Mirror YARC-Official/YARG@$(git rev-parse HEAD)"
    git -C mirror pull -q --ff-only
}

publish
echo modified > YARG.Core/file
mkdir YARG.Core/subdir
echo added > YARG.Core/subdir/added
git add YARG.Core
git commit -qm update
echo untracked > YARG.Core/generated
publish
git rm -q YARG.Core/file
git commit -qm deletion
publish

published=$(destination rev-parse master)
echo changed >> game.txt
git commit -qam game-only
bash "$script"
test "$(destination rev-parse master)" = "$published"
git checkout -q --detach HEAD~2
bash "$script"
test "$(destination rev-parse master)" = "$published"
git checkout -q dev

# Refuse a non-mirror commit both on a fresh checkout and in a push race.
echo new > YARG.Core/subdir/added
git commit -qam next
git -C mirror commit -q --allow-empty -m downstream
git -C mirror push -q origin HEAD:master
unexpected=$(destination rev-parse master)
if bash "$script" 2>"$tmp/error"; then exit 1; fi
grep -q 'Unexpected YARG.Core master commit' "$tmp/error"
git -C mirror checkout -q --detach "$published"
if bash "$script" 2>"$tmp/error"; then exit 1; fi
grep -q 'rejected' "$tmp/error"
test "$(destination rev-parse master)" = "$unexpected"
destination fsck --full
