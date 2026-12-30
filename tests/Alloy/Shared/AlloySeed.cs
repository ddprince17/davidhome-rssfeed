using System.Globalization;
using DavidHome.Optimizely.JobLogger.Plugin;
using EPiServer;
using EPiServer.Cms.UI.AspNetIdentity;
using EPiServer.Core;
using EPiServer.DataAbstraction;
using EPiServer.DataAccess;
using EPiServer.Security;
using EPiServer.Web;
using EPiServer.Web.Routing;
using Microsoft.AspNetCore.Identity;
#if !CMS12
using EPiServer.Applications;
#endif

namespace Alloy;

public class AlloySeed(IContentRepository content, IPermanentLinkMapper links, IServiceProvider services, IConfiguration configuration)
{
    private const string Editor = "alloy-editor";
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en");

    public async Task InitializeAsync(Uri siteUrl)
    {
        await EnsureEditorAsync();
        await services.GetRequiredService<PermissionRepository>().SavePermissionsAsync(JobLogPermissions.ViewLogs,
            [new SecurityEntity("WebAdmins", SecurityEntityType.Role)]);
        var home = Ensure<StartPage>("85ea6314-909b-4c27-a5fb-2d17bb751c00", ContentReference.RootPage, "Alloy",
            page => page.MainBody = new XhtmlString("<p>Product news from the Alloy team.</p>"));
        GrantEditorialAccess(home);
        await BindSiteAsync(home, siteUrl);

        var news = Ensure<NewsPage>("85ea6314-909b-4c27-a5fb-2d17bb751c01", home, "Alloy News", page =>
        {
            page.URLSegment = "news";
            page.MainBody = new XhtmlString("<p>Updates on Alloy products, direct from our editors.</p>");
        });
        var block = Ensure<EditorialBlock>("85ea6314-909b-4c27-a5fb-2d17bb751c02", ContentReference.GlobalBlockFolder, "Field lab invitation",
            item => item.MainBody = new XhtmlString("<p>Visit the <strong>Alloy field lab</strong> for a hands-on demonstration.</p>"));

        AddArticle("85ea6314-909b-4c27-a5fb-2d17bb751c03", news, "Meet Alloy Track", "alloy-track", "A closer look at project tracking.", 1, block);
        AddArticle("85ea6314-909b-4c27-a5fb-2d17bb751c04", news, "Introducing Alloy Plan", "alloy-plan", "Planning together across teams.", 2, block);
        var draft = Ensure<ArticlePage>("85ea6314-909b-4c27-a5fb-2d17bb751c05", news, "Field notes", page =>
        {
            page.URLSegment = "field-notes";
            page.MainBody = new XhtmlString("<p>Notes from the Alloy editorial desk.</p>");
        }, SaveAction.Save);
        Ensure<StandardPage>("85ea6314-909b-4c27-a5fb-2d17bb751c06", news, "About this archive", page =>
        {
            page.URLSegment = "about";
            page.MainBody = new XhtmlString("<p>How the Alloy archive is maintained.</p>");
        });

        var version = services.GetRequiredService<IContentVersionRepository>().LoadCommonDraft(draft, English.Name);
        var editUrl = services.GetRequiredService<EditUrlResolver>().GetEditViewUrl(
            version?.ContentLink ?? draft, new EditUrlArguments { Language = English });
        Console.WriteLine($"Alloy editor {editUrl}");
    }

    private ContentReference Ensure<T>(string id, ContentReference parent, string name, Action<T> initialize, SaveAction action = SaveAction.Publish)
        where T : IContentData
    {
        var guid = Guid.Parse(id);
        if (links.Find(guid)?.ContentReference is { } existing)
        {
            return existing;
        }

        var model = content.GetDefault<T>(parent, English);
        var item = (IContent)model;
        item.ContentGuid = guid;
        item.Name = name;
        initialize(model);
        return content.Save(item, action, AccessLevel.NoAccess);
    }

    private void AddArticle(string id, ContentReference parent, string name, string segment, string body, int day, ContentReference block)
    {
        Ensure<ArticlePage>(id, parent, name, page =>
        {
            page.URLSegment = segment;
            page.MainBody = new XhtmlString($"<p>{body}</p>");
            page.MainContentArea = new ContentArea();
            page.MainContentArea.Items.Add(new ContentAreaItem { ContentLink = block });
            page.StartPublish = new DateTime(2025, 1, day, 12, 0, 0, DateTimeKind.Utc);
        });
    }

    private Task BindSiteAsync(ContentReference home, Uri siteUrl)
    {
#if CMS12
        var sites = services.GetRequiredService<ISiteDefinitionRepository>();
        var existing = sites.List().SingleOrDefault(site => site.Name == "Alloy");
        if (existing?.SiteUrl != siteUrl)
        {
            var site = existing?.CreateWritableClone() ?? new SiteDefinition { Name = "Alloy", StartPage = home };
            site.SiteUrl = siteUrl;
            site.Hosts = [new HostDefinition { Name = siteUrl.Authority, Type = HostDefinitionType.Primary }];
            sites.Save(site);
        }
        return Task.CompletedTask;
#else
        var apps = services.GetRequiredService<IApplicationRepository>();
        var existing = apps.Get("Alloy") as InProcessWebsite;
        if (existing?.Url == siteUrl)
        {
            return Task.CompletedTask;
        }
        var app = existing?.CreateWritableClone() as InProcessWebsite ?? new InProcessWebsite("Alloy", home);
        app.Hosts.Clear();
        app.Hosts.Add(new ApplicationHost(siteUrl.Authority) { Type = ApplicationHostType.Primary, PreferredUrlScheme = UrlScheme.Http });
        return apps.SaveAsync(app, CancellationToken.None);
#endif
    }

    private void GrantEditorialAccess(ContentReference home)
    {
        var security = services.GetRequiredService<IContentSecurityRepository>();
        var acl = (ContentAccessControlList)security.Get(home).CreateWritableClone();
        acl.ToLocal();
        if (!acl.Entries.Any(entry => entry.Name == Editor))
        {
            acl.AddEntry(new AccessControlEntry(Editor, AccessLevel.FullAccess, SecurityEntityType.User));
            security.Save(home, acl, SecuritySaveType.Replace);
        }
    }

    private async Task EnsureEditorAsync()
    {
        const string role = "WebAdmins";
        var roles = services.GetRequiredService<RoleManager<IdentityRole>>();
        if (!await roles.RoleExistsAsync(role))
        {
            Check(await roles.CreateAsync(new IdentityRole(role)));
        }
        var users = services.GetRequiredService<UserManager<ApplicationUser>>();
        var editor = await users.FindByNameAsync(Editor);
        if (editor == null)
        {
            var password = configuration["Alloy:EditorPassword"] ?? throw new InvalidOperationException("Set Alloy__EditorPassword for the test editor.");
            editor = new ApplicationUser { UserName = Editor, Email = "editor@example.test", EmailConfirmed = true, IsApproved = true };
            Check(await users.CreateAsync(editor, password));
        }
        if (!await users.IsInRoleAsync(editor, role))
        {
            Check(await users.AddToRoleAsync(editor, role));
        }
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
        }
    }
}
