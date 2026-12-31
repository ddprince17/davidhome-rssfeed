using System.Collections.Concurrent;
using DavidHome.Optimizely.JobLogger.Contracts;
using DavidHome.Optimizely.JobLogger.Models;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Optimizely.Jobs;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace DavidHome.RssFeed.Tests;

internal sealed class FeedJobReport : IAsyncDisposable
{
    private readonly ServiceProvider _provider;
    private readonly AsyncServiceScope _scope;
    private readonly ConcurrentDictionary<Guid, ConcurrentQueue<JobLogEntry>> _reports = new();

    public IServiceProvider Services => _scope.ServiceProvider;
    public IRssFeedBuilder<IJobLogger<RssFeedGeneratorScheduledJob>> Builder =>
        Services.GetRequiredService<IRssFeedBuilder<IJobLogger<RssFeedGeneratorScheduledJob>>>();
    public IJobLogger<RssFeedGeneratorScheduledJob> Logger { get; }
    public IReadOnlyCollection<JobLogEntry> Entries => EntriesFor(Logger.ExecutionId!.Value);
    public IReadOnlyCollection<JobLogEntry> EntriesFor(Guid runId) => _reports[runId];

    private IJobLogWriter CreateWriter(Guid runId)
    {
        var entries = _reports.GetOrAdd(runId, _ => new ConcurrentQueue<JobLogEntry>());
        var writer = Substitute.For<IJobLogWriter>();
        writer.WriteAsync(Arg.Any<IReadOnlyList<JobLogEntry>>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            foreach (var entry in call.Arg<IReadOnlyList<JobLogEntry>>())
            {
                entries.Enqueue(entry);
            }
            return Task.CompletedTask;
        });
        return writer;
    }

    public FeedJobReport(Action<IServiceCollection>? configure = null)
    {
        var storage = Substitute.For<IJobLogStorage>();
        storage.Name.Returns("Test");
        storage.CreateWriterAsync(Arg.Any<JobRun>(), Arg.Any<CancellationToken>()).Returns(call => CreateWriter(call.Arg<JobRun>().Id));
        var urls = Substitute.For<IJobLogUrlProvider>();
        urls.GetViewerUrl(Arg.Any<Guid>(), "Test").Returns(call => $"/reports/{call.Arg<Guid>()}");

        var services = new ServiceCollection();
        services.AddJobLoggerCore();
        services.AddSingleton(storage);
        services.AddSingleton(urls);
        configure?.Invoke(services);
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
