#!/usr/bin/env bash
set -euo pipefail

# Release builds receive the published tag. Development builds receive the
# latest stable tag and sort between that release and the next patch.
tag=${1:?Expected a YARG release tag}
if [[ ! "$tag" =~ ^v(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)$ ]]; then
    echo "Expected a stable YARG tag like v0.15.0, got $tag" >&2
    exit 1
fi

next="${BASH_REMATCH[1]}.${BASH_REMATCH[2]}.$((BASH_REMATCH[3] + 1))"
case "$GITHUB_EVENT_NAME" in
    release) echo "${tag#v}" ;;
    push) echo "$next-nightly.$(date -u +%Y%m%d).$GITHUB_RUN_NUMBER" ;;
    pull_request) echo "$next-pr.${PR_NUMBER:?}.$GITHUB_RUN_NUMBER" ;;
    *) echo "Unsupported event: $GITHUB_EVENT_NAME" >&2; exit 1 ;;
esac
