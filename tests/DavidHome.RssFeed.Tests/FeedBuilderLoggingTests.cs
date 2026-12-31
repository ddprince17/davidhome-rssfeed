using System.ServiceModel.Syndication;
using DavidHome.Optimizely.JobLogger.Contracts;
using DavidHome.Optimizely.JobLogger.Models;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Optimizely.Jobs;
using DavidHome.RssFeed.Services;
using DavidHome.RssFeed.Storage.AzureBlob;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DavidHome.RssFeed.Tests;

[TestClass]
public class FeedBuilderLoggingTests
{
    [TestMethod]
    public void BuilderReceivesItsLoggerAndProvidersThroughInjectionAndOnlyAcceptsCancellationPerCall()
    {
        foreach (var type in new[] { typeof(IRssFeedBuilder), typeof(IRssFeedBuilder<ILogger>), typeof(RssFeedBuilder), typeof(RssFeedBuilder<ILogger>) })
        {
            Assert.IsFalse(type.GetProperties().Any(property => typeof(ILogger).IsAssignableFrom(property.PropertyType)));
            foreach (var method in type.GetMethods().Where(method => method.Name is "BuildFeeds" or "GenerateAsync"))
            {
                var parameter = method.GetParameters().Single();
                Assert.AreEqual(typeof(CancellationToken), parameter.ParameterType);
                Assert.IsTrue(parameter.IsOptional);
            }

            foreach (var constructor in type.GetConstructors())
            {
                Assert.IsTrue(constructor.GetParameters().Any(parameter => parameter.ParameterType == typeof(IEnumerable<IRssFeedStorageProvider>)));
                Assert.IsTrue(constructor.GetParameters().Any(parameter => typeof(ILogger).IsAssignableFrom(parameter.ParameterType)));
            }
        }

        var parameters = typeof(RssFeedGeneratorScheduledJob).GetConstructors().Single().GetParameters().Select(parameter => parameter.ParameterType).ToArray();
        CollectionAssert.AreEqual(new[] { typeof(IRssFeedBuilder<IJobLogger<RssFeedGeneratorScheduledJob>>), typeof(IJobLogger<RssFeedGeneratorScheduledJob>) },
            parameters);
    }

    [TestMethod]
    public async Task MissingStoragePreventsGenerationBeforeDiscoveryButStillAllowsBuildingFeeds()
    {
        var services = new ServiceCollection();
        var feed = new TestFeed();
        services.AddDavidHomeRssFeed(new ConfigurationBuilder().Build());
        services.AddSingleton<IRssFeedDiscoveryService>(feed);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        var builder = provider.GetRequiredService<IRssFeedBuilder<ILogger<TestFeed>>>();

        var error = await Assert.ThrowsExceptionAsync<InvalidOperationException>(() => builder.GenerateAsync());
        StringAssert.Contains(error.Message, "storage provider");
        Assert.IsNull(feed.DiscoveryLogger);

        var ids = new List<string?>();
        await foreach (var result in builder.BuildFeeds())
        {
            ids.Add(result?.Id);
        }

        CollectionAssert.AreEqual(new[] { "news" }, ids);
        Assert.IsNull(feed.StorageLogger);
    }

    [TestMethod]
    public async Task GenerationUsesEachProviderOnceInRegistrationOrderWithinTheCurrentScope()
    {
        var services = new ServiceCollection();
        var writes = new List<TestFeed>();
        services.AddDavidHomeRssFeed(new ConfigurationBuilder().Build());
        services.AddSingleton<IRssFeedDiscoveryService, TestFeed>();
        services.AddScoped<IRssFeedStorageProvider>(_ => new TestFeed { OnSave = writes.Add });
        services.AddScoped<IRssFeedStorageProvider>(_ => new TestFeed { OnSave = writes.Add });
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();
        var firstProviders = first.ServiceProvider.GetServices<IRssFeedStorageProvider>().ToArray();
        var secondProviders = second.ServiceProvider.GetServices<IRssFeedStorageProvider>().ToArray();

        await first.ServiceProvider.GetRequiredService<IRssFeedBuilder>().GenerateAsync();
        CollectionAssert.AreEqual(firstProviders, writes);
        writes.Clear();
        await second.ServiceProvider.GetRequiredService<IRssFeedBuilder<ILogger<TestFeed>>>().GenerateAsync();
        CollectionAssert.AreEqual(secondProviders, writes);
        Assert.AreNotSame(firstProviders[0], secondProviders[0]);
    }

    [TestMethod]
    public async Task OrdinaryGenerationUsesMicrosoftLoggingWithoutAJobOrARegisteredBareLogger()
    {
        var services = new ServiceCollection();
        var feed = new TestFeed();
        services.AddDavidHomeRssFeed(new ConfigurationBuilder().Build());
        services.AddSingleton<IRssFeedDiscoveryService>(feed);
        services.AddSingleton<IRssFeedStorageProvider>(feed);
        using var provider = services.BuildServiceProvider(validateScopes: true);

        var builder = provider.GetRequiredService<IRssFeedBuilder>();
        var category = provider.GetRequiredService<ILogger<RssFeedBuilder>>();
        Assert.IsNull(provider.GetService<ILogger>());
        Assert.IsNull(provider.GetService<IJobLogger<RssFeedGeneratorScheduledJob>>());
        Assert.ThrowsException<InvalidOperationException>(() => provider.GetRequiredService<IRssFeedBuilder<IJobLogger<RssFeedGeneratorScheduledJob>>>());
        using var stop = new CancellationTokenSource();
        await builder.GenerateAsync(stop.Token);
        Assert.AreSame(category, feed.StorageLogger);
        Assert.AreEqual(stop.Token, feed.DiscoveryToken);
        Assert.AreEqual(stop.Token, feed.StorageToken);

        var bare = provider.GetServices<IRssFeedBuilder<ILogger>>().Single();
        await bare.GenerateAsync();
        Assert.AreSame(category, feed.DiscoveryLogger);
        Assert.AreSame(category, feed.StorageLogger);

        var typed = provider.GetRequiredService<IRssFeedBuilder<ILogger<TestFeed>>>();
        await typed.GenerateAsync(stop.Token);
        var selected = provider.GetRequiredService<ILogger<TestFeed>>();
        Assert.AreSame(selected, feed.DiscoveryLogger);
        Assert.AreSame(selected, feed.StorageLogger);
        Assert.AreEqual(stop.Token, feed.DiscoveryToken);
        Assert.AreEqual(stop.Token, feed.StorageToken);
    }

    [TestMethod]
    public async Task CustomLoggerCanBeSelectedWithoutReplacingTheDefaultCategory()
    {
        var services = new ServiceCollection();
        var feed = new TestFeed();
        var custom = new RecordingLogger<TestFeed>();
        services.AddSingleton<ILogger>(custom);
        services.AddSingleton(custom);
        services.AddDavidHomeRssFeed(new ConfigurationBuilder().Build());
        services.AddSingleton<IRssFeedDiscoveryService>(feed);
        services.AddSingleton<IRssFeedStorageProvider>(feed);
        using var provider = services.BuildServiceProvider();

        var builder = provider.GetServices<IRssFeedBuilder<ILogger>>().Single();
        await foreach (var result in builder.BuildFeeds())
        {
            Assert.AreEqual("news", result!.Id);
        }

        Assert.AreSame(custom, feed.DiscoveryLogger);
        Assert.IsTrue(custom.Messages.Any(message => message.StartsWith("Built RSS feed")));
        await provider.GetRequiredService<IRssFeedBuilder<RecordingLogger<TestFeed>>>().GenerateAsync();
        Assert.AreSame(custom, feed.StorageLogger);
        await provider.GetRequiredService<IRssFeedBuilder>().GenerateAsync();
        Assert.AreSame(provider.GetRequiredService<ILogger<RssFeedBuilder>>(), feed.StorageLogger);
    }

    [TestMethod]
    public async Task AzureStorageCanBeUsedDirectlyWithItsOwnCategoryOrTheSelectedLogger()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Blobs"] = "UseDevelopmentStorage=true"
        }).Build();
        var category = new RecordingLogger<BlobRssFeedStorageProvider>();
        var custom = new RecordingLogger<TestFeed>();
        await using var report = new FeedJobReport(services =>
        {
            services.AddSingleton<ILogger<BlobRssFeedStorageProvider>>(category);
            services.AddSingleton(custom);
            services.AddDavidHomeRssFeed(config).AddAzureBlobStorage(config.GetSection("Blobs"));
        });
        var services = report.Services;
        await services.GetServices<IRssFeedStorageProvider>().Single().Save(null);
        await services.GetServices<IRssFeedStorageProvider<ILogger>>().Single().Save(null);
        Assert.AreEqual(2, category.Messages.Count(message => message.Contains("unique feed ID")));
        var storage = services.GetRequiredService<IRssFeedStorageProvider<RecordingLogger<TestFeed>>>();
        await storage.Save(null);
        Assert.IsTrue(custom.Messages.Single().Contains("unique feed ID"));

        var scheduled = services.GetRequiredService<IRssFeedStorageProvider<IJobLogger<RssFeedGeneratorScheduledJob>>>();
        await report.Logger.Execution.BeginAsync(typeof(RssFeedGeneratorScheduledJob));
        await scheduled.Save(null);
        await report.Logger.Execution.CompleteAsync(JobRunOutcome.Failed);
        Assert.IsTrue(report.Entries.Any(entry => entry.Level == LogLevel.Error && entry.Message.Contains("unique feed ID")));
        await Assert.ThrowsExceptionAsync<OperationCanceledException>(() =>
            scheduled.Save(new SyndicationFeed(), "news", "en", "site", new CancellationToken(canceled: true)));
    }

    [TestMethod]
    public async Task ScheduledJobAndServicesUseTheSameScopedReportWithoutChangingOrdinaryGeneration()
    {
        var feed = new TestFeed();
        await using var report = new FeedJobReport(services =>
        {
            services.AddFeedAdapter(new ConfigurationBuilder().Build());
            services.AddSingleton<IRssFeedDiscoveryService>(feed);
            services.AddSingleton<IRssFeedStorageProvider>(feed);
        });
        var services = report.Services;
        await using var otherScope = services.CreateAsyncScope();
        var other = otherScope.ServiceProvider.GetRequiredService<IJobLogger<RssFeedGeneratorScheduledJob>>();
        Assert.AreNotSame(report.Logger, other);

        await services.GetRequiredService<IRssFeedBuilder>().GenerateAsync();
        Assert.IsNull(report.Logger.ExecutionId);
        Assert.AreNotSame(report.Logger, feed.StorageLogger);

        var job = services.GetRequiredService<RssFeedGeneratorScheduledJob>();
        var summary = await Task.Run(job.Execute);
        StringAssert.Contains(summary, "RSS feeds generated: 1. Storage writes: 1.");
        Assert.AreSame(report.Logger, feed.DiscoveryLogger);
        Assert.AreSame(report.Logger, feed.StorageLogger);
        Assert.AreEqual(feed.DiscoveryToken, feed.StorageToken);
        Assert.IsTrue(feed.StorageToken.CanBeCanceled);
        Assert.IsTrue(report.Entries.Any(entry => entry.Message == "Discovering news."));
        Assert.AreEqual(1, report.Entries.Count(entry => entry.Message.StartsWith("Built RSS feed")));
        Assert.IsTrue(report.Entries.Any(entry => entry.Message == "Stored news."));
        Assert.IsNull(other.ExecutionId);
    }

    [TestMethod]
    public async Task TwoJobTypesAndAnOrdinaryPublisherKeepTheirEntriesSeparateInOneScope()
    {
        await using var report = new FeedJobReport(services =>
        {
            services.AddDavidHomeRssFeed(new ConfigurationBuilder().Build());
            services.AddTransient<IRssFeedDiscoveryService, TestFeed>();
            services.AddTransient<IRssFeedStorageProvider, TestFeed>();
        });
        var first = report.Builder;
        var second = report.Services.GetRequiredService<IRssFeedBuilder<IJobLogger<TestFeed>>>();
        var ordinary = report.Services.GetRequiredService<IRssFeedBuilder>();
        var firstLogger = report.Logger;
        var secondLogger = report.Services.GetRequiredService<IJobLogger<TestFeed>>();
        var firstRun = await firstLogger.Execution.BeginAsync(typeof(RssFeedGeneratorScheduledJob));
        var secondRun = await secondLogger.Execution.BeginAsync(typeof(TestFeed));
        Assert.AreNotEqual(firstRun.Id, secondRun.Id);

        await Task.WhenAll(first.GenerateAsync(), second.GenerateAsync(), ordinary.GenerateAsync());
        await Task.WhenAll(firstLogger.Execution.CompleteAsync(JobRunOutcome.Succeeded), secondLogger.Execution.CompleteAsync(JobRunOutcome.Succeeded));

        foreach (var run in new[] { firstRun, secondRun })
        {
            var entries = report.EntriesFor(run.Id);
            Assert.AreEqual(1, entries.Count(entry => entry.Message.StartsWith("Built RSS feed")));
            Assert.AreEqual(1, entries.Count(entry => entry.Message == "Stored news."));
            Assert.IsTrue(entries.All(entry => entry.Category == run.JobType));
        }
    }

    [TestMethod]
    public async Task CancelledGenerationDoesNotStartDiscoveryOrStorage()
    {
        var services = new ServiceCollection();
        var feed = new TestFeed();
        services.AddDavidHomeRssFeed(new ConfigurationBuilder().Build());
        services.AddSingleton<IRssFeedDiscoveryService>(feed);
        services.AddSingleton<IRssFeedStorageProvider>(feed);
        using var provider = services.BuildServiceProvider();
        var builder = provider.GetRequiredService<IRssFeedBuilder<ILogger<TestFeed>>>();
        var cancelled = new CancellationToken(canceled: true);

        await Assert.ThrowsExceptionAsync<OperationCanceledException>(() => builder.GenerateAsync(cancelled));
        Assert.IsNull(feed.DiscoveryLogger);
        Assert.IsNull(feed.StorageLogger);
    }
}
