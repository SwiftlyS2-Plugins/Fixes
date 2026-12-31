using System.Runtime.CompilerServices;
using Fixes.Services.RampFix;
using SwiftlyS2.Shared.Natives;
using SwiftlyS2.Shared.Players;
using SwiftlyS2.Shared.SchemaDefinitions;
using SwiftlyS2.Shared.Trace;

namespace Fixes.Models;

internal readonly struct RampFixTpmCandidate(bool overrode, Vector origin, Vector velocity)
{
    public readonly bool Overrode = overrode;
    public readonly Vector Origin = origin;
    public readonly Vector Velocity = velocity;
}

internal readonly struct VoiceFloodMessage(long time, int cost, int packets)
{
    public readonly long Time = time;
    public readonly int Cost = cost;
    public readonly int Packets = packets;
}

internal sealed class PlayerData
{
    public volatile bool InGame;

    public int LastJumpTick = -1;

    public ulong VoiceSeed;

    public readonly Queue<VoiceFloodMessage> VoiceFloodRecent = new();
    public int VoiceFloodCost;
    public int VoiceFloodPackets;

    public bool WaterJumpSkipCategorize;

    public Vector RampFixLastValidPlaneNormal;
    public bool RampFixDidTpm;
    public RampFixTpmCandidate? RampFixTpmCandidate;

    public TraceParams RampFixTraceParams;
    public CCSPlayerPawn? RampFixTraceParamsPawn;
    public RampFixTracePolicy? RampFixTracePolicy;
}

internal static class PlayerExtensions
{
    private static readonly ConditionalWeakTable<IPlayer, PlayerData> Table = new();

    extension(IPlayer player)
    {
        public PlayerData FixesData => Table.GetValue(player, static _ => new PlayerData());
    }
}
