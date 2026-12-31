# DavidHome.RssFeed

For local unit and Alloy browser tests, package verification, and the GitHub release process, see the [contributor guide](CONTRIBUTING.md).

## Packages you need
- `DavidHome.RssFeed` is the base library that contains builders, processors, discovery contracts and models.
- `DavidHome.RssFeed.Optimizely.CMS12` integrates Optimizely CMS12 (.NET 8).
- `DavidHome.RssFeed.Optimizely.CMS13` integrates Optimizely CMS13 (.NET 10).
- `DavidHome.RssFeed.Optimizely` contains the shared processors and is included by either adapter.
- `DavidHome.RssFeed.Storage.AzureBlob` persists generated feeds in Azure Blob Storage.
- The CMS adapters include their matching [JobLogger](https://github.com/ddprince17/davidhome-optimizely-joblogger) integration. The shared RSS library references only JobLogger.Contracts and its models. It runs without Optimizely CMS.

Use the same 5.x version for every RSS package. In a CMS host, install one CMS adapter and the storage providers you need. See [CMS adapter migration](docs/cms-adapters.md) when upgrading.

## Registering the services
Register JobLogger once in the CMS host and choose at least one log store. The example uses the site's blob account for logs and feeds in separate containers. If the site already configures JobLogger, keep that registration. Use `AddOptimizelyCms12FeedIntegration` for CMS 12.

```csharp
using DavidHome.RssFeed.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public class Startup(IConfiguration configuration)
{
    private IConfiguration Configuration { get; } = configuration;

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddDavidHomeJobLogger(Configuration)
            .AddAzureBlobStorage(options => options.ConnectionString =
                Configuration.GetConnectionString("EPiServerAzureBlobs")
                ?? throw new InvalidOperationException("Configure the blob account."));

        services
            .AddDavidHomeRssFeed(Configuration)
            .AddOptimizelyCms13FeedIntegration(Configuration)
            .AddDefaultOptimizelyProcessors()
            // Register each feed container/feed item pair that should expose a feed.
            .AddContentPageFeed<ArticleFeedContainerPage, ArticleFeedItemPage>(
                Configuration,
                new[] { typeof(ArticleFeedContainerPage).Assembly, typeof(ArticleFeedItemProcessor).Assembly })
            // Choose one or more destinations for generated feeds.
            .AddAzureBlobStorage(Configuration.GetSection("ConnectionStrings:EPiServerAzureBlobs"));
    }

    public void Configure(IApplicationBuilder app)
    {
        // Ensures the Blob container exists at startup.
        app.UseAzureBlobRssFeed();
    }
}
```

Key points:
- `AddDavidHomeRssFeed` registers Microsoft logging, `IRssFeedBuilder` and `IRssFeedBuilder<TLogger>`, and binds `DavidHome:RssFeed` options.
- `AddOptimizelyCms13FeedIntegration` registers discovery, routing and Optimizely helper services.
- `AddDefaultOptimizelyProcessors` adds the provided processors. Call it **before** `AddContentPageFeed` if you want to override any processor registrations with your own implementations.
- `AddContentPageFeed<TContainer, TItem>(..., params IReadOnlyCollection<Assembly> assembliesToScan)` associates a container/item pair and scans assemblies for `IRssFeedContainerProcessor`/`IRssFeedItemProcessor` implementations. Pass every assembly that contains processors you want registered.
- Register one or many `IRssFeedStorageProvider` implementations (`AddAzureBlobStorage` shown above, or a custom provider).

## Content type setup
For each pair of content types that should produce a feed:

1. Implement the marker interfaces `IRssFeedSourceContainer<TFeedItem>` on the container type and `IRssFeedSourceItem<TFeedContainer>` on the item type. These are the types that `AddContentPageFeed` registers.
2. Implement `IContentRssFeed` so the adapter can access the source content through its `object? Content` property, which defaults to `this`. No RSS-specific properties need to be added to the content types.

```csharp
[ContentType(DisplayName = "Article Feed Container", GUID = "00000000-0000-0000-0000-000000000001")]
public class ArticleFeedContainerPage : PageData, IRssFeedSourceContainer<ArticlePage>, IContentRssFeed
{
}

[ContentType(DisplayName = "Article", GUID = "00000000-0000-0000-0000-000000000002")]
public class ArticlePage : PageData, IRssFeedSourceItem<ArticleFeedContainerPage>, IContentRssFeed
{
}
```

The default processors (`OptimizelyContentContainerProcessor` and `OptimizelyContentItemProcessor`) convert your Optimizely content into the runtime `IRssFeedContainer`/`IRssFeedItem` implementations and set all required metadata at runtime, but you can supply additional processors to enrich or override values. If you define a processor with generic parameters that match the feed types (`IRssFeedItemProcessor<ArticlePage>` for example), register it in one of the assemblies supplied to `AddContentPageFeed`.

## Configuration reference
The library reads its settings from `DavidHome:RssFeed` in your configuration. A single set of defaults applies to every feed, and a child object named after a container type overrides values for that feed only.

```json
{
  "DavidHome": {
    "RssFeed": {
      "SerializeExtensionsAsAtom": false,
      "ContentMaxLength": 25000000,
      "MaxSyndicationItems": 50,
      "ContentAreaPropertyName": "MainContentArea",
      "ArticleFeedContainerPage": {
        "ContentMaxLength": 15000000,
        "ContentAreaPropertyName": "MainContentArea",
        "FeedTitlePropertyName": "HeadTitle",
        "MaxSyndicationItems": 25
      }
    }
  }
}
```

| Name | Description | Default |
|--|--|--|
| ContentMaxLength | Max number of characters that will be written to the `<description>` for each item. | 1000000 |
| MaxSyndicationItems | Maximum number of items emitted per feed. | 50 |
| SerializeExtensionsAsAtom | When `true`, extensions are serialized using the Atom namespace. | false |

Optimizely-specific overrides (placed either at root or under the container type name):

| Name | Description | Default |
|--|--|--|
| FeedRelativeUrl | Relative segment appended to the container page URL (supports multiple levels such as `"rss/latest"`). | `"rss"` |
| ContentAreaPropertyName | Content area used to generate item body HTML. Leave null to skip body generation. | null |
| FeedTitlePropertyName | Fallback property name for the feed title. Defaults to `Name`. | null |

### Azure Blob configuration
When using `DavidHome.RssFeed.Storage.AzureBlob`, provide the connection string section to `AddAzureBlobStorage`. For Optimizely DXP you can re-use the built-in connection string:

```csharp
var blobConnection = Configuration.GetSection("ConnectionStrings").GetSection("EPiServerAzureBlobs");
services.AddDavidHomeRssFeed(Configuration)
        // ...
        .AddAzureBlobStorage(blobConnection);
```

Also ensure the project references a recent `Microsoft.Extensions.Azure` package (the helper does not work with older versions).

## Building and publishing feeds
Inject `IRssFeedBuilder` for ordinary work. It uses `ILogger<RssFeedBuilder>` automatically and works without JobLogger registration or a CMS host. Both operations accept an optional cancellation token.

- `BuildFeeds()` enumerates feeds without writing them. It works without a storage provider. Skip null results from invalid feeds.
- `GenerateAsync()` builds each localized feed and saves it to every registered `IRssFeedStorageProvider` in registration order. If none are registered, it throws `InvalidOperationException` before discovery.

Register destinations once with `AddAzureBlobStorage` or a registration such as `services.AddScoped<IRssFeedStorageProvider, MyFeedStorage>()`. The builder receives the providers from the current scope.

```csharp
using DavidHome.RssFeed.Contracts;

public sealed class FeedPublisher(IRssFeedBuilder builder)
{
    public Task PublishAsync(CancellationToken cancellationToken)
    {
        return builder.GenerateAsync(cancellationToken);
    }
}
```

Choose a logger at the injection site by changing the builder parameter. The call to `GenerateAsync` stays the same.

| Constructor parameter | Logger used |
| --- | --- |
| `IRssFeedBuilder` | Microsoft logging with the builder's default category |
| `IRssFeedBuilder<ILogger<FeedPublisher>>` | Microsoft logging with the publisher's category |
| `IRssFeedBuilder<ILogger>` | The host's registered `ILogger`, falling back to the builder's category |
| `IRssFeedBuilder<IJobLogger<MyJob>>` | The report for `MyJob` in the current execution scope |

The type argument can be any registered `Microsoft.Extensions.Logging.ILogger` implementation. To run discovery or storage independently, inject `IRssFeedDiscoveryService` or `IRssFeedStorageProvider` for its usual category. The Optimizely and Azure integrations also register `IRssFeedDiscoveryService<TLogger>` and `IRssFeedStorageProvider<TLogger>` for a specific registered logger. RSS never replaces the host's `ILogger<T>` registration.

### Scheduled runs and reports

Grant **JobLogger / ViewLogs** only to roles that should read execution logs. Start **DavidHome - RSS Feed Generator** in Scheduled Jobs. Its status link opens a live read-only Monaco report. Use **Stop** to request cancellation. In **History**, **View logs** reopens the same report for a completed, cancelled or failed run. The summary lists the outcome, execution ID and log stores. Successful runs also report how many localized feeds were generated and how many provider writes completed.

The CMS 12 and 13 jobs inject `IRssFeedBuilder<IJobLogger<RssFeedGeneratorScheduledJob>>` and `IJobLogger<RssFeedGeneratorScheduledJob>` separately. Dependency injection gives the builder and the job base the same scoped logger. Discovery, feed building and storage write to that report and receive the same stop signal. A custom processor can request the same typed logger inside the job scope. Use a fresh scope per execution, including overlapping runs of the same job.

When upgrading from 4.x, recompile consumers and update custom builders. Direct implementations of `IRssFeedBuilder` must implement both `BuildFeeds(CancellationToken)` and `GenerateAsync(CancellationToken)`. To reuse storage, logging and report summaries, derive from `RssFeedBuilder<TLogger>` and override `BuildFeeds(CancellationToken)`. If you used the 4.1.0-beta.1 extension, replace `builder.GenerateAsync(providers, logger, cancellationToken)` with `builder.GenerateAsync(cancellationToken)` and remove the logger argument from `BuildFeeds`.

Custom discovery services and providers can implement the cancellation-only overloads for stoppable I/O or the overloads accepting `ILogger` and `CancellationToken` to receive the builder's selected logger. Synchronous CMS calls and legacy provider operations finish before cancellation takes effect. An interrupted run can leave earlier writes in place. The Azure provider finishes serializing the XML before replacing each blob.

`IRssFeedStorageProvider` implementations are language and host aware. Pass the `Language` and `HostNameIdentifier` values everywhere you call `Save` or `GetSavedStream`. The Azure Blob provider stores feeds under `<host>/<language>/<feedId>.xml` in `dhrssfeeds`. JobLogger's default private log container is `dhjoblogs`.

## Serving feeds to clients
- Partial routing for each container is automatically registered when calling `AddContentPageFeed`. Visiting `/path/to/container/<FeedRelativeUrl>` returns the feed.
- The CMS adapter includes `RssFeedDataController`. It checks providers in registration order and streams the XML from the first provider that has the requested feed.
- To add the RSS `<link>` element to the HTML `<head>` of a container page, call the provided HTML helper: `@Html.SyndicationLink()` (from `DavidHome.RssFeed.Optimizely.Contracts.Extensions`). It renders markup such as `<link href="https://www.example.com/rss/" rel="alternate" title="My Articles" type="application/rss+xml">`.
- Because discovery now runs per enabled language and per site host, ensure each feed container has published content for the languages/hosts you expect. That guarantees the builder returns one `SyndicationFeedResult` per `(container, host, language)` combination and that the partial router can resolve `FeedRelativeUrl` correctly.
