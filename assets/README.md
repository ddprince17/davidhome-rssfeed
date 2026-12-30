# DavidHome.RssFeed

The 4.x release line supports both Optimizely CMS12 and CMS13. Install `DavidHome.RssFeed.Optimizely.CMS12` or `DavidHome.RssFeed.Optimizely.CMS13`. Shared and storage packages from this repository use the same release version.

The common packages target .NET 8 and .NET 10 without EPiServer dependencies. CMS 12 adapters target .NET 8 and CMS 13 adapters target .NET 10.

Starting in 4.1, the CMS adapters include JobLogger. Register it once in the host with a log store. For a site using the Optimizely Azure Blob connection, add the following alongside your existing feed setup.

```csharp
services.AddDavidHomeJobLogger(configuration)
    .AddAzureBlobStorage(options => options.ConnectionString =
        configuration.GetConnectionString("EPiServerAzureBlobs")
        ?? throw new InvalidOperationException("Configure the blob account."));
```

Grant **JobLogger / ViewLogs** to authorized CMS roles. Open the live link from the RSS scheduled job or **View logs** from its history. Shared code can use the portable JobLogger contracts without installing a CMS adapter.

See the [repository documentation](https://github.com/ddprince17/davidhome-rssfeed) for setup and the [CMS adapter migration guide](https://github.com/ddprince17/davidhome-rssfeed/blob/main/docs/cms-adapters.md) for upgrading.
