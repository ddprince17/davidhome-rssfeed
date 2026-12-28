
namespace DavidHome.RssFeed.Optimizely.Contracts;

public interface IOptimizelyContentService
{
    string? GetContentHtml(object? content, string contentPropertyName, IEnumerable<KeyValuePair<string, object?>>? routeValues = null);
    RssContentDetails? GetDetails(object? content);
    string? GetFeedUrl(string feedId);
}

/// <summary>Only the CMS metadata needed by RSS processing.</summary>
public sealed record RssContentDetails(string Id, string Name, string? Url, DateTime? Published, IReadOnlyList<string> Categories);
