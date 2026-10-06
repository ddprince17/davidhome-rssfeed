
namespace DavidHome.RssFeed.Optimizely.Contracts;

public interface IOptimizelyContentAreaService
{
    string? RenderAsString(object? contentArea, IEnumerable<KeyValuePair<string, object?>>? routeValues = null);
}