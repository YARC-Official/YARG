# Developing YARG.Core

Make Core changes in `YARG.Core/` on YARG's `dev` branch. Game and library
changes can share a pull request. Unity loads the local package at
`YARG.Core/YARG.Core`. For library-only work, open `YARG.Core/YARG.Core.sln`
or run `dotnet test YARG.Core/YARG.Core.sln` with the .NET 10 SDK.

## Updating an existing clone

YARG now tracks the files in `YARG.Core/` directly. New clones need no
submodule setup. Existing clones need a one-time update **before pulling
this change**. Close Unity and start from the root of a clean YARG checkout
on the old `dev` branch.

1. Run `git status` and `git -C YARG.Core status`. Save local work first.
   Push or back up any Core commits you want to keep, including detached
   commits. Copy out ignored files you care about. Deinitializing removes
   the submodule working directory, including ignored files.
2. If you initialized the submodule, run `git submodule deinit -- YARG.Core`.
   If Git refuses, stop and save the reported changes. Do not force it.
3. Run `git pull --ff-only upstream dev` (use `origin` if it points directly
   to YARC-Official/YARG). If your branch has diverged, integrate that work
   separately or start from a fresh clone.
4. Run `git -C YARG.Core rev-parse --show-toplevel`. It should print the
   YARG root. Reopen Unity. The local package path has not changed.

If you already pulled and Git reports conflicts or still treats Core as a
separate repository, keep that checkout intact and clone YARG's `dev`
branch into a new directory. Use separate checkouts for older game branches
that still use a submodule.

### Open pull requests

Submit new Core changes to YARG's `dev` branch. For an existing Core PR,
create a branch from updated YARG dev. To port a linear series of commits,
run these commands from the new YARG root, replacing the path and branch
with your own. Here `upstream/master` is the original Core base.

```sh
git switch -c port-core-change
git -C ../YARG.Core format-patch --stdout upstream/master..my-core-branch > ../core-change.patch
git am --directory=YARG.Core ../core-change.patch
dotnet test YARG.Core/YARG.Core.sln
```

Check the diff, include any related game edits, and link the original Core
PR in the new YARG PR so reviewers can find earlier discussion. Drop any
old submodule pointer update when porting the game changes.

### Tools that read the Core revision

The SHA at `YARG.Core` changes from a standalone commit ID to a directory
tree ID. For an exact game revision, extract `git archive <game-ref>:YARG.Core`
from a YARG clone. To find an equivalent snapshot in a full mirror clone,
compare that tree ID with the first column of `git log --format="%T %H"`.
Some intermediate game revisions may have no corresponding mirror commit.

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

The first export removes the standalone workflow files. The manual
STB2CSharp build now lives in YARG. After the export, a Core administrator
should select **Settings → Actions → General → Disable actions** and save.
This also prevents workflows on older branches from running. The mirror
push runs entirely in YARG.

## NuGet distribution

From the YARG root, run `bash scripts/pack-core.sh 0.15.1-nightly.20261216.1` with the
.NET 10 SDK to build a local example. The script uses the native binaries
from YARG, installs the package in a temporary app and decodes a PNG.
Use a supported native platform listed in [the package README](../YARG.Core/NUGET.md).
The resulting package is under `YARG.Core/.artifacts/packages/`.

For the first release, configure [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
for `YARC-Official/YARG`, workflow `core-nuget.yml`, environment `nuget`.
Set the environment secret `NUGET_USER` to the relevant NuGet username.
Allow the protected `dev` branch and protected `v*` release tags to deploy
to this environment. Required reviewers would also pause nightly publishes.

| Event | Example with v0.15.0 as the latest stable release | Destination |
| --- | --- | --- |
| PR touching Core, native image binaries or packaging | `0.15.1-pr.1855.42` | Actions artifact only |
| Push to dev changing Core or native image binaries | `0.15.1-nightly.20261216.43` | NuGet.org |
| Stable YARG release published with tag v0.16.0 | `0.16.0` | NuGet.org |

Development versions use the next patch after GitHub's latest stable YARG
release. The final number is the workflow run number. Nightlies use the
UTC build date and run on each qualifying push, with no daily schedule.
Stable packages use the released tag's source and version, even if Core
has not changed. Drafts, GitHub prereleases and tag pushes alone do not
publish packages. The workflow does not backfill existing releases.

Install the latest stable version with `dotnet add package YARG.Core`, or
include development builds with `dotnet add package YARG.Core --prerelease`.
