# Developing YARG.Core

Make Core changes in `YARG.Core/` on YARG's `dev` branch. Game and library
changes can share a pull request. Unity loads the local package at
`YARG.Core/YARG.Core`. For library-only work, open `YARG.Core/YARG.Core.sln`
or run `dotnet test YARG.Core/YARG.Core.sln` with the .NET 10 SDK.

## Updating an existing clone

Close Unity before updating. If you're still on a revision with the submodule,
check `git -C YARG.Core status` and save any local work, including unpushed
commits and ignored files you want to keep. Move the old submodule checkout
outside the game directory as a backup before pulling the migration.
Keep the original Git metadata under `.git/modules/`. A fresh clone is
also an option if you need to keep working on pre-migration branches.

After updating, `git -C YARG.Core rev-parse --show-toplevel` should print
the game repository root. A leftover `YARG.Core/.git` file can make Git
and IDEs treat the folder as a separate checkout. Back up the old checkout
before moving that file aside.

## Enabling the mirror

1. Pause merges to YARC-Official/YARG.Core. Check that its master tip matches
   the imported commit in `scripts/mirror-core.sh`. If it advanced, bring
   those changes into YARG and update the expected commit before enabling sync.
2. Create a dedicated SSH key pair. Add the public key as a write-enabled
   deploy key on YARC-Official/YARG.Core. Store the private key as the
   `YARG_CORE_DEPLOY_KEY` Actions secret on YARC-Official/YARG.
3. Restrict updates to Core's master branch to the mirror where repository
   rules allow it. Ensure the deploy key can push directly. Keep force pushes
   disabled. Redirect open Core pull requests to YARG.
4. Merge the migration into YARG's dev branch. Check the YARG.Core workflow
   and compare `git rev-parse HEAD:YARG.Core` in the published game revision
   with `git rev-parse HEAD^{tree}` in the corresponding standalone checkout.

Each push to dev runs Core tests. After they pass, the workflow publishes
the latest changed Core tree as one commit on master. Existing Core history
and tags stay intact. A game-only push can retry a missed export. Identical
trees and superseded runs are skipped. The workflow never imports from
the mirror or force-pushes. It stops on an unexpected destination commit.
Review that commit, port any wanted changes to YARG, and update the allowed
base in the script through review before retrying.

Files under `YARG.Core/.github/workflows/` run in the standalone repository
after publication. Review changes to those files as CI changes.
