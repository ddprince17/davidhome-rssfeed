# Contributing to davidhome-rssfeed

Open a GitHub pull request against `main` with a description of the change and the tests you ran. Maintainers review pull requests before merging.

## Local verification

Use a full Git checkout, the .NET 10 SDK, and the .NET and ASP.NET Core runtimes for both 8 and 10. Run these commands from the repository root.

```bash
dotnet restore DavidHome.RssFeed.sln --locked-mode
dotnet build DavidHome.RssFeed.sln -c Release --no-restore
DOTNET_ROLL_FORWARD=LatestPatch dotnet test tests/DavidHome.RssFeed.Tests/DavidHome.RssFeed.Tests.csproj \
  -c Release --no-build --no-restore --logger "trx;LogFilePrefix=cms-adapters" --results-directory TestResults
dotnet pack DavidHome.RssFeed.sln -c Release --no-build --no-restore -o out
```

For the browser checks, use Linux x64 with Docker and Node.js 22 or newer. The runner starts disposable SQL Server and Azurite containers and exercises each site in Chromium and Firefox. On a clean runner, install the Playwright system dependencies first. [Alloy browser prerequisites and scenarios](tests/Alloy/README.md)

```bash
npm ci --prefix tests/Alloy/browser
tests/Alloy/browser/node_modules/.bin/playwright install-deps chromium firefox
bash tests/Alloy/run.sh 12
bash tests/Alloy/run.sh 13
```

## GitHub Actions and publication

Pull requests and branch pushes run the unit suite, both Alloy browser jobs, and a check that all nine packages share the GitVersion version. Actions retains the NuGet packages and TRX results for seven days. [CI and release workflow](.github/workflows/ci.yml)

Every successful branch push publishes the tested packages to NuGet.org, including prereleases from development branches. Before the first publish, set `NUGET_ORG_API_KEY` as a repository Actions secret or a secret in the `production` environment. The key needs push access to all nine package IDs. GitHub creates `production` when the job first references it if the environment does not yet exist. Create it in advance to configure an environment secret or deployment protections before the first run. [Managing deployment environments](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments)

On a successful default-branch push, publication is followed by a GitHub Release named `Release <MajorMinorPatch>`, using that GitVersion tag, the triggering commit, and the contents of `CHANGELOG`. Tag pushes are excluded from the workflow. Rerunning a partially completed publication skips package versions already uploaded. A release retry accepts an existing matching release and fails if its tag belongs to a different commit.
