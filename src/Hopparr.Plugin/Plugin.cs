using MediaBrowser.Common.Configuration;
using MediaBrowser.Common.Plugins;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Plugins;
using MediaBrowser.Model.Plugins;
using MediaBrowser.Model.Serialization;
using Microsoft.Extensions.DependencyInjection;

namespace Hopparr.Plugin;

public sealed class PluginConfiguration : BasePluginConfiguration
{
    public string ContainerUrl { get; set; } = "http://hopparr:8080";

    public string Secret { get; set; } = "";
}

public sealed class Plugin : BasePlugin<PluginConfiguration>, IHasWebPages
{
    public Plugin(IApplicationPaths paths, IXmlSerializer serializer) : base(paths, serializer) => Instance = this;

    public static Plugin Instance { get; private set; } = null!;

    public override string Name => "Hopparr";

    public override string Description => "Request movies that are not in the library yet.";

    public override Guid Id => new("6b1f0c3e-52c4-4a0e-9d0b-7f5f3c1a8e42");

    public IEnumerable<PluginPageInfo> GetPages() =>
    [
        new() { Name = Name, EmbeddedResourcePath = "panel.html", EnableInMainMenu = true, MenuIcon = "playlist_add_check" },
        new() { Name = "hopparr-panel.js", EmbeddedResourcePath = "panel.js" },
    ];
}

public sealed class ServiceRegistrator : IPluginServiceRegistrator
{
    public void RegisterServices(IServiceCollection services, IServerApplicationHost applicationHost) =>
        services.AddHostedService<ScriptInjection>();
}
