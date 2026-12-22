using Hopparr.Server;
using Hopparr.Server.Sites.NCore;

try
{
    var config = AppConfig.Read(Environment.GetEnvironmentVariable);
    var site = new NCoreSite(new NCoreOptions(config.NCoreUser, config.NCorePassword, Path.Combine(config.DataPath, "ncore-session")));
    await ServerApp.Create(config, site, ServerApp.CreateHttpHandler(), TimeProvider.System).RunAsync();
    return 0;
}
catch (ConfigurationException e)
{
    Console.Error.WriteLine(e.Message);
    return 1;
}
