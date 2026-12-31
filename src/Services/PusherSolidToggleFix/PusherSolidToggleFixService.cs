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
    private delegate void PusherListDelegate(nint pushedEntities, nint pusherHandles);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte SpeculativelyCheckPushDelegate(nint pushedEntities, nint pushedInfo, nint absPush, byte rotationalPush, nint unkEntity, byte unkFlag);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ShouldHitEntityDelegate(nint traceFilter, nint entity);

    // CPhysicsPushedEntities: CUtlVector<PhysicsPusherInfo_t> m_rgPusher at 0x8 (count, then base pointer).
    // PhysicsPusherInfo_t: m_pEntity at 0x0, m_bCollisionCleared at 0x14.
    private const int PusherCountOffset = 0x08;
    private const int PusherBaseOffset = 0x10;
    private const int PusherInfoSize = 0x18;
    private const int PusherCollisionClearedOffset = 0x14;

    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private readonly List<(IUnmanagedFunction<ShouldHitEntityDelegate> Function, Guid HookId)> shouldHitHooks = [];
    private IUnmanagedFunction<PusherListDelegate>? unlinkPusherList;
    private IUnmanagedFunction<PusherListDelegate>? relinkPusherList;
    private IUnmanagedFunction<SpeculativelyCheckPushDelegate>? speculativelyCheckPush;
    private Guid? unlinkHookId;
    private Guid? relinkHookId;
    private Guid? speculativeHookId;
    private bool _enabled;
    private volatile bool active;
    private nint pushMoveVTable;
    private nint pushFinalVTable;

    // Push in progress. Only the game thread pushes entities.
    private nint currentPushedEntities;
    private int currentPusherCount;
    private int speculativePushDepth;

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
            // Resolve everything first: without the filter hooks, movers would block their own pushes.
            if (!_core.GameData.TryGetSignature("PusherSolidToggleFix::UnlinkPusherList", out var unlinkAddress)
                || !_core.GameData.TryGetSignature("PusherSolidToggleFix::RelinkPusherList", out var relinkAddress)
                || !_core.GameData.TryGetSignature("PusherSolidToggleFix::SpeculativelyCheckPush", out var speculativeAddress)
                || !_core.GameData.TryGetOffset("PusherSolidToggleFix::CTraceFilter::ShouldHitEntity", out var shouldHitIndex)
                || unlinkAddress == 0 || relinkAddress == 0 || speculativeAddress == 0)
            {
                throw new InvalidOperationException("Pusher solid toggle gamedata is missing or invalid.");
            }

            pushMoveVTable = _core.Memory.GetVTableAddress(Library.Server, "CTraceFilterPushMove") ?? 0;
            pushFinalVTable = _core.Memory.GetVTableAddress(Library.Server, "CTraceFilterPushFinal") ?? 0;
            if (pushMoveVTable == 0 || pushFinalVTable == 0)
            {
                throw new InvalidOperationException("Could not find the CTraceFilterPushMove or CTraceFilterPushFinal vtable.");
            }

            var pushMoveShouldHit = _core.Memory.GetUnmanagedFunctionByVTable<ShouldHitEntityDelegate>(pushMoveVTable, (int)shouldHitIndex);
            var pushFinalShouldHit = _core.Memory.GetUnmanagedFunctionByVTable<ShouldHitEntityDelegate>(pushFinalVTable, (int)shouldHitIndex);
            AddShouldHitHook(pushMoveShouldHit);
            if (pushFinalShouldHit.Address != pushMoveShouldHit.Address)
            {
                AddShouldHitHook(pushFinalShouldHit);
            }

            speculativelyCheckPush = _core.Memory.GetUnmanagedFunctionByAddress<SpeculativelyCheckPushDelegate>(speculativeAddress);
            speculativeHookId = RequireHook(speculativelyCheckPush.AddHook(next => (pushedEntities, pushedInfo, absPush, rotationalPush, unkEntity, unkFlag) =>
            {
                if (!active)
                {
                    return next()(pushedEntities, pushedInfo, absPush, rotationalPush, unkEntity, unkFlag);
                }

                // The relink loop is inlined here (on Windows the unlink loop too), so empty m_rgPusher to skip both.
                var previousPushedEntities = currentPushedEntities;
                var previousPusherCount = currentPusherCount;
                var count = *(int*)(pushedEntities + PusherCountOffset);

                currentPushedEntities = pushedEntities;
                currentPusherCount = count;
                *(int*)(pushedEntities + PusherCountOffset) = 0;
                ++speculativePushDepth;
                try
                {
                    return next()(pushedEntities, pushedInfo, absPush, rotationalPush, unkEntity, unkFlag);
                }
                finally
                {
                    --speculativePushDepth;
                    *(int*)(pushedEntities + PusherCountOffset) = count;
                    currentPushedEntities = previousPushedEntities;
                    currentPusherCount = previousPusherCount;
                }
            }), "SpeculativelyCheckPush");

            relinkPusherList = _core.Memory.GetUnmanagedFunctionByAddress<PusherListDelegate>(relinkAddress);
            relinkHookId = RequireHook(relinkPusherList.AddHook(next => (pushedEntities, pusherHandles) =>
            {
                if (speculativePushDepth == 0 && currentPushedEntities == pushedEntities)
                {
                    currentPushedEntities = 0;
                }

                next()(pushedEntities, pusherHandles);
            }), "RelinkPusherList");

            unlinkPusherList = _core.Memory.GetUnmanagedFunctionByAddress<PusherListDelegate>(unlinkAddress);
            unlinkHookId = RequireHook(unlinkPusherList.AddHook(next => (pushedEntities, pusherHandles) =>
            {
                // SpeculativelyCheckPush calls this on Linux; it is handled there instead.
                if (!active || speculativePushDepth > 0)
                {
                    next()(pushedEntities, pusherHandles);
                    return;
                }

                // Leave the pushers solid. Clearing m_bCollisionCleared makes RelinkPusherList a no-op.
                var count = *(int*)(pushedEntities + PusherCountOffset);
                var pushers = *(nint*)(pushedEntities + PusherBaseOffset);
                for (var i = 0; i < count; i++)
                {
                    *(byte*)(pushers + (i * PusherInfoSize) + PusherCollisionClearedOffset) = 0;
                }

                currentPusherCount = count;
                currentPushedEntities = pushedEntities;
            }), "UnlinkPusherList");

            active = true;
            _core.Logger.LogInformation("Pusher solid toggle fix enabled: unlink={Unlink:X}, relink={Relink:X}, speculative={Speculative:X}.", unlinkAddress, relinkAddress, speculativeAddress);
        }
        catch (Exception ex)
        {
            DisablePusherSolidToggleFix();
            _core.Logger.LogError(ex, "Pusher solid toggle fix unavailable. Check the Fixes plugin gamedata.");
        }
    }

    private void DisablePusherSolidToggleFix()
    {
        active = false;

        // Remove the filter hooks last. Also rolls back a partial installation.
        if (unlinkHookId.HasValue)
        {
            unlinkPusherList!.RemoveHook(unlinkHookId.Value);
            unlinkHookId = null;
        }
        if (relinkHookId.HasValue)
        {
            relinkPusherList!.RemoveHook(relinkHookId.Value);
            relinkHookId = null;
        }
        if (speculativeHookId.HasValue)
        {
            speculativelyCheckPush!.RemoveHook(speculativeHookId.Value);
            speculativeHookId = null;
        }
        foreach (var (function, hookId) in shouldHitHooks)
        {
            function.RemoveHook(hookId);
        }
        shouldHitHooks.Clear();

        unlinkPusherList = null;
        relinkPusherList = null;
        speculativelyCheckPush = null;
        currentPushedEntities = 0;
    }

    private void AddShouldHitHook(IUnmanagedFunction<ShouldHitEntityDelegate> function)
    {
        var hookId = RequireHook(function.AddHook(next => (traceFilter, entity) =>
        {
            // Read once: unloading the plugin can clear it from another thread.
            var pushedEntities = currentPushedEntities;
            if (pushedEntities != 0)
            {
                // SpeculativelyCheckPush only traces with PushFinal after relinking, where the pushers must be solid.
                var vtable = *(nint*)traceFilter;
                if ((vtable == pushMoveVTable || (vtable == pushFinalVTable && speculativePushDepth == 0))
                    && IsPusher(pushedEntities, entity))
                {
                    return 0;
                }
            }

            return next()(traceFilter, entity);
        }), "ShouldHitEntity");
        shouldHitHooks.Add((function, hookId));
    }

    private bool IsPusher(nint pushedEntities, nint entity)
    {
        // m_rgPusher's own count is 0 inside SpeculativelyCheckPush.
        var pushers = *(nint*)(pushedEntities + PusherBaseOffset);
        for (var i = 0; i < currentPusherCount; i++)
        {
            if (*(nint*)(pushers + (i * PusherInfoSize)) == entity)
            {
                return true;
            }
        }

        return false;
    }

    private static Guid RequireHook(Guid hookId, string name)
    {
        return hookId != Guid.Empty ? hookId : throw new InvalidOperationException($"Could not hook {name}.");
    }
}
