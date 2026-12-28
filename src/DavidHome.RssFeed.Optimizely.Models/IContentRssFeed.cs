namespace DavidHome.RssFeed.Optimizely.Models;

/// <summary>Keeps the source model available to the selected CMS adapter.</summary>
public interface IContentRssFeed
{
    object? Content => this;
}
