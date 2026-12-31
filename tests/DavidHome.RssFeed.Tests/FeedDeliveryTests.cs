using System.Globalization;
using System.ServiceModel.Syndication;
using DavidHome.Optimizely.JobLogger.Contracts;
using DavidHome.Optimizely.JobLogger.Models;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Controllers;
using DavidHome.RssFeed.Optimizely.Jobs;
using DavidHome.RssFeed.Optimizely.Models;
using DavidHome.RssFeed.Services;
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
        await using var report = new FeedJobReport();
        var first = new LegacyStorage();
        var second = new LegacyStorage();
        var builder = new LocalizedBuilder(Feeds(), [first, second], report.Logger);

        var job = new RssFeedGeneratorScheduledJob(builder, report.Logger);
        var statuses = new List<string>();
        job.StatusChanged += (_, args) => statuses.Add(args.Message);
        var summary = await Task.Run(job.Execute);

        Assert.AreEqual(1, statuses.Count);
        StringAssert.Contains(statuses[0], $"/reports/{report.Logger.ExecutionId}");
        StringAssert.Contains(summary, "RSS feeds generated: 2. Storage writes: 4.");
        StringAssert.Contains(summary, "View logs (Test)");
        StringAssert.Contains(summary, $"/reports/{report.Logger.ExecutionId}");
        Assert.AreEqual(JobRunOutcome.Succeeded, report.Logger.Execution.Run!.Outcome);

        foreach (var provider in new[] { first, second })
        {
            Assert.AreEqual(2, provider.Writes.Count);
            Assert.AreEqual((english, id, "en", CmsFeedFixture.SiteKey), provider.Writes[0]);
            Assert.AreEqual((french, id, "fr", CmsFeedFixture.SiteKey), provider.Writes[1]);
        }

        async IAsyncEnumerable<SyndicationFeedResult?> Feeds()
        {
            yield return new SyndicationFeedResult { Feed = english, Id = id, Language = "en", HostNameIdentifier = CmsFeedFixture.SiteKey };
            await Task.Yield();
            yield return null;
            yield return new SyndicationFeedResult { Feed = french, Id = id, Language = "fr", HostNameIdentifier = CmsFeedFixture.SiteKey };
        }
    }

    private sealed class LocalizedBuilder(IAsyncEnumerable<SyndicationFeedResult?> results, IEnumerable<IRssFeedStorageProvider> providers,
        IJobLogger<RssFeedGeneratorScheduledJob> logger) : RssFeedBuilder<IJobLogger<RssFeedGeneratorScheduledJob>>([], [], [], providers, logger)
    {
        public override IAsyncEnumerable<SyndicationFeedResult?> BuildFeeds(CancellationToken cancellationToken = default) => results;
    }

    private sealed class LegacyStorage : IRssFeedStorageProvider
    {
        public List<(SyndicationFeed? Feed, string? Id, string? Language, string? Host)> Writes { get; } = [];

        public Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier)
        {
            Writes.Add((feed, internalId, language, hostNameIdentifier));
            return Task.CompletedTask;
        }

        public Task<Stream?> GetSavedStream(string id, string? language, string? hostNameIdentifier) => throw new NotSupportedException();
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
