using System.Collections.Concurrent;
using DavidHome.Optimizely.JobLogger.Contracts;
using DavidHome.Optimizely.JobLogger.Models;
using DavidHome.RssFeed.Optimizely.Jobs;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DavidHome.RssFeed.Tests;

internal sealed class FeedJobReport : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;

    public IJobLogger<RssFeedGeneratorScheduledJob> Logger { get; }
    public ConcurrentQueue<JobLogEntry> Entries { get; } = new();

    public FeedJobReport()
    {
        var writer = Substitute.For<IJobLogWriter>();
        writer.WriteAsync(Arg.Any<IReadOnlyList<JobLogEntry>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            foreach (var entry in call.Arg<IReadOnlyList<JobLogEntry>>())
            {
                Entries.Enqueue(entry);
            }
            return Task.CompletedTask;
        });
        var storage = Substitute.For<IJobLogStorage>();
        storage.Name.Returns("Test");
        storage.CreateWriterAsync(Arg.Any<JobRun>(), Arg.Any<CancellationToken>()).Returns(writer);
        var urls = Substitute.For<IJobLogUrlProvider>();
        urls.GetViewerUrl(Arg.Any<Guid>(), "Test").Returns(call => $"/reports/{call.Arg<Guid>()}");

        var services = new ServiceCollection();
        services.AddJobLoggerCore();
        services.AddSingleton(storage);
        services.AddSingleton(urls);
        _provider = services.BuildServiceProvider(validateScopes: true);
        _scope = _provider.CreateAsyncScope();
        Logger = _scope.ServiceProvider.GetRequiredService<IJobLogger<RssFeedGeneratorScheduledJob>>();
    }

    public async ValueTask DisposeAsync()
    {
        await _scope.DisposeAsync();
        await _provider.DisposeAsync();
    }
}
