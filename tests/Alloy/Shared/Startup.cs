using EPiServer.Cms.UI.AspNetIdentity;
using EPiServer.Data;
using EPiServer.DependencyInjection;
using EPiServer.Scheduler;
using EPiServer.Web.Routing;
using Microsoft.AspNetCore.DataProtection;

namespace Alloy;

public class Startup(IConfiguration configuration, IWebHostEnvironment environment)
{
    public void ConfigureServices(IServiceCollection services)
    {
        services.AddDataProtection().PersistKeysToFileSystem(
            new DirectoryInfo(Path.Combine(environment.ContentRootPath, "App_Data", "keys")));
        services.Configure<DataAccessOptions>(options =>
        {
            options.CreateDatabaseSchema = true;
            options.UpdateDatabaseSchema = true;
#if !CMS12
            options.UpdateDatabaseCompatibilityLevel = true;
#endif
        });
        services.Configure<SchedulerOptions>(options => options.Enabled = false);
        services.AddCmsAspNetIdentity<ApplicationUser>()
            .AddCms();

        services.AddDavidHomeJobLogger(configuration)
            .AddAzureBlobStorage(options => options.ConnectionString = configuration.GetConnectionString("EPiServerAzureBlobs")
                ?? throw new InvalidOperationException("Configure the Alloy blob account."));
        var feeds = services.AddDavidHomeRssFeed(configuration);
#if CMS12
        feeds.AddOptimizelyCms12FeedIntegration(configuration);
#else
        feeds.AddOptimizelyCms13FeedIntegration(configuration);
#endif
        feeds.AddDefaultOptimizelyProcessors()
            .AddContentPageFeed<NewsPage, ArticlePage>(configuration, typeof(NewsPage).Assembly)
            .AddAzureBlobStorage(configuration.GetSection("ConnectionStrings:EPiServerAzureBlobs"));

        services.AddTransient<AlloySeed>();
    }

    public void Configure(IApplicationBuilder app)
    {
        app.UseAzureBlobRssFeed();
        app.UseStaticFiles();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseEndpoints(endpoints => endpoints.MapContent());
    }
}
