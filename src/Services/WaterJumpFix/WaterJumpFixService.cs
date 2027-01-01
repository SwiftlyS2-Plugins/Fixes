using Fixes.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Events;
using SwiftlyS2.Shared.GameHooks;
using SwiftlyS2.Shared.Misc;

namespace Fixes.Services.WaterJumpFix;

// The CategorizePosition that follows WaterMove treats a player touching the bottom as standing
// on it, so jumping out of the water fails. Skipping that one call keeps them swimming.
internal class WaterJumpFixService : IDisposable
{
    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private bool waterJumpFixEnabled = false;

    public WaterJumpFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetEnabled(config.CurrentValue.EnableWaterJumpFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnableWaterJumpFix)));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
    }

    private void SetEnabled(bool enabled)
    {
        if (enabled == waterJumpFixEnabled)
        {
            return;
        }

        waterJumpFixEnabled = enabled;

        if (enabled)
        {
            EnableWaterJumpFix();
            return;
        }

        DisableWaterJumpFix();
    }

    private void EnableWaterJumpFix()
    {
        try
        {
            _core.GameHooks.Movement.WaterMove.Pre += OnWaterMovePre;
            _core.GameHooks.Movement.CategorizePosition.Pre += OnCategorizePositionPre;
            _core.Event.OnMapLoad += OnMapLoad;
        }
        catch (Exception ex)
        {
            // Subscribing throws when SwiftlyS2 could not find the function.
            SetEnabled(false);
            _core.Logger.LogError(ex, "Water jump fix unavailable. The movement functions could not be hooked.");
        }
    }

    private void DisableWaterJumpFix()
    {
        _core.GameHooks.Movement.WaterMove.Pre -= OnWaterMovePre;
        _core.GameHooks.Movement.CategorizePosition.Pre -= OnCategorizePositionPre;
        _core.Event.OnMapLoad -= OnMapLoad;
        ResetWaterJumpState();
    }

    private void ResetWaterJumpState()
    {
        foreach (var player in _core.PlayerManager.GetAllPlayers())
        {
            player.FixesData.WaterJumpSkipCategorize = false;
        }
    }

    private void OnMapLoad(IOnMapLoadEvent @event) => ResetWaterJumpState();

    private void OnWaterMovePre(ref WaterMoveMovementPreContext ctx)
    {
        ctx.Params.Player.FixesData.WaterJumpSkipCategorize = true;
    }

    private void OnCategorizePositionPre(ref CategorizePositionMovementPreContext ctx)
    {
        var data = ctx.Params.Player.FixesData;
        if (!data.WaterJumpSkipCategorize) return;

        data.WaterJumpSkipCategorize = false;
        ctx.SetHookResult(HookResult.CancelOriginal);
    }
}
