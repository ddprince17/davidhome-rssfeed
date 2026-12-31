using System.Globalization;
using System.ServiceModel.Syndication;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Contracts;
using DavidHome.RssFeed.Optimizely.Models;
using DavidHome.RssFeed.Optimizely.Models.Extensions;
using DavidHome.RssFeed.Optimizely.Models.Options;
using DavidHome.RssFeed.Optimizely.Services;
using DavidHome.RssFeed.Optimizely.Routing;
using DavidHome.RssFeed.Optimizely.Jobs;
using DavidHome.RssFeed.Services;
using EPiServer;
using EPiServer.Core;
using EPiServer.Core.Routing;
using EPiServer.Core.Routing.Pipeline;
using EPiServer.DataAbstraction;
using EPiServer.Web.Routing;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
#if CMS12
using EPiServer.Web;
#else
using EPiServer.Applications;
#endif

namespace DavidHome.RssFeed.Tests;

[TestClass]
public class RssFeedTests
{
    [TestMethod]
    public async Task SharedProcessorsBuildAFeedFromSdkFreeSourceModels()
    {
        var container = new PlainContainer();
        var item = new PlainItem();
        var content = Substitute.For<IOptimizelyContentService>();
        content.GetDetails(container).Returns(new RssContentDetails("container", "Articles", "https://example.com/articles", null, []));
        content.GetDetails(item).Returns(new RssContentDetails("item", "Article", "https://example.com/articles/one", new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc), ["News"]));
        content.GetFeedUrl("container").Returns("https://example.com/articles/rss");
        content.GetContentHtml(item, "Body").Returns("<p>Article body</p>");
        var options = OptionsMonitor(new RssFeedOptimizelyOptions { ContentAreaPropertyName = "Body" });
        var discovery = Substitute.For<IRssFeedDiscoveryService>();
        discovery.ResolveFeeds().Returns(Discover(new FeedDiscoveryResult { FeedContainer = container, FeedItems = [item], Language = "en", HostNameIdentifier = "existing-site-id" }));
        var builder = new RssFeedBuilder([discovery], [new OptimizelyContentItemProcessor(options, content)],
            [new OptimizelyContentContainerProcessor(content)], [], NullLogger<RssFeedBuilder>.Instance);
        var results = new List<SyndicationFeedResult?>();
        await foreach (var result in builder.BuildFeeds())
        {
            results.Add(result);
        }

        var feed = results.Single()!;
        Assert.AreEqual("existing-site-id", feed.HostNameIdentifier);
        Assert.AreEqual("en", feed.Language);
        Assert.AreEqual("container", feed.Id);
        Assert.AreEqual("Articles", feed.Feed!.Title.Text);
        Assert.AreEqual("https://example.com/articles/rss", feed.Feed.BaseUri.ToString());
        var article = feed.Feed.Items.Single();
        Assert.AreEqual("Article", article.Title.Text);
        Assert.AreEqual("News", article.Categories.Single().Name);
        Assert.AreEqual("<p>Article body</p>", ((TextSyndicationContent)article.Content).Text);
        Assert.AreEqual(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero), article.PublishDate);
    }

    [TestMethod]
    public void TransformingAnExistingModelPreservesItsSourceAndCustomValues()
    {
        IRssFeedSourceBase source = new PlainItem();
        var model = source.TransformToFeedItem();
        model.RssTitle = "custom";
        Assert.AreSame(source, ((IContentRssFeed)model).Content);
        Assert.AreSame(model, model.TransformToFeedItem());
        Assert.AreEqual("custom", model.RssTitle);
        Assert.AreEqual(typeof(PlainContainer), ((IFeedItemContainerIdentifiable)model).ContainerType);
    }

    [TestMethod]
    public async Task MissingCmsMetadataDoesNotReplaceTheFeedsExistingBaseUri()
    {
        var content = Substitute.For<IOptimizelyContentService>();
        var feed = new SyndicationFeed { BaseUri = new Uri("https://example.com/custom/rss") };
        await new OptimizelyContentContainerProcessor(content).PostProcess(new PlainContainer().TransformToFeedContainer(), feed);
        Assert.AreEqual("https://example.com/custom/rss", feed.BaseUri.ToString());
        content.DidNotReceiveWithAnyArgs().GetFeedUrl(default!);
    }

    [TestMethod]
    public void ContractsModelsAndProcessorsHaveNoEpiServerAssemblyReferences()
    {
        foreach (var assembly in new[] { typeof(IOptimizelyContentService).Assembly, typeof(IContentRssFeed).Assembly,
            typeof(IRssFeedBase).Assembly, typeof(OptimizelyProcessorBase).Assembly, typeof(RssFeedBuilder).Assembly })
        {
            Assert.IsFalse(assembly.GetReferencedAssemblies().Any(reference => reference.Name!.StartsWith("EPiServer", StringComparison.Ordinal)));
        }
    }

    [TestMethod]
    public void SiteResolutionKeepsEachCmsVersionsExistingIdentity()
    {
        var reference = new ContentReference(9, 4, "provider");
#if CMS12
        var resolver = Substitute.For<ISiteDefinitionResolver>();
        var site = new SiteDefinition { Id = Guid.Parse("d7413fde-7fd1-4560-b880-034515b7781c"), Name = "Editorial", SiteUrl = new Uri("https://example.com/") };
        resolver.GetByContent(reference, false).Returns(site);
        var expected = site.Id.ToString("N");
#else
        var resolver = Substitute.For<IApplicationResolver>();
        var site = new InProcessWebsite("editorial", new(7)) { DisplayName = "Editorial" };
        resolver.GetByContent(reference, false).Returns(site);
        var expected = site.Name;
#endif
        var sites = new RssFeedSiteResolver(resolver);
        Assert.AreEqual(expected, sites.GetId(reference));
        resolver.Received().GetByContent(reference, false);
    }

    [TestMethod]
    [DataRow("rss/latest", true, "")]
    [DataRow("rss/latest/tail", true, "tail")]
    [DataRow("rss", false, "rss")]
    [DataRow("rss/latest-news", false, "rss/latest-news")]
    public void NativePartialRouterPreservesPathConsumption(string path, bool handled, string remaining)
    {
        var model = new NativeContainer { ContentGuid = Guid.NewGuid() };
        var router = new RssFeedPartialRouter<NativeContainer>(OptionsMonitor(new RssFeedOptimizelyOptions { FeedRelativeUrl = "rss/latest" }), Substitute.For<IContentLoader>());
        var context = new UrlResolverContext(new Uri("https://example.com/" + path)) { RemainingSegments = path.AsMemory() };
        var data = router.RoutePartial(model, context) as RssFeedRoutedData;
        Assert.AreEqual(handled, data is not null);
        Assert.AreEqual(remaining, context.RemainingSegments.ToString());
        if (data is not null)
        {
            Assert.AreEqual(model.ContentGuid.ToString("N"), data.FeedId);
        }
    }

    [TestMethod]
    public void NativeOutgoingRouterPreservesProviderAndVersion()
    {
        var model = new NativeContainer { ContentGuid = Guid.NewGuid(), ContentLink = new ContentReference(123, 4, "provider") };
        var loader = Substitute.For<IContentLoader>();
        loader.TryGet(model.ContentGuid, out Arg.Any<NativeContainer>()).Returns(call =>
        {
            call[1] = model;
            return true;
        });
        var router = new RssFeedPartialRouter<NativeContainer>(OptionsMonitor(new()), loader);
        var result = router.GetPartialVirtualPath(new RssFeedRoutedData { FeedId = model.ContentGuid.ToString("N") }, new UrlGeneratorContext(model.ContentLink));
        Assert.AreSame(model.ContentLink, result!.BasePathRoot);
        Assert.AreEqual("rss", result.PartialVirtualPath);
    }

    [TestMethod]
    public void NativeHtmlRenderingRestoresTheLanguageAfterAnException()
    {
        var languages = Substitute.For<IContentLanguageAccessor>();
        var original = CultureInfo.GetCultureInfo("en");
        languages.Language = original;
        var area = Substitute.For<IOptimizelyContentAreaService>();
        area.RenderAsString(Arg.Any<object?>(), Arg.Any<IEnumerable<KeyValuePair<string, object?>>?>()).Returns(_ => throw new InvalidOperationException("render failed"));
        var model = new NativeContainer { Language = CultureInfo.GetCultureInfo("fr") };
        var service = new OptimizelyContentService(languages, area, Substitute.For<IUrlResolver>(), Substitute.For<CategoryRepository>());
        Assert.ThrowsExactly<InvalidOperationException>(() => service.GetContentHtml(model, "Body"));
        Assert.AreEqual(original, languages.Language);
    }

    [TestMethod]
    public void ScheduledJobRetainsItsIdentityAndCmsSpecificRegistrationAttribute()
    {
#if CMS12
        const string name = "ScheduledPlugInAttribute";
#else
        const string name = "ScheduledJobAttribute";
#endif
        var attribute = typeof(RssFeedGeneratorScheduledJob).GetCustomAttributesData().Single(value => value.AttributeType.Name == name);
        Assert.AreEqual("7F803FF7-FE55-49B9-B8D0-BEE5B8FCEDA9", attribute.NamedArguments.Single(argument => argument.MemberName == "GUID").TypedValue.Value);
    }

    private static IOptionsMonitor<RssFeedOptimizelyOptions> OptionsMonitor(RssFeedOptimizelyOptions options)
    {
        var monitor = Substitute.For<IOptionsMonitor<RssFeedOptimizelyOptions>>();
        monitor.CurrentValue.Returns(options);
        monitor.Get(Arg.Any<string>()).Returns(options);
        return monitor;
    }
    private static async IAsyncEnumerable<FeedDiscoveryResult> Discover(FeedDiscoveryResult result)
    {
        await Task.Yield();
        yield return result;
    }
    public sealed class PlainContainer : IRssFeedSourceContainer<PlainItem>, IContentRssFeed;
    public sealed class PlainItem : IRssFeedSourceItem<PlainContainer>, IContentRssFeed;
    public sealed class NativeContainer : PageData, IContentRssFeed
    {
        public NativeContainer()
        {
            Property.Add("PageGUID", new PropertyString());
            Property.Add("PageLink", new PropertyContentReference());
            Property.Add("PageLanguageBranch", new PropertyString());
        }
    }
}
