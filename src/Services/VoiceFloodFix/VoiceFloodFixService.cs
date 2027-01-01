using Fixes.Models;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Misc;
using SwiftlyS2.Shared.ProtobufDefinitions;

namespace Fixes.Services.VoiceFloodFix;

internal class VoiceFloodFixService : IDisposable
{
    // Limits for a single message. Every packet adds 4 bytes to its cost.
    private const int MaxMessageCost = 16 * 1024;
    private const int MaxMessagePackets = 64;
    private const int CostPerPacket = 4;

    // Limits for one player over the last second.
    private const long BudgetWindowMs = 1000;
    private const int MaxWindowMessages = 192;
    private const int MaxWindowCost = 256 * 1024;
    private const int MaxWindowPackets = 1024;

    private readonly ISwiftlyCore _core;
    private readonly IDisposable? _configChangeSubscription;
    private Guid? _hookId;

    public VoiceFloodFixService(ISwiftlyCore core, IOptionsMonitor<Configuration> config)
    {
        _core = core;
        SetEnabled(config.CurrentValue.EnableVoiceFloodFix);
        _configChangeSubscription = config.OnChange(cfg => _core.Scheduler.NextTick(() => SetEnabled(cfg.EnableVoiceFloodFix)));
    }

    public void Dispose()
    {
        _configChangeSubscription?.Dispose();
        SetEnabled(false);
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
            _hookId = _core.NetMessage.HookClientMessage<CCLCMsg_VoiceData>(OnClientVoice);
            return;
        }

        _core.NetMessage.Unhook(_hookId!.Value);
        _hookId = null;
    }

    public HookResult OnClientVoice(CCLCMsg_VoiceData msg, int playerid)
    {
        var player = _core.PlayerManager.GetPlayer(playerid);
        if (player == null || player.ServerSideClient.SignonState != SignonState_t.SIGNONSTATE_FULL) return HookResult.Continue;

        // CSTV viewers have their own slots, which overlap the players'. Do not charge their voice to a player.
        if (msg.Xuid != player.UnauthorizedSteamID) return HookResult.Stop;

        return ShouldDrop(msg, player.FixesData) ? HookResult.Stop : HookResult.Continue;
    }

    private static bool ShouldDrop(CCLCMsg_VoiceData msg, PlayerData data)
    {
        if (!msg.Accessor.HasField("audio")) return true;

        var audio = msg.Audio;
        if (audio.Format is < VoiceDataFormat_t.VOICEDATA_FORMAT_STEAM or > VoiceDataFormat_t.VOICEDATA_FORMAT_OPUS) return true;

        var announcedPackets = Math.Max(audio.NumPackets, (uint)audio.PacketOffsets.Count);
        if (announcedPackets > MaxMessagePackets) return true;

        var now = Environment.TickCount64;
        var recent = data.VoiceFloodRecent;
        while (recent.TryPeek(out var oldest) && now - oldest.Time >= BudgetWindowMs)
        {
            recent.Dequeue();
            data.VoiceFloodCost -= oldest.Cost;
            data.VoiceFloodPackets -= oldest.Packets;
        }

        var packets = (int)announcedPackets;
        if (recent.Count >= MaxWindowMessages
            || data.VoiceFloodCost >= MaxWindowCost
            || data.VoiceFloodPackets + packets > MaxWindowPackets)
        {
            return true;
        }

        // VoiceData copies the audio, so it is read only while there is budget left.
        var voiceBytes = audio.VoiceData.Length;
        if (packets != 0 && voiceBytes == 0) return true;

        // An oversized message uses up the whole budget, so a flood of them is not copied one by one.
        var oversized = voiceBytes > MaxMessageCost - CostPerPacket * packets;
        var cost = oversized ? MaxWindowCost : voiceBytes + CostPerPacket * packets;
        if (!oversized && data.VoiceFloodCost + cost > MaxWindowCost) return true;

        recent.Enqueue(new VoiceFloodMessage(now, cost, packets));
        data.VoiceFloodCost += cost;
        data.VoiceFloodPackets += packets;
        return oversized;
    }
}
