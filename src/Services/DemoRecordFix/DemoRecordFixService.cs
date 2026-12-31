using System.Runtime.InteropServices;
using Fixes.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Events;
using SwiftlyS2.Shared.Memory;
using SwiftlyS2.Shared.ProtobufDefinitions;

namespace Fixes.Services.DemoRecordFix;

internal class DemoRecordFixService : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void DisconnectDelegate(nint client, ENetworkDisconnectionReason reason, nint internalReason);

    // The engine hands the kicked client's slot to a new client right after this kick.
    private const string FreeSlotReason = "Kicked to free up slot";

    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private IUnmanagedFunction<DisconnectDelegate>? disconnect;
    private Guid? disconnectHookId;
    private bool reportedBlock;
    private bool reportedError;

    public DemoRecordFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetEnabled(config.CurrentValue.EnableDemoRecordFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnableDemoRecordFix)));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
    }

    private void SetEnabled(bool enabled)
    {
        if (enabled == disconnectHookId.HasValue)
        {
            return;
        }

        if (enabled)
        {
            EnableDemoRecordFix();
            return;
        }

        DisableDemoRecordFix();
    }

    private void EnableDemoRecordFix()
    {
        try
        {
            if (!_core.GameData.TryGetOffset("CServerSideClient::Disconnect", out var index)
                || _core.Memory.GetVTableAddress(Library.Engine, "CServerSideClient") is not { } vtable || vtable == 0)
            {
                throw new InvalidOperationException("CServerSideClient::Disconnect gamedata is missing or invalid.");
            }

            disconnect = _core.Memory.GetUnmanagedFunctionByVTable<DisconnectDelegate>(vtable, (int)index);
            disconnectHookId = disconnect.AddHook(next => (client, reason, internalReason) =>
            {
                var block = false;
                try
                {
                    block = ShouldBlockKick(client, reason, internalReason);
                }
                catch (Exception ex)
                {
                    if (!reportedError)
                    {
                        reportedError = true;
                        _core.Logger.LogError(ex, "Demo record fix callback failed (first occurrence this map).");
                    }
                }

                if (!block)
                {
                    next()(client, reason, internalReason);
                }
            });
            _core.Event.OnMapLoad += OnMapLoad;
        }
        catch (Exception ex)
        {
            disconnect = null;
            _core.Logger.LogError(ex, "Demo record fix unavailable. Check the Fixes plugin gamedata.");
        }
    }

    private void DisableDemoRecordFix()
    {
        _core.Event.OnMapLoad -= OnMapLoad;
        disconnect!.RemoveHook(disconnectHookId!.Value);
        disconnectHookId = null;
        disconnect = null;
    }

    private void OnMapLoad(IOnMapLoadEvent @event)
    {
        reportedBlock = false;
        reportedError = false;
    }

    private bool ShouldBlockKick(nint client, ENetworkDisconnectionReason reason, nint internalReason)
    {
        if (reason != ENetworkDisconnectionReason.NETWORK_DISCONNECT_KICKED
            || !_core.Memory.ToServerSideClient(client).IsHLTV
            || _core.ConVar.Find<bool>("tv_enable") is not { Value: true })
        {
            return false;
        }

        // With nobody left to record, the engine would only repeat the kick.
        if (!_core.PlayerManager.GetAllPlayers().Any(player => !player.IsFakeClient))
        {
            return false;
        }

        var reasonText = Marshal.PtrToStringUTF8(internalReason);
        if (reasonText == FreeSlotReason)
        {
            return false;
        }

        if (!reportedBlock)
        {
            reportedBlock = true;
            _core.Logger.LogInformation("Demo record fix blocked a kick of the CSTV client (\"{Reason}\", first occurrence this map).", reasonText);
        }
        return true;
    }
}
