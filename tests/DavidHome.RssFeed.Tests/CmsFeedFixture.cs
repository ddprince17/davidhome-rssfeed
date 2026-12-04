using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Models;
using DavidHome.RssFeed.Optimizely.Services;
using EPiServer.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
#if CMS12
using EPiServer.Web;
#else
using EPiServer.Applications;
#endif

namespace DavidHome.RssFeed.Tests;

internal static class CmsFeedFixture
{
    public static async Task<SyndicationFeedResult> BuildSingleFeed(IServiceCollection services, NewsFeedPage container, NewsArticlePage article)
    {
        var discovery = Substitute.For<IRssFeedDiscoveryService>();
        discovery.ResolveFeeds().Returns(Discover());
        services.Replace(ServiceDescriptor.Singleton(discovery));
        using var provider = services.BuildServiceProvider();
        var feeds = new List<SyndicationFeedResult?>();
        await foreach (var feed in provider.GetRequiredService<IRssFeedBuilder>().BuildFeeds())
        {
            feeds.Add(feed);
        }
        return feeds.Single()!;

        async IAsyncEnumerable<FeedDiscoveryResult> Discover()
        {
            await Task.Yield();
            yield return new FeedDiscoveryResult { FeedContainer = container, FeedItems = [article] };
        }
    }

    public static IRssFeedServiceBuilder AddFeedAdapter(this IServiceCollection services, IConfiguration configuration)
    {
        var builder = services.AddDavidHomeRssFeed(configuration);
#if CMS12
        return builder.AddOptimizelyCms12FeedIntegration(configuration);
#else
        return builder.AddOptimizelyCms13FeedIntegration(configuration);
#endif
    }

    public static RssFeedSiteResolver CreateSiteResolver(ContentReference container)
    {
#if CMS12
        var resolver = Substitute.For<ISiteDefinitionResolver>();
        var site = new SiteDefinition { Id = new Guid(SiteKey), Name = "Editorial", SiteUrl = new Uri("https://editorial.example/") };
        resolver.GetByContent(Arg.Any<ContentReference>(), false).Returns((SiteDefinition?)null);
#else
        var resolver = Substitute.For<IApplicationResolver>();
        var site = new InProcessWebsite(SiteKey, new ContentReference(7)) { DisplayName = "Editorial" };
        resolver.GetByContent(Arg.Any<ContentReference>(), false).Returns((Application?)null);
#endif
        resolver.GetByContent(container, false).Returns(site);
        return new RssFeedSiteResolver(resolver);
    }

#if CMS12
    public const string SiteKey = "8b356d50637a4ee99ce1dbbd83fdb466";
#else
    public const string SiteKey = "editorial-site";
#endif
}

internal abstract class TestFeedPage : PageData, IContentRssFeed
{
    protected TestFeedPage()
    {
        Property.Add("PageGUID", new PropertyString());
        Property.Add("PageLink", new PropertyContentReference());
        Property.Add("PageLanguageBranch", new PropertyString());
        Property.Add("PageName", new PropertyString());
        Property.Add("PageStartPublish", new PropertyDate());
        Property.Add("PageCategory", new PropertyCategory());
    }
}

internal abstract class FeedSectionPage : TestFeedPage, IRssFeedSourceContainer;
internal sealed class NewsFeedPage : FeedSectionPage, IRssFeedSourceContainer<NewsArticlePage>;
internal sealed class NewsArticlePage : TestFeedPage, IRssFeedSourceItem<NewsFeedPage>;
