using System.Runtime.InteropServices;
using Fixes.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Memory;
using SwiftlyS2.Shared.Natives;
using SwiftlyS2.Shared.SchemaDefinitions;

namespace Fixes.Services.BeamCrashFix;

internal class BeamCrashFixService : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private unsafe delegate void SetBeamPositionDelegate(nint beam, Vector* position);

    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private IUnmanagedFunction<SetBeamPositionDelegate>? _setBeamOrigin;
    private IUnmanagedFunction<SetBeamPositionDelegate>? _setBeamEndPos;
    private Guid? _originHookId;
    private Guid? _endPosHookId;
    private int _reportedError;

    public BeamCrashFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetEnabled(config.CurrentValue.EnableBeamCrashFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnableBeamCrashFix)));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
    }

    private void SetEnabled(bool enabled)
    {
        var isEnabled = _originHookId.HasValue && _endPosHookId.HasValue;
        if (enabled == isEnabled)
        {
            return;
        }

        if (enabled)
        {
            EnableBeamCrashFix();
            return;
        }

        DisableBeamCrashFix();
    }

    private unsafe void EnableBeamCrashFix()
    {
        try
        {
            if (!_core.GameData.TryGetSignature("CBeam::SetBeamOrigin", out var originAddress)
                || !_core.GameData.TryGetSignature("CBeam::SetBeamEndPos", out var endPosAddress))
            {
                throw new InvalidOperationException("Beam gamedata is missing.");
            }

            _setBeamOrigin = _core.Memory.GetUnmanagedFunctionByAddress<SetBeamPositionDelegate>(originAddress);
            _setBeamEndPos = _core.Memory.GetUnmanagedFunctionByAddress<SetBeamPositionDelegate>(endPosAddress);

            _originHookId = _setBeamOrigin.AddHook(next => (beam, position) =>
            {
                try
                {
                    var entity = _core.Memory.ToSchemaClass<CBeam>(beam);
                    if (HasParent(entity))
                    {
                        next()(beam, position);
                        return;
                    }

                    entity.Teleport(*position, null, null);
                }
                catch (Exception ex)
                {
                    ReportError(ex);
                }
            });

            _endPosHookId = _setBeamEndPos.AddHook(next => (beam, position) =>
            {
                try
                {
                    var entity = _core.Memory.ToSchemaClass<CBeam>(beam);
                    if (HasParent(entity))
                    {
                        next()(beam, position);
                        return;
                    }

                    // Like the game's own code, only network a changed position.
                    if (entity.EndPos != *position)
                    {
                        entity.EndPos = *position;
                        entity.EndPosUpdated();
                    }
                }
                catch (Exception ex)
                {
                    ReportError(ex);
                }
            });
        }
        catch (Exception ex)
        {
            DisableBeamCrashFix();
            _core.Logger.LogError(ex, "Beam crash fix unavailable. Check the Fixes plugin gamedata.");
        }
    }

    private void DisableBeamCrashFix()
    {
        if (_originHookId.HasValue)
        {
            _setBeamOrigin!.RemoveHook(_originHookId.Value);
            _originHookId = null;
        }
        if (_endPosHookId.HasValue)
        {
            _setBeamEndPos!.RemoveHook(_endPosHookId.Value);
            _endPosHookId = null;
        }
    }

    // The same check as the game's. Its code never returns for a beam without a parent.
    private static bool HasParent(CBeam beam)
    {
        return beam.CBodyComponent?.SceneNode?.Parent?.Owner != null;
    }

    private void ReportError(Exception ex)
    {
        // Do not propagate managed exceptions through a reverse native callback.
        if (Interlocked.Exchange(ref _reportedError, 1) == 0)
        {
            _core.Logger.LogError(ex, "Beam crash fix callback failed (logged once).");
        }
    }
}
