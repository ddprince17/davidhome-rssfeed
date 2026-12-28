# CMS12 and CMS13 support

DavidHome.RssFeed 4.x supports both CMS versions in one release line.

| Consumer | Adapter target | Shared package targets |
| --- | --- | --- |
| Optimizely CMS12 | .NET 8 (`net8.0`) | `net8.0;net10.0` |
| Optimizely CMS13 | .NET 10 (`net10.0`) | `net8.0;net10.0` |

Install the adapter for your application's CMS version. Use one CMS adapter per feature in an application, and keep packages from this repository on the same release version. An application targeting .NET 10 while remaining on CMS12 can use the CMS12 adapter's .NET 8 assets.

Business code stays in the existing common projects, which have no EPiServer package or assembly references. Native SDK calls are compiled into the local CMS adapters. `src/Adapters.Shared` is linked into both adapters so changes to common integration behavior are maintained once. Small CMS-specific branches preserve native API differences. The optional UI integrations have their own adapter packages.

CMS12 continues to use site-definition identities; CMS13 continues to use application identities. Existing storage keys and identifiers remain version-specific. Installing these releases does not migrate content, configuration, or stored files between CMS versions.

## Migrating from RSSFeed 2.x or 3.x

1. Replace the CMS integration dependency with `DavidHome.RssFeed.Optimizely.CMS12` or `DavidHome.RssFeed.Optimizely.CMS13`, version 4.x. They bring in the shared `DavidHome.RssFeed.Optimizely` library. Upgrade the base and storage packages to the same 4.x version.
2. Select the startup method for your CMS version. The remaining builder chain, configuration, storage provider, feed URL, and scheduled job stay the same.

```csharp
// CMS12
services.AddDavidHomeRssFeed(Configuration)
    .AddOptimizelyCms12FeedIntegration(Configuration)
    .AddDefaultOptimizelyProcessors()
    .AddContentPageFeed<ArticleFeedContainerPage, ArticlePage>(
        Configuration, typeof(ArticleFeedContainerPage).Assembly)
    .AddAzureBlobStorage(Configuration.GetSection("ConnectionStrings:EPiServerAzureBlobs"));

// CMS13: use AddOptimizelyCms13FeedIntegration instead.
```

The previous `AddOptimizelyFeedIntegration` name remains available from the selected adapter. Native discovery, partial routers, scheduled jobs, controllers, and HTML rendering live in that adapter; their public namespaces are retained. The scheduled job keeps its GUID.

`IContentRssFeed` exposes `object? Content` with a default value of `this`, rather than inheriting native `IContent`. Page types can continue implementing the same marker alongside the existing source interfaces. Custom wrappers exposing `Content` must update that property to `object?`. Runtime feed models retain their source object.

Custom processors that previously injected native loaders, URL resolvers, or category repositories can consume `IOptimizelyContentService` instead: `GetDetails(object)` returns string identifiers, title, URL, publication date and categories; `GetContentHtml(object, propertyName)` handles native content-area rendering; `GetFeedUrl(string)` resolves the feed URL. `IOptimizelyContentAreaService.RenderAsString` now accepts `object?`. Native `ContentReference` values are passed directly inside the adapter, preserving provider and work IDs.

CMS12 feed storage continues using the site GUID in `N` format for `HostNameIdentifier`; CMS13 continues using the application name. No feed storage migration is performed.

## Maintaining the new release line

Use the .NET 10 SDK to build the repository. It compiles both targets; consumers of the CMS12 packages can use a .NET 8 application. The tests compile separately against the two native SDKs. `RollForward=Major` lets the .NET 8 test target run when only a newer runtime is installed; install .NET 8 separately when testing its runtime behavior is required.

```bash
dotnet restore DavidHome.RssFeed.sln --locked-mode
dotnet build DavidHome.RssFeed.sln --no-restore -c Release
dotnet test tests/DavidHome.RssFeed.Tests/DavidHome.RssFeed.Tests.csproj --no-build --no-restore -c Release
dotnet pack DavidHome.RssFeed.sln --no-build --no-restore -c Release -o out
```

GitVersion starts the new line at 4.0.0. Every common and adapter package receives that same repository version. Make subsequent feature and bug fixes here; both CMS adapters are built, tested, and packed by the same CI pipeline. Central package versions constrain native EPiServer dependencies to the selected CMS major, and checked-in lock files cover both targets.

When the current checkout is still on the previous tagged commit, GitVersion reports that tag until these changes are committed. The `next-version` configuration applies to the next commit; the existing release tags are preserved.
