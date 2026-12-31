using DavidHome.RssFeed.Models;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Contracts;

public interface IRssFeedBuilder
{
    /// <summary>Builds the localized feeds without writing them to storage.</summary>
    IAsyncEnumerable<SyndicationFeedResult?> BuildFeeds(CancellationToken cancellationToken = default);

    /// <summary>Builds and saves each localized feed to the injected storage providers in registration order.</summary>
    /// <exception cref="InvalidOperationException">No storage provider is registered.</exception>
    Task GenerateAsync(CancellationToken cancellationToken = default);
}

/// <summary>Selects the logger type that dependency injection supplies to the builder.</summary>
public interface IRssFeedBuilder<TLogger> : IRssFeedBuilder where TLogger : ILogger;
