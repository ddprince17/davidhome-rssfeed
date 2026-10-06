using DavidHome.RssFeed.Contracts;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

public static class Cms13RssFeedServiceBuilderExtensions
{
    public static IRssFeedServiceBuilder AddOptimizelyCms13FeedIntegration(this IRssFeedServiceBuilder builder, IConfiguration configuration) =>
        builder.AddOptimizelyFeedIntegration(configuration);
}
