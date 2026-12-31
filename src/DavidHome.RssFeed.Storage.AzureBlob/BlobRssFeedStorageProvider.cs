using System.ServiceModel.Syndication;
using System.Text;
using System.Xml;
using Azure.Storage.Blobs;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models.Options;
using Microsoft.Extensions.Azure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DavidHome.RssFeed.Storage.AzureBlob;

public class BlobRssFeedStorageProvider(IAzureClientFactory<BlobServiceClient> blobClientFactory, ILogger<BlobRssFeedStorageProvider> logger,
    IOptionsMonitor<RssFeedOptions> feedOptions)
    : BlobRssFeedStorageProvider<ILogger<BlobRssFeedStorageProvider>>(blobClientFactory, logger, feedOptions);

public class BlobRssFeedStorageProvider<TLogger> : IRssFeedStorageProvider<TLogger> where TLogger : ILogger
{
    internal const string ContainerName = "dhrssfeeds";
    private readonly TLogger _logger;
    private readonly IAzureClientFactory<BlobServiceClient> _blobClientFactory;
    private readonly IOptionsMonitor<RssFeedOptions> _feedOptions;
    private BlobServiceClient RssBlobClient => _blobClientFactory.CreateClient(AzureBlobRssFeedServiceBuilderExtensions.BlobClientName);
    private BlobContainerClient RssBlobContainer => RssBlobClient.GetBlobContainerClient(ContainerName);

    public BlobRssFeedStorageProvider(IAzureClientFactory<BlobServiceClient> blobClientFactory, ILogger<BlobRssFeedStorageProvider> defaultLogger,
        IOptionsMonitor<RssFeedOptions> feedOptions, TLogger? logger = default)
        : this(blobClientFactory, logger ?? (defaultLogger is TLogger compatible ? compatible :
            throw new InvalidOperationException($"Register {typeof(TLogger)} to use this storage provider.")), feedOptions)
    {
    }

    public BlobRssFeedStorageProvider(IAzureClientFactory<BlobServiceClient> blobClientFactory, TLogger logger,
        IOptionsMonitor<RssFeedOptions> feedOptions)
    {
        _blobClientFactory = blobClientFactory;
        _logger = logger;
        _feedOptions = feedOptions;
    }

    public Task Save(SyndicationFeed? feed, string? internalId = null, string? language = null, string? hostNameIdentifier = null)
    {
        if (feed is null || string.IsNullOrEmpty(internalId ?? feed.Id))
        {
            _logger.LogError("A feed and a unique feed ID are required to save a blob.");
            return Task.CompletedTask;
        }

        return Save(feed, internalId, language, hostNameIdentifier, CancellationToken.None);
    }

    public Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier, CancellationToken cancellationToken)
    {
        return Save(feed, internalId, language, hostNameIdentifier, _logger, cancellationToken);
    }

    public async Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier, ILogger logger, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // The reporting overload must not count an invalid feed as a successful write.
        ArgumentNullException.ThrowIfNull(feed);
        var id = internalId ?? feed.Id;
        ArgumentException.ThrowIfNullOrEmpty(id);

        var blobPath = GetBlobPath(language, hostNameIdentifier, id);
        var blobClient = RssBlobContainer.GetBlobClient($"{blobPath}.xml");
        var rss20Formatter = feed.GetRss20Formatter(_feedOptions.CurrentValue.SerializeExtensionsAsAtom ?? false);
        // Finish serialization before replacing the current feed. A stopped job must not publish partial XML.
        using var content = new MemoryStream();
        using (var writer = XmlWriter.Create(content, new XmlWriterSettings { Encoding = Encoding.Default }))
        {
            rss20Formatter.WriteTo(writer);
        }

        cancellationToken.ThrowIfCancellationRequested();
        content.Position = 0;
        await blobClient.UploadAsync(content, overwrite: true, cancellationToken: cancellationToken);
        logger.LogInformation("Feed with ID {FeedId} has been saved successfully.", id);
    }

    public async Task<Stream?> GetSavedStream(string id, string? language = null, string? hostNameIdentifier = null)
    {
        var blobPath = GetBlobPath(language, hostNameIdentifier, id);
        var blobClient = RssBlobContainer.GetBlobClient($"{blobPath}.xml");

        return await blobClient.ExistsAsync() ? await blobClient.OpenReadAsync() : null;
    }

    private static string GetBlobPath(string? language, string? hostNameIdentifier, string id)
    {
        var feedIdentifiers = new[] { hostNameIdentifier, language, id }.Where(s => !string.IsNullOrEmpty(s));
        var blobPath = string.Join('/', feedIdentifiers);

        return blobPath;
    }
}
