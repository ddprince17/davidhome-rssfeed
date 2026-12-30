using System.ServiceModel.Syndication;
using DavidHome.Optimizely.JobLogger;
using DavidHome.Optimizely.JobLogger.Models;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Jobs;
using DavidHome.RssFeed.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DavidHome.RssFeed.Tests;

[TestClass]
public class FeedJobTests
{
    [TestMethod]
    public async Task ConcurrentExecutionsSharingAProviderKeepTheirLogsAndCancellationSeparate()
    {
        await using var first = new FeedJobReport();
        await using var second = new FeedJobReport();
        var firstStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var builder = new SingleFeed();
        var storage = new JobStorage(async (logger, token) =>
        {
            if (ReferenceEquals(logger, first.Logger))
            {
                logger.LogInformation("First write started.");
                firstStarted.SetResult();
                await Task.Delay(TimeSpan.FromSeconds(15), token);
                return;
            }

            Assert.AreSame(second.Logger, logger);
            logger.LogInformation("Second write started.");
            secondStarted.SetResult();
            await resume.Task.WaitAsync(TimeSpan.FromSeconds(15), token);
            logger.LogInformation("Second write finished.");
        });

        var stopping = new RssFeedGeneratorScheduledJob(builder, [storage], first.Logger);
        var continuing = new RssFeedGeneratorScheduledJob(builder, [storage], second.Logger);
        var stopped = Task.Run(stopping.Execute);
        await firstStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var running = Task.Run(continuing.Execute);
        try
        {
            await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            stopping.Stop();
            StringAssert.Contains(await stopped.WaitAsync(TimeSpan.FromSeconds(10)), "Cancelled");
        }
        finally
        {
            resume.TrySetResult();
        }

        StringAssert.Contains(await running.WaitAsync(TimeSpan.FromSeconds(10)), "Succeeded");
        Assert.AreNotEqual(first.Logger.ExecutionId, second.Logger.ExecutionId);
        Assert.IsTrue(first.Entries.Any(entry => entry.Message == "First write started."));
        Assert.IsFalse(first.Entries.Any(entry => entry.Message.StartsWith("Second write")));
        Assert.IsTrue(second.Entries.Any(entry => entry.Message == "Second write finished."));
        Assert.IsFalse(second.Entries.Any(entry => entry.Message.StartsWith("First write")));
    }

    [TestMethod]
    public async Task StopCancelsTheActiveWriteAndSkipsLaterProviders()
    {
        await using var report = new FeedJobReport();
        var started = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = new JobStorage((logger, token) =>
        {
            Assert.AreSame(report.Logger, logger);
            started.SetResult(token);
            return Task.Delay(TimeSpan.FromSeconds(15), token);
        });
        var second = new JobStorage((_, _) => throw new AssertFailedException("The next write should never start."));
        var job = new RssFeedGeneratorScheduledJob(new SingleFeed(), [first, second], report.Logger);

        var execution = Task.Run(job.Execute);
        var token = await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(report.Logger.CancellationToken, token);
        job.Stop();
        var summary = await execution.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsTrue(token.IsCancellationRequested);
        Assert.AreEqual(JobRunOutcome.Cancelled, report.Logger.Execution.Run!.Outcome);
        StringAssert.Contains(summary, "Cancelled");
        StringAssert.Contains(summary, "View logs (Test)");
        Assert.IsFalse(summary.Contains("Storage writes:"));
    }

    [TestMethod]
    public async Task FailedWriteIsSavedInTheJobReportAndRethrownToCms()
    {
        await using var report = new FeedJobReport();
        var failure = new IOException("Unable to save this feed.");
        var storage = new JobStorage((logger, _) =>
        {
            logger.LogWarning("Feed destination is offline.");
            return Task.FromException(failure);
        });
        var job = new RssFeedGeneratorScheduledJob(new SingleFeed(), [storage], report.Logger);

        var error = await Assert.ThrowsExceptionAsync<JobExecutionException>(() => Task.Run(job.Execute));

        Assert.AreSame(failure, error.OriginalException);
        Assert.AreEqual(JobRunOutcome.Failed, report.Logger.Execution.Run!.Outcome);
        StringAssert.Contains(error.Message, "View logs (Test)");
        StringAssert.Contains(error.Message, failure.Message);
        Assert.IsTrue(report.Entries.Any(entry => entry.Level == LogLevel.Warning && entry.Message == "Feed destination is offline."));
        Assert.IsTrue(report.Entries.Any(entry => entry.Level == LogLevel.Error && entry.Exception!.Contains(failure.Message)));
    }

    [TestMethod]
    public async Task BuilderWarningsFromLegacyDiscoveryReachTheSameReport()
    {
        await using var report = new FeedJobReport();
        var builder = new RssFeedBuilder([new LegacyDiscovery()], [], [], NullLogger<RssFeedBuilder>.Instance);
        var storage = new JobStorage((_, _) => throw new AssertFailedException("Invalid feeds should be skipped."));
        var job = new RssFeedGeneratorScheduledJob(builder, [storage], report.Logger);

        var summary = await Task.Run(job.Execute);

        StringAssert.Contains(summary, "RSS feeds generated: 0. Storage writes: 0.");
        var warning = report.Entries.Single(entry => entry.Level == LogLevel.Warning);
        StringAssert.Contains(warning.Message, "feed container source");
        Assert.AreEqual(typeof(RssFeedGeneratorScheduledJob).FullName, warning.Category);
    }

    [TestMethod]
    public async Task AStopDuringDiscoveryPreventsProcessingTheNextResult()
    {
        await using var report = new FeedJobReport();
        var discovery = new StoppingDiscovery((logger, token) =>
        {
            Assert.AreSame(report.Logger, logger);
            Assert.AreEqual(report.Logger.CancellationToken, token);
            report.Logger.Execution.RequestCancellation();
        });
        var builder = new RssFeedBuilder([discovery], [], [], NullLogger<RssFeedBuilder>.Instance);
        var storage = new JobStorage((_, _) => throw new AssertFailedException("Nothing should be saved."));
        var job = new RssFeedGeneratorScheduledJob(builder, [storage], report.Logger);

        var summary = await Task.Run(job.Execute);

        StringAssert.Contains(summary, "Cancelled");
        Assert.IsFalse(report.Entries.Any(entry => entry.Message.Contains("feed container source")));
    }

    private sealed class SingleFeed : IRssFeedBuilder
    {
        public async IAsyncEnumerable<SyndicationFeedResult?> BuildFeeds()
        {
            await Task.Yield();
            yield return new SyndicationFeedResult { Feed = new SyndicationFeed { Id = "news" } };
        }
    }

    private sealed class JobStorage(Func<ILogger, CancellationToken, Task> save) : IRssFeedStorageProvider
    {
        public Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier,
            ILogger logger, CancellationToken cancellationToken) => save(logger, cancellationToken);

        public Task Save(SyndicationFeed? feed, string? internalId, string? language, string? hostNameIdentifier) => throw new NotSupportedException();
        public Task<Stream?> GetSavedStream(string id, string? language, string? hostNameIdentifier) => throw new NotSupportedException();
    }

    private sealed class UnprocessedContainer : IRssFeedSourceContainer;

    private sealed class LegacyDiscovery : IRssFeedDiscoveryService
    {
        public async IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds()
        {
            await Task.Yield();
            yield return new FeedDiscoveryResult { FeedContainer = new UnprocessedContainer(), FeedItems = [] };
        }
    }

    private sealed class StoppingDiscovery(Action<ILogger, CancellationToken> stop) : IRssFeedDiscoveryService
    {
        public IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds(ILogger logger, CancellationToken cancellationToken)
        {
            stop(logger, cancellationToken);
            return new LegacyDiscovery().ResolveFeeds();
        }

        public IAsyncEnumerable<FeedDiscoveryResult> ResolveFeeds() => throw new NotSupportedException();
    }
}
