# Set up YARG.Core publishing on NuGet.org

This is a one-time task for a NuGet maintainer and a GitHub administrator.
Contributors can build and test packages locally without either permission.
The standalone YARG.Core mirror needs no publishing credentials.

## 1. Choose the package owner

The project maintainers should decide which NuGet.org account will own
`YARG.Core` before the first upload. Prefer a project-controlled
[NuGet organization](https://learn.microsoft.com/en-us/nuget/nuget-org/organizations-on-nuget-org).
If needed, use **Manage Organizations → Add new organization** on NuGet.org
and invite the maintainer who will set up publishing. GitHub organization
membership does not grant NuGet access.

Check [YARG.Core on NuGet.org](https://www.nuget.org/packages/YARG.Core).
If it already exists, confirm the intended owner has publishing rights.
If the ID belongs to someone else, resolve ownership before enabling the jobs.
A missing listing alone does not guarantee the ID is available.

## 2. Create two NuGet policies

An active member of the chosen NuGet organization should sign in to
[NuGet.org](https://www.nuget.org/), open the profile menu, select
**Trusted Publishing** and create a GitHub policy for each row below.
Select the agreed NuGet package owner for both policies. The GitHub
repository owner is a separate field. Enter only the workflow filename.

| Channel | GitHub repository owner | Repository | Workflow file | Environment |
| --- | --- | --- | --- | --- |
| Stable | `YARC-Official` | `YARG` | `core-nuget.yml` | `nuget` |
| Nightly | `YARC-Official` | `YARG-BleedingEdge` | `nightly-builder.yml` | `nuget` |

Save each policy. Give the GitHub administrator the NuGet profile username
used to create it. No password or API key needs to be shared.

[NuGet's policy scope](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
covers all packages owned by the selected owner. Review that scope before
trusting either workflow. If NuGet marks a policy temporarily active, first
use it within seven days or restart its activation window before publishing.
Check each policy separately since stable releases may be weeks apart.

## 3. Configure GitHub environments

A repository administrator should open **Settings → Environments** in
[both YARG](https://github.com/YARC-Official/YARG/settings/environments)
and [YARG-BleedingEdge](https://github.com/YARC-Official/YARG-BleedingEdge/settings/environments).
Repeat the following steps in each repository.

1. Open `nuget` or choose **New environment**, enter `nuget` and select
   **Configure environment**.
2. Under **Deployment branches and tags**, choose **Selected branches and tags**.
   In YARG, add a **Tag** rule for `v*`. In YARG-BleedingEdge, add a
   **Branch** rule for `main`. Remove any broader rules from this dedicated
   environment. Protect release tags and the main branch in repository rules.
3. Under **Environment secrets**, choose **Add environment secret**. Name it
   `NUGET_USER` and enter the publishing maintainer's NuGet profile username.
   Use the username from step 2, not an email address or API key.
4. Save the settings. Optional reviewers can approve stable releases.
   Requiring reviewers on the nightly environment pauses each nightly upload.

The workflows already request GitHub's OIDC token and use
[NuGet/login](https://github.com/NuGet/login) to obtain a short-lived key.
See [GitHub's environment guide](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments)
for the required permissions and deployment rules.

## 4. Verify the first publication

Merge the [Core migration and packaging scripts](core-mirror.md) into YARG
`dev` before enabling the nightly workflow. The first successful game nightly
will attempt a public prerelease. A stable upload requires a published YARG
release whose tagged revision includes the stable workflow and scripts.

- In GitHub Actions, check **Automatic Nightly Builder → publish-core** or
  **YARG.Core NuGet → publish**. Confirm both the login and push succeeded.
- Once NuGet indexes the package, verify its owner, version and source commit.
  For example, nightly `b4491` following stable `v0.15.0` maps to
  `0.15.1-nightly.4491`. Enable prereleases when checking the listing.
- If login fails, compare the policy row, environment, username and activation
  status. If the policy creator leaves the organization, have another active
  member check or replace the policies and update both environment secrets.
- Before retrying a failed job, check whether that version already uploaded.
  NuGet versions are immutable. If absent, re-run the failed jobs in the
  original workflow run to keep the same game revision.
