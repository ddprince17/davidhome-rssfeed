using System.Globalization;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Models.Options;
using DavidHome.RssFeed.Optimizely.Services;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace DavidHome.RssFeed.Tests;

[TestClass]
public class FeedDiscoveryTests
{
    [TestMethod]
    public async Task CancellationAndLoggerOverloadsPreserveExistingDiscoveryOverrides()
    {
        IRssFeedDiscoveryService discovery = new CustomDiscovery();
        using var stop = new CancellationTokenSource();
        var feeds = new List<string?>();
        await foreach (var feed in discovery.ResolveFeeds(stop.Token))
        {
            feeds.Add(feed.Language);
        }
        await foreach (var feed in discovery.ResolveFeeds(NullLogger.Instance, stop.Token))
        {
            feeds.Add(feed.Language);
        }
        CollectionAssert.AreEqual(new[] { "custom", "custom" }, feeds);
    }

    private sealed class CustomDiscovery() : OptimizelyRssFeedDiscoveryService([], NullLogger<OptimizelyRssFeedDiscoveryService>.Instance,
        Substitute.For<IOptionsMonitor<RssFeedOptimizelyOptions>>(), Substitute.For<IContentTypeRepository>(), Substitute.For<ILanguageBranchRepository>(),
        Substitute.For<IPageCriteriaQueryable>(), CmsFeedFixture.CreateSiteResolver(new ContentReference(27)))
    {
        public override async IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds()
        {
            await Task.Yield();
            yield return new FeedDiscoveryResult { Language = "custom" };
        }
    }

    [TestMethod]
    [DoNotParallelize] // The CMS exposes the content root as a static property.
    [DataRow(null, 2, false)]
    [DataRow("1", 1, false)]
    [DataRow(null, 2, true)]
    public async Task DiscoveryFindsTheNewestArticlesInEachEnabledLanguage(string? containerLimit, int expectedCount, bool typedLogger)
    {
        var settings = new Dictionary<string, string?> { ["DavidHome:RssFeed:MaxSyndicationItems"] = "2" };
        if (containerLimit != null)
        {
            settings[$"DavidHome:RssFeed:{nameof(NewsFeedPage)}:MaxSyndicationItems"] = containerLimit;
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var types = Substitute.For<IContentTypeRepository>();
        types.Load(typeof(NewsFeedPage)).Returns(new PageType { ID = 20 });
        types.Load(typeof(NewsArticlePage)).Returns(new PageType { ID = 21 });
        var languages = Substitute.For<ILanguageBranchRepository>();
        languages.ListEnabled().Returns([new LanguageBranch("en"), new LanguageBranch("fr")]);
        var query = Substitute.For<IPageCriteriaQueryable>();
        var root = new ContentReference(1);
        var section = new ContentReference(27, 4, "editorial");
        var orphan = new NewsFeedPage { Name = "Orphan", ContentLink = new ContentReference(28) };
        foreach (var language in new[] { "en", "fr" })
        {
            var container = new NewsFeedPage { Name = "News", ContentLink = section, Language = CultureInfo.GetCultureInfo(language) };
            ReturnPages(query, root, 20, language, orphan, container);
            ReturnPages(query, section, 21, language, Article(language, 1), Article(language, 3), Article(language, 2));
        }

        var services = new ServiceCollection();
        var standard = new RecordingLogger<OptimizelyRssFeedDiscoveryService>();
        var selected = new RecordingLogger<NewsFeedPage>();
        services.AddSingleton<ILogger<OptimizelyRssFeedDiscoveryService>>(standard);
        services.AddSingleton<ILogger<NewsFeedPage>>(selected);
        services.AddFeedAdapter(config).AddContentPageFeed<NewsFeedPage, NewsArticlePage>(config);
        services.AddSingleton(types);
        services.AddSingleton(languages);
        services.AddSingleton(query);
        services.AddSingleton(Substitute.For<IContentLoader>());
        services.AddSingleton(CmsFeedFixture.CreateSiteResolver(section));
        using var provider = services.BuildServiceProvider();
        IRssFeedDiscoveryService discovery = typedLogger
            ? provider.GetRequiredService<IRssFeedDiscoveryService<ILogger<NewsFeedPage>>>()
            : provider.GetServices<IRssFeedDiscoveryService>().Single();
        Assert.IsNotNull(provider.GetServices<IRssFeedDiscoveryService<ILogger>>().Single());

        var feeds = new List<FeedDiscoveryResult>();
        ContentReference.RootPage = new(root.ID);
        try
        {
            await foreach (var feed in discovery.ResolveFeeds())
            {
                feeds.Add(feed);
            }
        }
        finally
        {
            ContentReference.RootPage = null!;
        }

        var messages = typedLogger ? selected.Messages : standard.Messages;
        Assert.IsTrue(messages.Any(message => message.Contains("Discovered RSS container")));
        Assert.AreEqual(0, (typedLogger ? standard.Messages : selected.Messages).Count);
        CollectionAssert.AreEquivalent(new[] { "en", "fr" }, feeds.Select(feed => feed.Language).ToArray());
        foreach (var feed in feeds)
        {
            var container = (NewsFeedPage)feed.FeedContainer!;
            Assert.AreEqual(feed.Language, container.Language.Name);
            Assert.AreEqual(section, container.ContentLink);
            Assert.AreEqual(CmsFeedFixture.SiteKey, feed.HostNameIdentifier);
            var expected = new[] { $"{feed.Language}-3", $"{feed.Language}-2" }.Take(expectedCount).ToArray();
            CollectionAssert.AreEqual(expected, feed.FeedItems!.Cast<NewsArticlePage>().Select(article => article.Name).ToArray());
        }
        query.DidNotReceive().FindPagesWithCriteria(orphan.ContentLink, Arg.Any<PropertyCriteriaCollection>(), Arg.Any<string>(), Arg.Any<ILanguageSelector>());
    }

    private static NewsArticlePage Article(string language, int day) => new()
    {
        Name = $"{language}-{day}",
        Language = CultureInfo.GetCultureInfo(language),
        StartPublish = new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc)
    };

    private static void ReturnPages(IPageCriteriaQueryable query, ContentReference root, int typeId, string language, params PageData[] pages)
    {
        query.FindPagesWithCriteria(root, Arg.Is<PropertyCriteriaCollection>(criteria => IsPageType(criteria, typeId)), language,
            Arg.Is<ILanguageSelector>(selector => selector.Language.Name == language)).Returns(new PageDataCollection(pages));
    }

    private static bool IsPageType(PropertyCriteriaCollection criteria, int id) =>
        criteria.Count == 1 && criteria[0] is { Required: true, Name: "PageTypeID", Type: PropertyDataType.PageType, Condition: CompareCondition.Equal } property
        && property.Value == id.ToString(CultureInfo.InvariantCulture);
}
