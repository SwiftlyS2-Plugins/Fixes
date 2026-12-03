using Fixes.Models;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Misc;
using SwiftlyS2.Shared.ProtobufDefinitions;

namespace Fixes.Services.CrasherFixes;

internal class CrasherFixesService : IDisposable
{
    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private bool enableCrasherFixes = false;

    private Guid? peerListHookId;

    public CrasherFixesService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetEnabled(config.CurrentValue.EnableCrasherFixes);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnableCrasherFixes)));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
    }

    private void SetEnabled(bool enabled)
    {
        if (enabled == enableCrasherFixes)
        {
            return;
        }

        enableCrasherFixes = enabled;

        if (enabled)
        {
            peerListHookId = _core.NetMessage.HookServerMessageInternal<CSVCMsg_PeerList>(OnPeerListSend);
            return;
        }

        _core.NetMessage.Unhook(peerListHookId!.Value);
        peerListHookId = null;
    }

    public HookResult OnPeerListSend(CSVCMsg_PeerList msg, int playerid)
    {
        return HookResult.Stop;
    }
}
