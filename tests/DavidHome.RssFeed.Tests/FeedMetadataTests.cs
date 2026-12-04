using System.Globalization;
using DavidHome.RssFeed.Optimizely.Contracts;
using DavidHome.RssFeed.Optimizely.Models;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.Web.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DavidHome.RssFeed.Tests;

[TestClass]
public class FeedMetadataTests
{
    [TestMethod]
    [DataRow("https://editorial.example/fr/article", true)]
    [DataRow("/fr/article", false)]
    [DataRow("ftp://editorial.example/fr/article", false)]
    public async Task UncategorizedContainerBuildsAFeedWithLocalizedItemMetadata(string articleUrl, bool hasWebLink)
    {
        var french = CultureInfo.GetCultureInfo("fr-CA");
        var container = new NewsFeedPage { ContentGuid = Guid.NewGuid(), ContentLink = new ContentReference(27), Name = "Nouvelles", Language = french };
        var published = new DateTime(2026, 2, 3, 14, 15, 16, DateTimeKind.Utc);
        var article = new NewsArticlePage
        {
            ContentGuid = Guid.NewGuid(), ContentLink = new ContentReference(28, 4, "editorial"),
            Name = "À découvrir", Language = french, StartPublish = published,
            Category = new CategoryList([10, 11])
        };
        var categories = Substitute.For<CategoryRepository>();
        categories.Get(10).Returns(new Category { Name = "Arts" });
        categories.Get(11).Returns((Category?)null);
        var urls = Substitute.For<IUrlResolver>();
        const string containerUrl = "https://editorial.example/fr/nouvelles";
        const string feedUrl = "https://editorial.example/fr/nouvelles/rss";
        urls.GetUrl(container.ContentLink, french.Name, Arg.Any<UrlResolverArguments>()).Returns(containerUrl);
        urls.GetUrl(article.ContentLink, french.Name, Arg.Any<UrlResolverArguments>()).Returns(articleUrl);
        var containerId = container.ContentGuid.ToString("N");
        urls.GetUrl(null!, null, Arg.Is<UrlResolverArguments>(args =>
            args.RouteValues.Values.OfType<RssFeedRoutedData>().Any(data => data.FeedId == containerId))).Returns(feedUrl);
        var config = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddFeedAdapter(config).AddDefaultOptimizelyProcessors().AddContentPageFeed<NewsFeedPage, NewsArticlePage>(config);
        services.AddSingleton(urls);
        services.AddSingleton(categories);
        services.AddSingleton(Substitute.For<IContentLanguageAccessor>());
        services.AddSingleton(Substitute.For<IOptimizelyContentAreaService>());

        var result = await CmsFeedFixture.BuildSingleFeed(services, container, article);

        Assert.AreEqual(containerId, result.Id);
        Assert.AreEqual(containerUrl, result.Feed!.Id);
        Assert.AreEqual("Nouvelles", result.Feed.Title.Text);
        Assert.AreEqual(new Uri(feedUrl), result.Feed.BaseUri);
        var item = result.Feed.Items.Single();
        Assert.AreEqual(article.Name, item.Title.Text);
        Assert.AreEqual(new DateTimeOffset(published), item.PublishDate);
        Assert.AreEqual("Arts", item.Categories.Single().Name);
        Assert.AreEqual(hasWebLink ? articleUrl : article.ContentGuid.ToString("N"), item.Id);
        CollectionAssert.AreEqual(hasWebLink ? new[] { articleUrl } : Array.Empty<string>(), item.Links.Select(link => link.Uri.ToString()).ToArray());
    }
}
