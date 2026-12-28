using DavidHome.RssFeed.Models;
using DavidHome.RssFeed.Optimizely.Models;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.DataAnnotations;

namespace Alloy;

[ContentType(GUID = "19671657-B684-4D95-A61F-8DD4FE60D559", DisplayName = "Start page")]
public class StartPage : PageData
{
    [CultureSpecific]
    public virtual XhtmlString? MainBody { get; set; }
}

[ContentType(GUID = "9CCC8A41-5C8C-4BE0-8E73-520FF3DE8267", DisplayName = "Standard page")]
public class StandardPage : PageData
{
    [CultureSpecific]
    public virtual XhtmlString? MainBody { get; set; }
    public virtual ContentArea? MainContentArea { get; set; }
}

[ContentType(GUID = "E523C103-AABE-46E5-BCBE-16E638C97AF5", DisplayName = "News archive")]
public class NewsPage : StandardPage, IRssFeedSourceContainer<ArticlePage>, IContentRssFeed;

[ContentType(GUID = "AEECADF2-3E89-4117-ADEB-F8D43565D2F4", DisplayName = "Article")]
public class ArticlePage : StandardPage, IRssFeedSourceItem<NewsPage>, IContentRssFeed
{
    public override void SetDefaultValues(ContentType contentType)
    {
        base.SetDefaultValues(contentType);
        VisibleInMenu = false;
    }
}

[ContentType(GUID = "67F617A4-2175-4360-975E-75EDF2B924A7", DisplayName = "Editorial block")]
public class EditorialBlock : BlockData
{
    [CultureSpecific]
    public virtual XhtmlString? MainBody { get; set; }
}
