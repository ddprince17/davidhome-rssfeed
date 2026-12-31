using System.Reflection;
using DavidHome.RssFeed.Contracts;
using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Contracts;
using DavidHome.RssFeed.Optimizely.Jobs;
using DavidHome.RssFeed.Optimizely.Models;
using DavidHome.RssFeed.Optimizely.Models.Options;
using DavidHome.RssFeed.Optimizely.Routing;
using DavidHome.RssFeed.Optimizely.Services;
using EPiServer.Core;
using EPiServer.Core.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;

// ReSharper disable CheckNamespace

namespace Microsoft.Extensions.DependencyInjection;

public static class OptimizelyRssFeedServiceBuilderExtensions
{
    public static IRssFeedServiceBuilder AddContentPageFeed<TFeedContainer, TFeedItem>(this IRssFeedServiceBuilder serviceBuilder, IConfiguration configuration,
        params IReadOnlyCollection<Assembly> assembliesToScan)
        where TFeedContainer : class, IRssFeedSourceContainer<TFeedItem>, IContent, IContentRssFeed
        where TFeedItem : IRssFeedSourceItem<TFeedContainer>, IContent, IContentRssFeed
    {
        var genericType = typeof(TFeedContainer);
        var genericTypeName = genericType.Name;
        var rssFeedConfiguration = configuration
            .GetSection(nameof(DavidHome))
            .GetSection(nameof(DavidHome.RssFeed));

        serviceBuilder.Services
            .Configure<RssFeedOptimizelyOptions>(genericTypeName, rssFeedConfiguration)
            .Configure<RssFeedOptimizelyOptions>(genericTypeName, rssFeedConfiguration.GetSection(genericTypeName));

        // This service only needs to be added once.
        serviceBuilder.Services.TryAddTransient(typeof(IRssFeedDiscoveryService), typeof(OptimizelyRssFeedDiscoveryService));
        serviceBuilder.Services.TryAddTransient(typeof(IRssFeedDiscoveryService<>), typeof(OptimizelyRssFeedDiscoveryService<>));

        foreach (var assembly in assembliesToScan)
        {
            var assemblyTypes = assembly.GetTypes();

            serviceBuilder.Services.RegisterAllOfDefined(assemblyTypes, typeof(IRssFeedContainerProcessor<TFeedContainer>), typeof(IRssFeedContainerProcessor));
            serviceBuilder.Services.RegisterAllOfDefined(assemblyTypes, typeof(IRssFeedItemProcessor<TFeedItem>), typeof(IRssFeedItemProcessor));
        }

        var partialRouterType = typeof(RssFeedPartialRouter<TFeedContainer>);

        serviceBuilder.Services.AddSingleton(partialRouterType);
        serviceBuilder.Services.AddSingleton(typeof(RssFeedPartialRouter), provider => provider.GetRequiredService(partialRouterType));
        serviceBuilder.Services.AddSingleton(typeof(IPartialRouter), provider => provider.GetRequiredService(partialRouterType));

        return serviceBuilder;
    }

    public static IRssFeedServiceBuilder AddOptimizelyFeedIntegration(this IRssFeedServiceBuilder serviceBuilder, IConfiguration configuration)
    {
        serviceBuilder.Services.TryAddTransient<RssFeedGeneratorScheduledJob>();

        var rssFeedConfiguration = configuration
            .GetSection(nameof(DavidHome))
            .GetSection(nameof(DavidHome.RssFeed));

        serviceBuilder.Services
            .AddTransient<RssFeedSiteResolver>()
            .Configure<RssFeedOptimizelyOptions>(rssFeedConfiguration)
            .AddTransient<IOptimizelyContentAreaService, OptimizelyContentAreaService>()
            .AddTransient<IOptimizelyContentService, OptimizelyContentService>()
            .AddTransient<IOptimizelySyndicationLinkService, OptimizelySyndicationLinkService>();

        return serviceBuilder;
    }

    private static void RegisterAllOfDefined(this IServiceCollection services, IReadOnlyCollection<Type> assemblyTypes, Type serviceType, Type baseServiceType)
    {
        var definedServices = assemblyTypes.Where(type => !type.IsAbstract && !type.ContainsGenericParameters && type.IsAssignableTo(serviceType));

        foreach (var implementationType in definedServices)
        {
            services.AddTransient(serviceType, implementationType);
            services.AddTransient(baseServiceType, implementationType);
        }
    }
}
