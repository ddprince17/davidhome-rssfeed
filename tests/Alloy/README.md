# Run the Alloy browser tests

Run either site or both from the repository root on Linux x64.

```bash
bash tests/Alloy/run.sh        # both sites
bash tests/Alloy/run.sh 12     # CMS 12 only
bash tests/Alloy/run.sh 13     # CMS 13 only
```

Install the .NET 10 SDK, **both** ASP.NET Core 8 and 10 runtimes, Node.js 22 or newer with npm, Bash, OpenSSL, and Docker with enough memory for SQL Server Developer Edition. The runner accepts the SQL Server image EULA for its disposable development instance. Allow access to the configured NuGet feeds, npm, the Playwright browser CDN and Microsoft Container Registry for a cold run. On a minimal CI agent install Playwright's Linux system libraries first.

```bash
npm ci --prefix tests/Alloy/browser
tests/Alloy/browser/node_modules/.bin/playwright install-deps chromium firefox
```

The entry point restores locked dependencies, builds each site in a temporary directory, installs Playwright's matching Chromium and Firefox builds, and runs the browsers headlessly. An installed Chrome can be selected with `ALLOY_CHROMIUM_PATH=/path/to/chrome`. `PLAYWRIGHT_BROWSERS_PATH` can point to a shared browser cache. `ALLOY_SQL_IMAGE` and `ALLOY_AZURITE_IMAGE` can select locally cached compatible images. The default SQL Server 2022 image includes `/opt/mssql-tools18/bin/sqlcmd`.

Each run creates SQL Server and Azurite containers on random loopback ports. Each CMS gets a fresh database, temporary ASP.NET Identity editor password, application directory and Kestrel port. The script prints the runtime, URL and browser outcomes and removes its containers and temporary files on exit. Either browser or host failing makes the command exit nonzero.

## What the tests exercise

The test hosts use the start, standard and article page types from the epi-alloy-mvc structure (EPiServer.Templates 1.7.2 for CMS 12 and 2.0.1 for CMS 13), an editorial block with a Razor view component, and an RSS news archive. Each host uses its own native CMS editor assets. CMS 12 registers a site definition on .NET 8. CMS 13 registers an in-process website application on .NET 10. Both hosts use ASP.NET Identity, CMS content routing, the matching RSS adapter and the production Azure Blob storage provider. [CMS 12 Alloy installation](https://docs.optimizely.com/cms-12/docs/installing-optimizely-net-5) · [Optimizely Alloy templates](https://github.com/episerver/content-templates)

Chromium uses separate anonymous and editorial browser sessions. It checks the HTML subscription link and the missing feed before initial generation, runs the registered RSS job from CMS Settings, parses the stored RSS 2.0 XML, checks item order, dates and rendered block HTML, and opens the linked CMS pages. The editor revises and publishes a previously private draft in Optimizely. The visitor checks the published page and the old feed, then checks the new feed after a second job run. A standard page under the news archive is excluded. Firefox independently discovers the subscription from the Alloy home page and opens every article in the regenerated feed.

The test host grants **JobLogger / ViewLogs** to its test admin role. After each generation, Chromium checks the success summary, opens the AzureBlob history link, verifies the execution ID and reads discovery and storage messages from Monaco. It checks that typing cannot change the report and that the next run has a distinct execution ID.

Both web projects are non-packable members of `DavidHome.RssFeed.sln`. The browser entry point runs separately from `dotnet test`.

For an interactive site, set `ConnectionStrings__EPiServerDB` to a dedicated empty SQL database, `ConnectionStrings__EPiServerAzureBlobs` to a disposable blob account connection string, and `Alloy__EditorPassword` to a temporary strong password. Run `dotnet run --project tests/Alloy/Cms12/Alloy.Cms12.csproj --urls http://127.0.0.1:5012` (or the CMS 13 project on port 5013). Open the printed site URL and follow **Alloy News**. Sign in as `alloy-editor` at `/EPiServer/CMS` on CMS 12 or `/Optimizely/CMS` on CMS 13. Run **DavidHome - RSS Feed Generator** in Scheduled Jobs to create the first feed.
