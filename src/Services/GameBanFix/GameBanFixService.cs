using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Fixes.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Memory;
using SwiftlyS2.Shared.Natives;
using SwiftlyS2.Shared.SteamAPI;

namespace Fixes.Services.GameBanFix;

[StructLayout(LayoutKind.Sequential)]
public struct CGcBanInformation_t
{
    public uint Reason;
    public double Unknown;
    public double Expiration;
    public uint AccountId;
}

internal class GameBanFixService : IDisposable
{
    internal delegate void CheckSteamBanDelegate();

    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private readonly HashSet<uint> _whitelistedAccounts = [];
    private Guid? _hookId;

    internal IUnmanagedFunction<CheckSteamBanDelegate>? CheckSteamBan { get; private set; }
    internal nint GcBanInfoAddress { get; private set; }

    public GameBanFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetWhitelist(config.CurrentValue.SteamBanWhitelist);
        SetEnabled(config.CurrentValue.EnableSteamBanFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() =>
        {
            SetWhitelist(cfg.SteamBanWhitelist);
            SetEnabled(cfg.EnableSteamBanFix);
        }));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
    }

    internal bool EnsureGcBanInfoResolved()
    {
        if (CheckSteamBan != null)
        {
            return true;
        }

        if (!_core.GameData.TryGetSignature("CheckSteamBan", out var checkSteamBanAddress)
            || !_core.GameData.TryGetSignature("CCSGameRules::m_mapGcBanInformation", out var gcBanInfoSignature))
        {
            _core.Logger.LogError("Game ban gamedata is missing or invalid; the game ban and competitive cooldown fixes are unavailable.");
            return false;
        }

        CheckSteamBan = _core.Memory.GetUnmanagedFunctionByAddress<CheckSteamBanDelegate>(checkSteamBanAddress);
        GcBanInfoAddress = _core.Memory.ResolveXrefAddress(gcBanInfoSignature);
        return true;
    }

    private void SetWhitelist(List<ulong> steamIds)
    {
        _whitelistedAccounts.Clear();

        foreach (var steamId in steamIds)
        {
            var id = new CSteamID(steamId);
            if (!id.IsValid() || !id.BIndividualAccount())
            {
                _core.Logger.LogWarning("Ignoring SteamBanWhitelist entry {SteamId}: not a SteamID64.", steamId);
                continue;
            }

            _whitelistedAccounts.Add((uint)id.GetAccountID());
        }
    }

    private void SetEnabled(bool enabled)
    {
        var isEnabled = _hookId.HasValue;
        if (enabled == isEnabled)
        {
            return;
        }

        if (enabled)
        {
            EnableGameBanFix();
            return;
        }

        CheckSteamBan!.RemoveHook(_hookId!.Value);
        _hookId = null;
    }

    private void EnableGameBanFix()
    {
        if (!EnsureGcBanInfoResolved())
        {
            return;
        }

        _hookId = CheckSteamBan!.AddHook(next =>
        {
            unsafe
            {
                return () =>
                {
                    RemoveWhitelistedAccounts();
                    next()();

                    ref var gcBanInfoMap = ref Unsafe.AsRef<CUtlMap<uint, CGcBanInformation_t, uint>>((void*)GcBanInfoAddress);

                    if (gcBanInfoMap.Count > 0)
                        gcBanInfoMap.RemoveAll();
                };
            }
        });
    }

    private unsafe void RemoveWhitelistedAccounts()
    {
        ref var gcBanInfoMap = ref Unsafe.AsRef<CUtlMap<uint, CGcBanInformation_t, uint>>((void*)GcBanInfoAddress);

        if (gcBanInfoMap.Count == 0 || _whitelistedAccounts.Count == 0)
        {
            return;
        }

        try
        {
            var whitelistedIndices = new List<uint>();

            var remaining = gcBanInfoMap.Count;
            for (var i = gcBanInfoMap.FirstInOrdered();
                 gcBanInfoMap.IsValidIndex(i) && remaining-- > 0;
                 i = gcBanInfoMap.NextInOrdered(i))
            {
                if (_whitelistedAccounts.Contains(gcBanInfoMap.Key(i)))
                {
                    whitelistedIndices.Add(i);
                }
            }

            foreach (var index in whitelistedIndices)
            {
                gcBanInfoMap.RemoveAt(index);
            }
        }
        catch (Exception ex)
        {
            _core.Logger.LogError(ex, "Could not remove whitelisted accounts from the game ban list.");
        }
    }
}
