using System.Globalization;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using EPiServer;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Filters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DavidHome.RssFeed.Tests;

[TestClass]
public class FeedDiscoveryTests
{
    [TestMethod]
    [DoNotParallelize] // The CMS exposes the content root as a static property.
    [DataRow(null, 2)]
    [DataRow("1", 1)]
    public async Task DiscoveryFindsTheNewestArticlesInEachEnabledLanguage(string? containerLimit, int expectedCount)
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
        services.AddLogging();
        services.AddFeedAdapter(config).AddContentPageFeed<NewsFeedPage, NewsArticlePage>(config);
        services.AddSingleton(types);
        services.AddSingleton(languages);
        services.AddSingleton(query);
        services.AddSingleton(Substitute.For<IContentLoader>());
        services.AddSingleton(CmsFeedFixture.CreateSiteResolver(section));
        using var provider = services.BuildServiceProvider();
        var feeds = new List<FeedDiscoveryResult>();
        ContentReference.RootPage = new(root.ID);
        try
        {
            await foreach (var feed in provider.GetRequiredService<IRssFeedDiscoveryService>().ResolveFeeds())
            {
                feeds.Add(feed);
            }
        }
        finally
        {
            ContentReference.RootPage = null!;
        }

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
