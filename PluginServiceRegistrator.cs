using Jellyfin.Plugin.SmartLibraries.Filters;
using Jellyfin.Plugin.SmartLibraries.Services;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;

namespace Jellyfin.Plugin.SmartLibraries;

/// <summary>
/// Registers plugin services with the dependency injection container.
/// </summary>
public class PluginServiceRegistrator : IPluginServiceRegistrator
{
    /// <inheritdoc />
    public void RegisterServices(IServiceCollection serviceCollection, IServerApplicationHost applicationHost)
    {
        serviceCollection.AddSingleton<LibraryImageService>();
        serviceCollection.AddSingleton<PlaceholderLibraryService>();

        serviceCollection.AddSingleton<UserViewsFilter>();
        serviceCollection.AddSingleton<ItemsFilter>();
        serviceCollection.AddSingleton<LatestItemsFilter>();

        serviceCollection.Configure<MvcOptions>(options =>
        {
            options.Filters.AddService<UserViewsFilter>();
            options.Filters.AddService<ItemsFilter>();
            options.Filters.AddService<LatestItemsFilter>();
        });
    }
}
