using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Optimizely.Services;

namespace Microsoft.Extensions.DependencyInjection;

public static class OptimizelyProcessorServiceBuilderExtensions
{
    /// <summary>Call before registering custom processors so they can override the defaults.</summary>
    public static IRssFeedServiceBuilder AddDefaultOptimizelyProcessors(this IRssFeedServiceBuilder builder)
    {
        builder.Services.AddTransient<IRssFeedContainerProcessor, OptimizelyContentContainerProcessor>();
        builder.Services.AddTransient<IRssFeedItemProcessor, OptimizelyContentItemProcessor>();
        return builder;
    }
}
