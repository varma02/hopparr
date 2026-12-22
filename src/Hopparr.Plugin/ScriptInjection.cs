using System.Runtime.Loader;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Hopparr.Plugin;

/// <summary>Adds Hopparr's script to the web client's index.html, through the File Transformation plugin.</summary>
public sealed class ScriptInjection(ILogger<ScriptInjection> logger) : IHostedService
{
    /// <summary>The callback argument: File Transformation fills it by property name.</summary>
    public sealed record IndexHtml(string Contents);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Plugins load in separate contexts, so File Transformation can only be reached by reflection.
        var register = AssemblyLoadContext.All
            .SelectMany(context => context.Assemblies)
            .FirstOrDefault(assembly => assembly.GetName().Name == "Jellyfin.Plugin.FileTransformation")
            ?.GetType("Jellyfin.Plugin.FileTransformation.PluginInterface")
            ?.GetMethod("RegisterTransformation");
        if (register is null)
        {
            logger.LogWarning("Hopparr can't show anything in the web client: the File Transformation plugin is missing. Install it and restart Jellyfin.");
            return Task.CompletedTask;
        }

        var payload = JsonSerializer.Serialize(new
        {
            id = Plugin.Instance.Id,
            // Matched anywhere in the path: without the anchors it would also hit chunks like "session-login-index-html.*.js".
            fileNamePattern = @"^index\.html$",
            callbackAssembly = typeof(ScriptInjection).Assembly.FullName,
            callbackClass = typeof(ScriptInjection).FullName,
            callbackMethod = nameof(AddScript),
        });
        try
        {
            // The parameter is a Newtonsoft JObject; parsing through its own type avoids depending on Newtonsoft.
            var argument = register.GetParameters()[0].ParameterType.GetMethod("Parse", [typeof(string)])!.Invoke(null, [payload]);
            register.Invoke(null, [argument]);
        }
        catch (Exception exception)
        {
            // An exception here would stop Jellyfin itself from starting.
            logger.LogError(exception, "Hopparr could not register its script with the File Transformation plugin.");
        }

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public static string AddScript(IndexHtml file)
    {
        var build = typeof(ScriptInjection).Module.ModuleVersionId;
        return file.Contents.Replace("</head>", $"<script type=\"module\" src=\"../Hopparr/main.js?v={build:N}\"></script></head>");
    }
}
