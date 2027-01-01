using System.Runtime.InteropServices;
using Fixes.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Memory;

namespace Fixes.Services.PusherSolidToggleFix;

// For every entity a mover pushes, the game turns the collision of the mover and all its children
// off and back on around the push traces. Leave them solid and filter them out of the traces instead.
internal unsafe class PusherSolidToggleFixService : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void PusherListDelegate(nint pushedEntities);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte SpeculativelyCheckPushDelegate(nint pushedEntities, nint pushedInfo, nint absPush, byte rotationalPush, nint unkEntity);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ShouldHitEntityDelegate(nint traceFilter, nint entity);

    [StructLayout(LayoutKind.Explicit)]
    private struct CPhysicsPushedEntities
    {
        // m_rgPusher
        [FieldOffset(0x08)] public int PusherCount;
        [FieldOffset(0x10)] public PhysicsPusherInfo_t* Pushers;
    }

    [StructLayout(LayoutKind.Explicit, Size = 0x18)]
    private struct PhysicsPusherInfo_t
    {
        [FieldOffset(0x00)] public nint Entity;
        [FieldOffset(0x14)] public byte CollisionCleared;
    }

    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private readonly Stack<Action> _removeHooks = new();
    private bool _enabled;

    // Pushers to leave out of the CTraceFilterPushMove and CTraceFilterPushFinal traces.
    private PhysicsPusherInfo_t* _movePushers;
    private int _movePusherCount;
    private PhysicsPusherInfo_t* _finalPushers;
    private int _finalPusherCount;

    public PusherSolidToggleFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetEnabled(config.CurrentValue.EnablePusherSolidToggleFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnablePusherSolidToggleFix)));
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
        {
            EnablePusherSolidToggleFix();
            return;
        }

        DisablePusherSolidToggleFix();
    }

    private void EnablePusherSolidToggleFix()
    {
        try
        {
            if (!_core.GameData.TryGetSignature("PusherSolidToggleFix::UnlinkPusherList", out var unlinkAddress)
                || !_core.GameData.TryGetSignature("PusherSolidToggleFix::RelinkPusherList", out var relinkAddress)
                || !_core.GameData.TryGetSignature("PusherSolidToggleFix::SpeculativelyCheckPush", out var speculativeAddress)
                || !_core.GameData.TryGetOffset("PusherSolidToggleFix::CTraceFilter::ShouldHitEntity", out var shouldHitIndex)
                || _core.Memory.GetVTableAddress(Library.Server, "CTraceFilterPushMove") is not { } pushMoveVTable
                || _core.Memory.GetVTableAddress(Library.Server, "CTraceFilterPushFinal") is not { } pushFinalVTable)
            {
                throw new InvalidOperationException("Pusher solid toggle gamedata is missing or invalid.");
            }

            // Hook the filters first and remove them last: without them, movers would block their own pushes.
            AddHook(_core.Memory.GetUnmanagedFunctionByVTable<ShouldHitEntityDelegate>(pushMoveVTable, (int)shouldHitIndex), next => (traceFilter, entity) =>
                IsPusher(_movePushers, _movePusherCount, entity) ? (byte)0 : next()(traceFilter, entity));

            AddHook(_core.Memory.GetUnmanagedFunctionByVTable<ShouldHitEntityDelegate>(pushFinalVTable, (int)shouldHitIndex), next => (traceFilter, entity) =>
                IsPusher(_finalPushers, _finalPusherCount, entity) ? (byte)0 : next()(traceFilter, entity));

            // The unlink and relink loops are inlined here on Windows, so empty m_rgPusher to skip both.
            // Its PushFinal traces run after the relink, where the pushers must be solid.
            AddHook(_core.Memory.GetUnmanagedFunctionByAddress<SpeculativelyCheckPushDelegate>(speculativeAddress), next => (pushedEntities, pushedInfo, absPush, rotationalPush, unkEntity) =>
            {
                var pushed = (CPhysicsPushedEntities*)pushedEntities;
                var count = pushed->PusherCount;

                _movePusherCount = count;
                _movePushers = pushed->Pushers;
                pushed->PusherCount = 0;
                var result = next()(pushedEntities, pushedInfo, absPush, rotationalPush, unkEntity);
                pushed->PusherCount = count;
                _movePushers = null;

                return result;
            });

            AddHook(_core.Memory.GetUnmanagedFunctionByAddress<PusherListDelegate>(relinkAddress), next => pushedEntities =>
            {
                _finalPushers = null;
                next()(pushedEntities);
            });

            AddHook(_core.Memory.GetUnmanagedFunctionByAddress<PusherListDelegate>(unlinkAddress), next => pushedEntities =>
            {
                // On Linux, SpeculativelyCheckPush calls this too, with m_rgPusher already emptied.
                var pushed = (CPhysicsPushedEntities*)pushedEntities;
                if (pushed->PusherCount == 0)
                {
                    return;
                }

                // Makes RelinkPusherList a no-op.
                for (var i = 0; i < pushed->PusherCount; i++)
                {
                    pushed->Pushers[i].CollisionCleared = 0;
                }

                _finalPusherCount = pushed->PusherCount;
                _finalPushers = pushed->Pushers;
            });
        }
        catch (Exception ex)
        {
            DisablePusherSolidToggleFix();
            _core.Logger.LogError(ex, "Pusher solid toggle fix unavailable. Check the Fixes plugin gamedata.");
        }
    }

    private void DisablePusherSolidToggleFix()
    {
        while (_removeHooks.TryPop(out var removeHook))
        {
            removeHook();
        }

        _movePushers = null;
        _finalPushers = null;
    }

    private void AddHook<TDelegate>(IUnmanagedFunction<TDelegate> function, Func<Func<TDelegate>, TDelegate> callback) where TDelegate : Delegate
    {
        var hookId = function.AddHook(callback);
        _removeHooks.Push(() => function.RemoveHook(hookId));
    }

    private static bool IsPusher(PhysicsPusherInfo_t* pushers, int count, nint entity)
    {
        if (pushers == null)
        {
            return false;
        }

        for (var i = 0; i < count; i++)
        {
            if (pushers[i].Entity == entity)
            {
                return true;
            }
        }

        return false;
    }
}
