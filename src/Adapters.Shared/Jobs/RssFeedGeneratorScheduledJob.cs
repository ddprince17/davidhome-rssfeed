using DavidHome.Optimizely.JobLogger;
using DavidHome.Optimizely.JobLogger.Contracts;
using DavidHome.RssFeed.Contracts;
using EPiServer.DataAbstraction;
using EPiServer.Scheduler;

#if CMS12
using ScheduledJobAttribute = EPiServer.PlugIn.ScheduledPlugInAttribute;
#endif

namespace DavidHome.RssFeed.Optimizely.Jobs;

[ScheduledJob(DisplayName = "DavidHome - RSS Feed Generator", Description = "Generates the RSS feed for the website.", Restartable = true,
    IntervalType = ScheduledIntervalType.Hours, IntervalLength = 1, GUID = "7F803FF7-FE55-49B9-B8D0-BEE5B8FCEDA9")]
public sealed class RssFeedGeneratorScheduledJob : ReportScheduledJobBase<RssFeedGeneratorScheduledJob>
{
    private readonly IRssFeedBuilder _rssFeedBuilder;
    private readonly IEnumerable<IRssFeedStorageProvider> _rssFeedStorageProviders;

    public RssFeedGeneratorScheduledJob(IRssFeedBuilder rssFeedBuilder, IEnumerable<IRssFeedStorageProvider> rssFeedStorageProviders,
        IJobLogger<RssFeedGeneratorScheduledJob> logger) : base(logger)
    {
        _rssFeedBuilder = rssFeedBuilder;
        _rssFeedStorageProviders = rssFeedStorageProviders;
    }

    protected override Task ExecuteJobAsync(CancellationToken cancellationToken)
    {
        return _rssFeedBuilder.GenerateAsync(_rssFeedStorageProviders, Logger, cancellationToken);
    }
}
