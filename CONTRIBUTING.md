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
python3 tests/packaging/verify.py out
```

The final check compares the restored dependency graphs with the package manifests. Only the CMS adapters may pull in native CMS packages or the JobLogger runtime. Each adapter must bring in its own JobLogger CMS version.

For the browser checks, use Linux x64 with Docker and Node.js 22 or newer. The runner starts disposable SQL Server and Azurite containers and exercises each site in Chromium and Firefox. On a clean runner, install the Playwright system dependencies first. [Alloy browser prerequisites and scenarios](tests/Alloy/README.md)

```bash
npm ci --prefix tests/Alloy/browser
tests/Alloy/browser/node_modules/.bin/playwright install-deps chromium firefox
bash tests/Alloy/run.sh 12
bash tests/Alloy/run.sh 13
```

## GitHub Actions and publication

Pull requests and branch pushes run the unit suite, both Alloy browser jobs, and a check that all nine packages share the GitVersion version. Actions retains the NuGet packages and TRX results for seven days. [CI and release workflow](.github/workflows/ci.yml)

Every successful branch push publishes the tested packages to NuGet.org, including prereleases from development branches. The publish job uses the GitHub `production` environment and exchanges its OIDC token for a short-lived NuGet key immediately before uploading the packages.

Before the first publish, sign in to NuGet.org as `ddprince` and create a GitHub Actions trusted publishing policy with the following settings. [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)

| Policy field | Value |
| --- | --- |
| NuGet package owner | `ddprince` |
| GitHub repository owner | `ddprince17` |
| GitHub repository | `davidhome-rssfeed` |
| Workflow filename | `ci.yml` |
| Environment | `production` |
| Package ID glob | `DavidHome.RssFeed*` |
| Scope | Push new packages and package versions |

The scope covers the first publication of the CMS 12 and CMS 13 adapter IDs and new versions of the seven existing IDs. GitHub creates `production` when the job first references it. To apply deployment protections to the first run, configure the environment in advance. [Managing deployment environments](https://docs.github.com/en/actions/how-tos/deploy/configure-and-manage-deployments/manage-environments)

On a successful default-branch push, publication is followed by a GitHub Release named `Release <MajorMinorPatch>`, using that GitVersion tag, the triggering commit, and the contents of `CHANGELOG`. Tag pushes are excluded from the workflow. Rerunning a partially completed publication skips package versions already uploaded. A release retry accepts an existing matching release and fails if its tag belongs to a different commit.
