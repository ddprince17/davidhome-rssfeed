using System.Runtime.CompilerServices;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Models.Options;
using DavidHome.RssFeed.Optimizely.Routing;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Filters;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DavidHome.RssFeed.Optimizely.Services;

public class OptimizelyRssFeedDiscoveryService(IEnumerable<RssFeedPartialRouter> routers, ILogger<OptimizelyRssFeedDiscoveryService> logger,
    IOptionsMonitor<RssFeedOptimizelyOptions> rssFeedOptions, IContentTypeRepository contentTypeRepository, ILanguageBranchRepository languageBranchRepository,
    IPageCriteriaQueryable pageCriteriaQueryable, RssFeedSiteResolver applicationResolver)
    : OptimizelyRssFeedDiscoveryService<ILogger<OptimizelyRssFeedDiscoveryService>>(routers, logger, rssFeedOptions,
        contentTypeRepository, languageBranchRepository, pageCriteriaQueryable, applicationResolver)
{
    public override IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(ILogger logger, CancellationToken cancellationToken)
    {
        // An existing subclass may customize the original virtual method.
        return GetType() == typeof(OptimizelyRssFeedDiscoveryService)
            ? base.ResolveFeeds(logger, cancellationToken)
            : ResolveFeeds();
    }
}

public class OptimizelyRssFeedDiscoveryService<TLogger> : IRssFeedDiscoveryService<TLogger> where TLogger : ILogger
{
    private readonly TLogger _logger;
    private readonly FilterSort _sortPublishedDescending = new(FilterSortOrder.PublishedDescending);

    private readonly IEnumerable<RssFeedPartialRouter> _routers;
    private readonly IOptionsMonitor<RssFeedOptimizelyOptions> _rssFeedOptions;
    private readonly IContentTypeRepository _contentTypeRepository;
    private readonly ILanguageBranchRepository _languageBranchRepository;
    private readonly IPageCriteriaQueryable _pageCriteriaQueryable;
    private readonly RssFeedSiteResolver _applicationResolver;

    private RssFeedOptimizelyOptions DefaultOptions => _rssFeedOptions.CurrentValue;

    public OptimizelyRssFeedDiscoveryService(IEnumerable<RssFeedPartialRouter> routers, ILogger<OptimizelyRssFeedDiscoveryService> defaultLogger,
        IOptionsMonitor<RssFeedOptimizelyOptions> rssFeedOptions, IContentTypeRepository contentTypeRepository, ILanguageBranchRepository languageBranchRepository,
        IPageCriteriaQueryable pageCriteriaQueryable, RssFeedSiteResolver applicationResolver, TLogger? logger = default)
        : this(routers, logger ?? (defaultLogger is TLogger compatible ? compatible :
            throw new InvalidOperationException($"Register {typeof(TLogger)} to use this discovery service.")), rssFeedOptions, contentTypeRepository,
            languageBranchRepository, pageCriteriaQueryable, applicationResolver)
    {
    }

    public OptimizelyRssFeedDiscoveryService(IEnumerable<RssFeedPartialRouter> routers, TLogger logger,
        IOptionsMonitor<RssFeedOptimizelyOptions> rssFeedOptions, IContentTypeRepository contentTypeRepository, ILanguageBranchRepository languageBranchRepository,
        IPageCriteriaQueryable pageCriteriaQueryable, RssFeedSiteResolver applicationResolver)
    {
        _routers = routers;
        _logger = logger;
        _rssFeedOptions = rssFeedOptions;
        _contentTypeRepository = contentTypeRepository;
        _languageBranchRepository = languageBranchRepository;
        _pageCriteriaQueryable = pageCriteriaQueryable;
        _applicationResolver = applicationResolver;
    }

    public virtual IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds()
    {
        return ResolveFeedsCore(CancellationToken.None);
    }

    public IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ResolveFeeds(_logger, cancellationToken);
    }

    public virtual IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(ILogger logger, CancellationToken cancellationToken)
    {
        if (ReferenceEquals(logger, _logger))
        {
            return ResolveFeedsCore(cancellationToken);
        }

        // A builder can supply its own execution logger without changing this service's state.
        return new OptimizelyRssFeedDiscoveryService<ILogger>(_routers, logger, _rssFeedOptions, _contentTypeRepository,
            _languageBranchRepository, _pageCriteriaQueryable, _applicationResolver).ResolveFeedsCore(cancellationToken);
    }

    private async IAsyncEnumerable<FeedDiscoveryResult> ResolveFeedsCore([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var router in _routers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var routerType = router.GetType();
            var feedContainerType = GetFeedContainerType(routerType);
            var feedItemType = GetFeedItemType(feedContainerType, routerType);

            if (feedContainerType is null || feedItemType is null)
            {
                continue;
            }

            _logger.LogInformation("Discovered RSS container {ContainerType} with item type {ItemType}.", feedContainerType.Name, feedItemType.Name);

            await foreach (var discoveryResult in ResolveContentTypeFeeds(feedContainerType, feedItemType, cancellationToken))
            {
                yield return discoveryResult;
            }
        }
    }

    private async IAsyncEnumerable<FeedDiscoveryResult> ResolveContentTypeFeeds(Type feedContainerType, Type feedItemType,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var feedContainerOptions = _rssFeedOptions.Get(feedContainerType.Name);
        var feedContainerContentType = _contentTypeRepository.Load(feedContainerType);
        var feedItemContentType = _contentTypeRepository.Load(feedItemType);

        foreach (var languageBranch in _languageBranchRepository.ListEnabled())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var languageSelector = new LanguageSelector(languageBranch.LanguageID);
            var containerPages = FindContainerPages(feedContainerContentType, languageBranch, languageSelector);

            foreach (var containerPage in containerPages)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryGetHostNameIdentifier(containerPage, out var hostNameIdentifier))
                {
                    continue;
                }

                var itemPages = FindItemPages(feedItemContentType, containerPage, languageBranch, languageSelector);

                cancellationToken.ThrowIfCancellationRequested();
                _sortPublishedDescending.Filter(itemPages);

                // ReSharper disable SuspiciousTypeConversion.Global -> Intentionally enforcing this rule under the initialization logic. We expect these types.
                yield return new FeedDiscoveryResult
                {
                    HostNameIdentifier = hostNameIdentifier,
                    Language = languageBranch.LanguageID,
                    FeedContainer = (IRssFeedSourceContainer)containerPage,
                    FeedItems = itemPages
                        .Take(feedContainerOptions.MaxSyndicationItems ?? DefaultOptions.MaxSyndicationItems ?? 50)
                        .Cast<IRssFeedSourceItem>()
                };
                // ReSharper restore SuspiciousTypeConversion.Global
            }
        }

        // Will force this method to be async enumerable.
        await Task.CompletedTask;
    }

    private bool TryGetHostNameIdentifier(PageData containerPage, out string? hostNameIdentifier)
    {
        var containerSiteDefinition = _applicationResolver.GetId(containerPage.ContentLink);
        if (containerSiteDefinition == null)
        {
            _logger.LogWarning("Could not resolve site definition for feed container page '{pageName}'. Skipping feed discovery for this page.", containerPage.Name);

            hostNameIdentifier = null;

            return false;
        }

        hostNameIdentifier = containerSiteDefinition;

        return true;
    }

    private PageDataCollection FindItemPages(ContentType feedItemContentType, PageData containerPage, LanguageBranch languageBranch, LanguageSelector languageSelector)
    {
        var itemCriteria = new PropertyCriteria
        {
            Name = nameof(PropertyPageType.PageTypeID),
            Type = PropertyDataType.PageType,
            Required = true,
            Condition = CompareCondition.Equal,
            Value = feedItemContentType.ID.ToString()
        };
        var itemPages = _pageCriteriaQueryable.FindPagesWithCriteria(containerPage.ContentLink, [itemCriteria], languageBranch.LanguageID, languageSelector);

        return itemPages;
    }

    private PageDataCollection FindContainerPages(ContentType feedContainerContentType, LanguageBranch languageBranch, LanguageSelector languageSelector)
    {
        var containerCriteria = new PropertyCriteria
        {
            Name = nameof(PropertyPageType.PageTypeID),
            Type = PropertyDataType.PageType,
            Required = true,
            Condition = CompareCondition.Equal,
            Value = feedContainerContentType.ID.ToString()
        };

        var containerPages = _pageCriteriaQueryable.FindPagesWithCriteria(ContentReference.RootPage, [containerCriteria], languageBranch.LanguageID, languageSelector);
        return containerPages;
    }

    private Type? GetFeedItemType(Type? feedContainerType, Type routerType)
    {
        var inheritedContainerInterface = feedContainerType?.GetInterfaces().FirstOrDefault(type =>
            type.IsConstructedGenericType && type.GetGenericTypeDefinition() == typeof(IRssFeedSourceContainer<>));

        if (inheritedContainerInterface is not null)
        {
            return inheritedContainerInterface.GenericTypeArguments.First();
        }

        _logger.LogError("The feed container type '{type}' from router type '{routerType}' doesn't have a feed item type defined in its generic arguments.", feedContainerType,
            routerType);

        return null;
    }

    private Type? GetFeedContainerType(Type routerType)
    {
        if (routerType.IsConstructedGenericType)
        {
            return routerType.GenericTypeArguments.First();
        }

        _logger.LogError("The router type '{type}' doesn't have a defined feed container type in its generic arguments.", routerType);

        return null;
    }
}
