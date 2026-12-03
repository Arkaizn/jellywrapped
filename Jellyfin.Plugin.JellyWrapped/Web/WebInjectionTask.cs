using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Tasks;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyWrapped.Web;

/// <summary>
/// At startup, asks the File Transformation and JavaScript Injector plugins (whichever is installed) to add
/// the plugin's script to the Jellyfin web client: menu entry, home banner and popup.
/// The script ignores a second load, so being registered with both is harmless.
/// </summary>
public class WebInjectionTask : IScheduledTask, IConfigurableScheduledTask
{
    // Loads inject.js relative to the web client's address, so that it also works behind a base URL.
    private const string LoaderScript = "(function(){if(window.__jellyWrappedLoader){return;}window.__jellyWrappedLoader=true;"
        + "var s=document.createElement('script');s.src=new URL('../JellyWrapped/App/inject.js',window.location.href).href;"
        + "document.head.appendChild(s);})();";

    private static readonly Guid _transformationId = Guid.Parse("5b0c5e2e-6f3a-4f43-9d39-2c5f0e8f1a77");

    private readonly ILogger<WebInjectionTask> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="WebInjectionTask"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public WebInjectionTask(ILogger<WebInjectionTask> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Gets a value indicating whether the script was registered with File Transformation.
    /// </summary>
    public static bool InjectedByFileTransformation { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the script was registered with JavaScript Injector.
    /// </summary>
    public static bool InjectedByJavaScriptInjector { get; private set; }

    /// <summary>
    /// Gets a value indicating whether the script was registered with at least one of the two plugins.
    /// </summary>
    public static bool Injected => InjectedByFileTransformation || InjectedByJavaScriptInjector;

    /// <inheritdoc />
    public string Name => "JellyWrapped web integration";

    /// <inheritdoc />
    public string Key => "JellyWrappedWebInjection";

    /// <inheritdoc />
    public string Description => "Adds the Jellyfin Wrapped menu entry, banner and popup to the web client using the File Transformation or JavaScript Injector plugin.";

    /// <inheritdoc />
    public string Category => "JellyWrapped";

    /// <inheritdoc />
    public bool IsHidden => true;

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public bool IsLogged => false;

    /// <inheritdoc />
    public IEnumerable<TaskTriggerInfo> GetDefaultTriggers()
        => [new TaskTriggerInfo { Type = TaskTriggerInfoType.StartupTrigger }];

    /// <inheritdoc />
    public Task ExecuteAsync(IProgress<double> progress, CancellationToken cancellationToken)
    {
        var enabled = Plugin.Instance?.Configuration.InjectWebLink ?? true;
        InjectedByFileTransformation = enabled && RegisterWithFileTransformation();
        InjectedByJavaScriptInjector = RegisterWithJavaScriptInjector(enabled);
        if (enabled && !Injected)
        {
            _logger.LogInformation("Neither File Transformation nor JavaScript Injector was found: the Jellyfin Wrapped menu entry, banner and popup won't be added to the web client");
        }

        return Task.CompletedTask;
    }

    // Both plugins live in another load context: they can only be reached by reflection.
    private static Type? FindType(string assemblyName, string typeName)
        => AssemblyLoadContext.All
            .SelectMany(context => context.Assemblies)
            .FirstOrDefault(a => a.FullName?.Contains(assemblyName, StringComparison.Ordinal) ?? false)
            ?.GetType(typeName);

    // Their payloads are Newtonsoft JObjects: build one with that type's own Parse method.
    private static object? ToPayload(MethodInfo method, Dictionary<string, object?> values)
        => method.GetParameters()[0].ParameterType.GetMethod("Parse", [typeof(string)])!.Invoke(null, [JsonSerializer.Serialize(values)]);

    private bool RegisterWithFileTransformation()
    {
        try
        {
            var register = FindType(".FileTransformation", "Jellyfin.Plugin.FileTransformation.PluginInterface")?.GetMethod("RegisterTransformation");
            if (register is null)
            {
                return false;
            }

            register.Invoke(null, [ToPayload(register, new Dictionary<string, object?>
            {
                ["id"] = _transformationId.ToString(),
                // The pattern is a regex: anchor it so it doesn't also match chunks such as itemDetails-index-html.*.js.
                ["fileNamePattern"] = @"(^|/)index\.html$",
                ["callbackAssembly"] = GetType().Assembly.FullName,
                ["callbackClass"] = typeof(IndexTransformation).FullName,
                ["callbackMethod"] = nameof(IndexTransformation.Transform)
            })]);
            _logger.LogInformation("Jellyfin Wrapped web integration registered with File Transformation");
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not register the Jellyfin Wrapped web integration with File Transformation");
            return false;
        }
    }

    private bool RegisterWithJavaScriptInjector(bool enabled)
    {
        try
        {
            var type = FindType("Jellyfin.Plugin.JavaScriptInjector", "Jellyfin.Plugin.JavaScriptInjector.PluginInterface");
            var pluginId = Plugin.Instance?.Id.ToString() ?? string.Empty;
            if (type is null || pluginId.Length == 0)
            {
                return false;
            }

            if (!enabled)
            {
                // Remove a registration made before the setting was turned off.
                type.GetMethod("UnregisterAllScriptsFromPlugin")?.Invoke(null, [pluginId]);
                return false;
            }

            var register = type.GetMethod("RegisterScript");
            if (register is null)
            {
                return false;
            }

            var result = register.Invoke(null, [ToPayload(register, new Dictionary<string, object?>
            {
                ["id"] = pluginId + "-inject",
                ["name"] = "Jellyfin Wrapped",
                ["script"] = LoaderScript,
                ["enabled"] = true,
                ["requiresAuthentication"] = false,
                ["pluginId"] = pluginId,
                ["pluginName"] = Plugin.Instance!.Name,
                ["pluginVersion"] = Plugin.Instance.Version.ToString()
            })]);
            if (result is true)
            {
                _logger.LogInformation("Jellyfin Wrapped web integration registered with JavaScript Injector");
                return true;
            }

            _logger.LogWarning("JavaScript Injector refused the Jellyfin Wrapped script");
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not register the Jellyfin Wrapped web integration with JavaScript Injector");
            return false;
        }
    }
}
