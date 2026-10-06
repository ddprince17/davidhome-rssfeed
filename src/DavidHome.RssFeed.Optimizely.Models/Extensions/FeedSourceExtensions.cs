using System.Diagnostics.CodeAnalysis;
using System.ServiceModel.Syndication;
using DavidHome.RssFeed.Models;

namespace DavidHome.RssFeed.Optimizely.Models.Extensions;

public static class FeedSourceExtensions
{
    extension<T>(T? sourceFeedBase) where T : IRssFeedSourceBase
    {
        [SuppressMessage("ReSharper", "SuspiciousTypeConversion.Global")]
        public IRssFeedItem TransformToFeedItem()
        {
            return sourceFeedBase switch
            {
                IRssFeedItem existingRssFeedItem and IContentRssFeed => existingRssFeedItem,
                IContentRssFeed { Content: { } sourceContent } => new ContentRssFeedItem { Content = sourceContent, ContainerType = sourceFeedBase.GetFeedSourceItemContainerType() },
                _ => throw new ArgumentOutOfRangeException(nameof(sourceFeedBase), sourceFeedBase, $"Could not retrieve CMS content from the feed source item.")
            };
        }

        [SuppressMessage("ReSharper", "SuspiciousTypeConversion.Global")]
        public IRssFeedContainer TransformToFeedContainer()
        {
            return sourceFeedBase switch
            {
                IRssFeedContainer existingRssFeedContainer and IContentRssFeed => existingRssFeedContainer,
                IContentRssFeed { Content: { } sourceContent } => new ContentRssFeedContainer(sourceContent),
                _ => throw new ArgumentOutOfRangeException(nameof(sourceFeedBase), sourceFeedBase, $"Could not retrieve CMS content from the feed source container.")
            };
        }

        private Type? GetFeedSourceItemContainerType()
        {
            var feedItemType = sourceFeedBase?.GetType().GetInterfaces().FirstOrDefault(type =>
                type.IsConstructedGenericType && type.GetGenericTypeDefinition() == typeof(IRssFeedSourceItem<>));
            Type? containerType = null;

            if (feedItemType is { IsConstructedGenericType: true })
            {
                containerType = feedItemType.GenericTypeArguments.First();
            }

            return containerType;
        }
    }

    private class ContentRssFeedItem : IRssFeedItem, IContentRssFeed, IFeedItemContainerIdentifiable
    {
        public string? RssId { get; set; }
        public string? RssTitle { get; set; }
        public Uri? RssAlternateLink { get; set; }
        public DateTimeOffset? RssLastUpdatedTime { get; set; }
        public SyndicationContent? RssContent { get; set; }
        public ICollection<SyndicationCategory?>? RssCategories { get; set; }
        public ICollection<SyndicationPerson?>? RssAuthors { get; set; }
        public required object Content { get; init; }
        public Type? ContainerType { get; init; }
    }

    private class ContentRssFeedContainer : IRssFeedContainer, IContentRssFeed
    {
        public string? RssId { get; set; }
        public string? RssTitle { get; set; }
        public Uri? RssAlternateLink { get; set; }
        public DateTimeOffset? RssLastUpdatedTime { get; set; }
        public string? RssInternalId { get; set; }
        public string? RssDescription { get; set; }
        public object Content { get; }

        public ContentRssFeedContainer(object content)
        {
            Content = content;
        }
    }
}
