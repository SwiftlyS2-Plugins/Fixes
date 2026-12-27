using Fixes.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Events;
using SwiftlyS2.Shared.StringTable;

namespace Fixes.Services.LoadMotdFix;

internal class LoadMotdFixService : IDisposable
{
    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private bool _enabled;

    public LoadMotdFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetEnabled(config.CurrentValue.EnableLoadMotdFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnableLoadMotdFix)));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
    }

    private void SetEnabled(bool enabled)
    {
        if (enabled == _enabled)
        {
            return;
        }

        _enabled = enabled;
        if (enabled)
            _core.Event.OnMapLoad += OnMapLoad;
        else
            _core.Event.OnMapLoad -= OnMapLoad;
    }

    private void OnMapLoad(IOnMapLoadEvent @event)
    {
        var motdFile = _core.ConVar.Find<string>("motdfile")?.Value ?? "motd.txt";
        var motdPath = Path.Combine(_core.GameFilesDirectory, motdFile);
        if (!File.Exists(motdPath))
            return;

        string url;
        try
        {
            url = File.ReadAllText(motdPath).Trim();
        }
        catch (Exception ex)
        {
            _core.Logger.LogError(ex, "Failed to read MOTD: {MotdPath}", motdPath);
            return;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            _core.Logger.LogError("Failed to parse the MOTD URL: {Motd}", url);
            return;
        }

        _core.Scheduler.NextTick(() =>
        {
            var table = _core.StringTable.FindTable("InfoPanel");
            if (table == null)
            {
                _core.Logger.LogError("LoadMotdFix: String table InfoPanel doesn't exist.");
                return;
            }

            if (!table.SetOrAddStringUserData("motd", StringTableUserData.FromString(url), false))
            {
                _core.Logger.LogError("LoadMotdFix: String user data to 'motd' couldn't be set.");
                return;
            }
        });
    }
}
