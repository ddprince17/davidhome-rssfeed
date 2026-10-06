using EPiServer.Core;
#if CMS12
using NativeSiteResolver = EPiServer.Web.ISiteDefinitionResolver;
#else
using EPiServer.Applications;
using NativeSiteResolver = EPiServer.Applications.IApplicationResolver;
#endif

namespace DavidHome.RssFeed.Optimizely.Services;

public sealed class RssFeedSiteResolver(NativeSiteResolver resolver)
{
    public string? GetId(ContentReference content)
    {
#if CMS12
        return resolver.GetByContent(content, false)?.Id.ToString("N");
#else
        return resolver.GetByContent(content, false)?.Name;
#endif
    }

    public Uri? GetBaseUrl(ContentReference content)
    {
#if CMS12
        return resolver.GetByContent(content, false)?.SiteUrl;
#else
        return (resolver.GetByContent(content, false) as IRoutableApplication)?.Url;
#endif
    }
}
