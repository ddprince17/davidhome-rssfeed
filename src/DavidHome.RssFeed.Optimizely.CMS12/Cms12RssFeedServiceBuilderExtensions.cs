using DavidHome.RssFeed.Contracts;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

public static class Cms12RssFeedServiceBuilderExtensions
{
    public static IRssFeedServiceBuilder AddOptimizelyCms12FeedIntegration(this IRssFeedServiceBuilder builder, IConfiguration configuration) =>
        builder.AddOptimizelyFeedIntegration(configuration);
}
