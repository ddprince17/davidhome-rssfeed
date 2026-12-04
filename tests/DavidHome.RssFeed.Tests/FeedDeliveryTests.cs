using System.Globalization;
using System.ServiceModel.Syndication;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Controllers;
using DavidHome.RssFeed.Optimizely.Jobs;
using DavidHome.RssFeed.Optimizely.Models;
using EPiServer;
using EPiServer.Core;
using EPiServer.Web.Routing;
using EPiServer.Web.Routing.Matching;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;

namespace DavidHome.RssFeed.Tests;

[TestClass]
public class FeedDeliveryTests
{
    [TestMethod]
    public async Task ScheduledJobSavesEveryLanguageToEveryProviderUsingTheInternalId()
    {
        var id = Guid.NewGuid().ToString("N");
        var english = new SyndicationFeed { Id = "https://editorial.example/en/news" };
        var french = new SyndicationFeed { Id = "https://editorial.example/fr/nouvelles" };
        var builder = Substitute.For<IRssFeedBuilder>();
        builder.BuildFeeds().Returns(Feeds());
        var first = Substitute.For<IRssFeedStorageProvider>();
        var second = Substitute.For<IRssFeedStorageProvider>();

        new RssFeedGeneratorScheduledJob(builder, [first, second]).Execute();

        foreach (var provider in new[] { first, second })
        {
            await provider.Received(1).Save(english, id, "en", CmsFeedFixture.SiteKey);
            await provider.Received(1).Save(french, id, "fr", CmsFeedFixture.SiteKey);
            await provider.ReceivedWithAnyArgs(2).Save(default);
        }

        async IAsyncEnumerable<SyndicationFeedResult?> Feeds()
        {
            yield return new SyndicationFeedResult { Feed = english, Id = id, Language = "en", HostNameIdentifier = CmsFeedFixture.SiteKey };
            await Task.Yield();
            yield return null;
            yield return new SyndicationFeedResult { Feed = french, Id = id, Language = "fr", HostNameIdentifier = CmsFeedFixture.SiteKey };
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ControllerReadsTheLocalizedFeedFromTheFirstAvailableProvider(bool knownSite)
    {
        var container = new NewsFeedPage
        {
            ContentGuid = Guid.NewGuid(),
            ContentLink = new ContentReference(27, 4, "editorial"),
            Language = CultureInfo.GetCultureInfo("fr-CA")
        };
        var id = container.ContentGuid.ToString("N");
        var routed = new RssFeedRoutedData { FeedId = id };
        var feature = Substitute.For<IContentRouteFeature>();
#if CMS12
        feature.RoutedContentData.Returns(new ContentRouteData(container, "fr-CA", "", routed, null));
#else
        feature.RoutedContentData.Returns(new ContentRouteData(container, "fr-CA", "", routed, null, null, null));
#endif
        var context = new DefaultHttpContext();
        context.Features.Set(feature);
        var loader = Substitute.For<IContentLoader>();
        loader.TryGet(container.ContentGuid, out Arg.Any<IContent>()).Returns(call =>
        {
            call[1] = container;
            return true;
        });
        var sites = CmsFeedFixture.CreateSiteResolver(knownSite ? container.ContentLink : new ContentReference(99));
        var missing = Substitute.For<IRssFeedStorageProvider>();
        var available = Substitute.For<IRssFeedStorageProvider>();
        var later = Substitute.For<IRssFeedStorageProvider>();
        using var stream = new MemoryStream("<rss/>"u8.ToArray());
        missing.GetSavedStream(id, "fr-CA", CmsFeedFixture.SiteKey).Returns((Stream?)null);
        available.GetSavedStream(id, "fr-CA", CmsFeedFixture.SiteKey).Returns(stream);
        var controller = new RssFeedDataController([missing, available, later], loader, sites)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };

        var result = await controller.Index();

        if (knownSite)
        {
            Assert.IsInstanceOfType<FileStreamResult>(result);
            var file = (FileStreamResult)result;
            Assert.AreEqual("text/xml", file.ContentType);
            Assert.AreSame(stream, file.FileStream);
            Received.InOrder(() =>
            {
                missing.GetSavedStream(id, "fr-CA", CmsFeedFixture.SiteKey);
                available.GetSavedStream(id, "fr-CA", CmsFeedFixture.SiteKey);
            });
        }
        else
        {
            Assert.IsInstanceOfType<NotFoundResult>(result);
            await missing.DidNotReceiveWithAnyArgs().GetSavedStream(default!, default, default);
            await available.DidNotReceiveWithAnyArgs().GetSavedStream(default!, default, default);
        }
        await later.DidNotReceiveWithAnyArgs().GetSavedStream(default!, default, default);
    }
}
