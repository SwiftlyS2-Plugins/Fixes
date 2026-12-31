using System.Diagnostics;
using Fixes.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Events;
using SwiftlyS2.Shared.SchemaDefinitions;

namespace Fixes.Services.SlowAnimationFix;

// A client plays a player's animations at the pawn's time scale and animation playback rate, and the
// whole game slows down with the server when it falls behind its tick rate.
internal class SlowAnimationFixService : IDisposable
{
    private const int TickRate = 64;
    private const double TickWindowSeconds = 5.0;
    private const long LogIntervalMs = 60_000;

    private readonly ISwiftlyCore _core;
    private readonly IOptionsMonitor<Configuration> _config;
    private readonly IDisposable? _configChangeSubscription;
    private CancellationTokenSource? _timer;
    private long tickWindowStart;
    private int tickWindowStartTick;
    private long nextSlowServerLogAt;
    private long nextPawnLogAt;

    public SlowAnimationFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        _config = config;
        SetEnabled(config.CurrentValue.EnableSlowAnimationFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnableSlowAnimationFix)));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
    }

    private void SetEnabled(bool enabled)
    {
        var isEnabled = _timer != null;
        if (enabled == isEnabled)
        {
            return;
        }

        if (enabled)
        {
            tickWindowStart = 0;
            _core.Event.OnMapLoad += OnMapLoad;
            // A timer in ticks, because one in seconds runs every missed second after hibernation.
            _timer = _core.Scheduler.Repeat(TickRate, OnTimer);
            return;
        }

        _core.Event.OnMapLoad -= OnMapLoad;
        _timer!.Cancel();
        _timer = null;
    }

    // The tick count restarts with the map.
    private void OnMapLoad(IOnMapLoadEvent @event) => tickWindowStart = 0;

    private void OnTimer()
    {
        CheckTickRate();
        ResetPawns();
    }

    private void CheckTickRate()
    {
        // Only a server without human players hibernates.
        if (!_core.PlayerManager.GetAllPlayers().Any(p => !p.IsFakeClient))
        {
            tickWindowStart = 0;
            return;
        }

        var now = Stopwatch.GetTimestamp();
        var tick = _core.Engine.GlobalVars.TickCount;
        if (tickWindowStart == 0)
        {
            tickWindowStart = now;
            tickWindowStartTick = tick;
            return;
        }

        var elapsed = Stopwatch.GetElapsedTime(tickWindowStart, now).TotalSeconds;
        if (elapsed < TickWindowSeconds)
        {
            return;
        }

        var ticks = tick - tickWindowStartTick;
        tickWindowStart = now;
        tickWindowStartTick = tick;

        // A much longer window means the server stood still, for example while hibernating.
        if (ticks <= 0 || elapsed > TickWindowSeconds * 2)
        {
            return;
        }

        var rate = ticks / elapsed;
        if (rate >= TickRate * _config.CurrentValue.SlowAnimationMinTickRatio || Environment.TickCount64 < nextSlowServerLogAt)
        {
            return;
        }

        nextSlowServerLogAt = Environment.TickCount64 + LogIntervalMs;
        _core.Logger.LogWarning("The server runs at {Rate:F1} of {TickRate} ticks per second, so the game and its animations play slower than real time (limited to once per minute).", rate, TickRate);
    }

    private void ResetPawns()
    {
        foreach (var player in _core.PlayerManager.GetAlive())
        {
            var pawn = player.PlayerPawn;
            if (pawn == null || !pawn.IsValid) continue;

            var timeScale = pawn.TimeScale;
            if (!IsNormalSpeed(timeScale))
            {
                pawn.TimeScale = 1.0f;
                pawn.TimeScaleUpdated();
            }

            var controller = pawn.CBodyComponent?.As<CBodyComponentBaseAnimGraph>().AnimationController;
            var playbackRate = controller?.PlaybackRate.Value ?? 1.0f;
            if (controller != null && !IsNormalSpeed(playbackRate))
            {
                controller.PlaybackRate.Value = 1.0f;
                controller.PlaybackRateUpdated();
            }

            if (!IsNormalSpeed(timeScale) || !IsNormalSpeed(playbackRate))
            {
                ReportPawnReset(player.PlayerID, timeScale, playbackRate);
            }
        }
    }

    private static bool IsNormalSpeed(float value) => MathF.Abs(value - 1.0f) <= 0.001f;

    private void ReportPawnReset(int playerId, float timeScale, float playbackRate)
    {
        if (Environment.TickCount64 < nextPawnLogAt)
        {
            return;
        }

        nextPawnLogAt = Environment.TickCount64 + LogIntervalMs;
        _core.Logger.LogInformation("Reset the animation speed of player {PlayerId}: time scale {TimeScale:F3}, playback rate {PlaybackRate:F3} (limited to once per minute).", playerId, timeScale, playbackRate);
    }
}
