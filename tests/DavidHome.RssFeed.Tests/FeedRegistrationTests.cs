using System.ServiceModel.Syndication;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Contracts;
using DavidHome.RssFeed.Optimizely.Models;
using EPiServer;
using EPiServer.Core;
using EPiServer.Core.Routing;
using EPiServer.Core.Routing.Pipeline;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DavidHome.RssFeed.Tests;

[TestClass]
public class FeedRegistrationTests
{
    [TestMethod]
    [DataRow(null, "feeds/all")]
    [DataRow("feeds/news", "feeds/news")]
    public void RegisteredRouterUsesTheConfiguredFeedPath(string? overridePath, string expectedPath)
    {
        const string section = "DavidHome:RssFeed";
        var settings = new Dictionary<string, string?> { [$"{section}:FeedRelativeUrl"] = "feeds/all" };
        if (overridePath != null)
        {
            settings[$"{section}:{nameof(NewsFeedPage)}:FeedRelativeUrl"] = overridePath;
        }
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var page = new NewsFeedPage { ContentGuid = Guid.NewGuid(), ContentLink = new ContentReference(27, 4, "provider") };
        var loader = Substitute.For<IContentLoader>();
        loader.TryGet(page.ContentGuid, out Arg.Any<NewsFeedPage>()).Returns(call =>
        {
            call[1] = page;
            return true;
        });
        var services = new ServiceCollection();
        services.AddSingleton(loader);
        services.AddFeedAdapter(config).AddContentPageFeed<NewsFeedPage, NewsArticlePage>(config);
        using var provider = services.BuildServiceProvider();
        var router = (IPartialRouter<NewsFeedPage, RssFeedRoutedData>)provider.GetRequiredService<IPartialRouter>();

        var path = router.GetPartialVirtualPath(new RssFeedRoutedData { FeedId = page.ContentGuid.ToString("N") }, new UrlGeneratorContext(page.ContentLink));

        Assert.AreSame(page.ContentLink, path!.BasePathRoot);
        Assert.AreEqual(expectedPath, path.PartialVirtualPath);
        var context = new UrlResolverContext(new Uri("https://editorial.example/" + expectedPath)) { RemainingSegments = expectedPath.AsMemory() };
        var routed = (RssFeedRoutedData?)router.RoutePartial(page, context);
        Assert.AreEqual(page.ContentGuid.ToString("N"), routed?.FeedId);
        Assert.IsTrue(context.RemainingSegments.IsEmpty);
    }

    [TestMethod]
    public async Task EveryConcreteScannedProcessorEnrichesTheGeneratedItemOnce()
    {
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFeedAdapter(config).AddDefaultOptimizelyProcessors()
            .AddContentPageFeed<NewsFeedPage, NewsArticlePage>(config, typeof(FeedRegistrationTests).Assembly);
        var container = new NewsFeedPage();
        var article = new NewsArticlePage();
        var content = Substitute.For<IOptimizelyContentService>();
        content.GetDetails(container).Returns(new RssContentDetails("news", "News", null, null, []));
        content.GetDetails(article).Returns(new RssContentDetails("story", "Story", null, null, []));
        services.AddSingleton(content);

        var result = await CmsFeedFixture.BuildSingleFeed(services, container, article);

        var item = result.Feed!.Items.Single();
        Assert.AreEqual("Story", item.Title.Text);
        CollectionAssert.AreEquivalent(new[] { "Local", "Sports" }, item.Categories.Select(category => category.Name).ToArray());
    }

    internal abstract class CategoryProcessor(string category) : IRssFeedItemProcessor<NewsArticlePage>
    {
        public Task<bool> IsValidFeedModel(IRssFeedSourceBase? model) => Task.FromResult(model is IContentRssFeed { Content: NewsArticlePage });

        public Task PreProcess(IRssFeedSourceBase? model) => Task.CompletedTask;

        public Task PostProcess(IRssFeedBase? model, object? result)
        {
            ((SyndicationItem)result!).Categories.Add(new SyndicationCategory(category));
            return Task.CompletedTask;
        }
    }

    internal sealed class LocalProcessor() : CategoryProcessor("Local");
    internal sealed class SportsProcessor() : CategoryProcessor("Sports");
}
