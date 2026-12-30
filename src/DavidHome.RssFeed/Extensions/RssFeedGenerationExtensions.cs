using DavidHome.Optimizely.JobLogger.Contracts;
using DavidHome.RssFeed.Contracts;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed;

public static class RssFeedGenerationExtensions
{
    /// <summary>Generates and stores every localized feed within the caller's active job report.</summary>
    public static async Task GenerateAsync<TJob>(this IRssFeedBuilder builder, IEnumerable<IRssFeedStorageProvider> storageProviders,
        IJobLogger<TJob> logger, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var providers = storageProviders.ToArray();
        if (providers.Length == 0)
        {
            throw new InvalidOperationException("Register an RSS feed storage provider before generating feeds.");
        }

        var feedCount = 0;
        var writeCount = 0;
        logger.LogInformation("Generating RSS feeds for {Providers}.", string.Join(", ", providers.Select(provider => provider.GetType().Name)));
        await foreach (var result in builder.BuildFeeds(logger, cancellationToken).WithCancellation(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (result?.Feed is null)
            {
                continue;
            }

            foreach (var provider in providers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogInformation("Saving feed {FeedId} for {Language} on {Site} using {Provider}.",
                    result.Id ?? result.Feed.Id, result.Language, result.HostNameIdentifier, provider.GetType().Name);
                await provider.Save(result.Feed, result.Id, result.Language, result.HostNameIdentifier, logger, cancellationToken);
                writeCount++;
            }

            feedCount++;
        }

        cancellationToken.ThrowIfCancellationRequested();
        logger.Statistics = new { FeedCount = feedCount, WriteCount = writeCount };
        logger.SummaryTemplate = "RSS feeds generated: {{FeedCount}}. Storage writes: {{WriteCount}}.";
    }
}
