using Alloy;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

var host = Host.CreateDefaultBuilder(args)
    .UseContentRoot(AppContext.BaseDirectory)
    .ConfigureCmsDefaults()
    .ConfigureWebHostDefaults(web => web.UseStartup<Startup>())
    .Build();

await host.StartAsync();
using (var scope = host.Services.CreateScope())
{
    var addresses = scope.ServiceProvider.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
    var siteUrl = new Uri(addresses.Addresses.Single());
    await scope.ServiceProvider.GetRequiredService<AlloySeed>().InitializeAsync(siteUrl);
    Console.WriteLine($"Alloy ready {siteUrl} .NET {Environment.Version}");
}
await host.WaitForShutdownAsync();
